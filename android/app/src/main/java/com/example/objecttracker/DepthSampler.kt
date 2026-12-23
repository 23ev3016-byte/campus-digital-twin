package com.example.objecttracker

import com.google.ar.core.Frame
import com.google.ar.core.exceptions.NotYetAvailableException
import android.graphics.RectF
import java.nio.ByteOrder

/**
 * Stage 5B Part 1: reusable depth sampler for normalized YOLO bounding boxes.
 *
 * IMPORTANT: Call this with detections and a Frame from the SAME ARCore camera
 * frame. Do not pass CameraX detections to an unrelated ARCore frame; the
 * coordinate spaces may not line up.
 */
internal object DepthSampler {
    data class Estimate(
        val meters: Float?,
        val confidence: Int?,
        val validSamples: Int,
        val message: String,
        // Interquartile range of the 25 samples (m). Large spread = the box mixes object and
        // background, so the median is less trustworthy (used to skip size estimates).
        val spreadM: Float? = null,
        // Timestamp of the depth image. If it stops changing, ARCore has stopped updating
        // depth (seen in the field: 25 vehicles all read 1.72-1.77 m while the phone stood still).
        val timestampNs: Long? = null
    )

    /**
     * box is normalized [0..1] coordinates in the ARCore camera image coordinate
     * space, not screen coordinates. Samples a central inset of the box and
     * returns the median valid depth.
     *
     * NOTE: acquireDepthImage16Bits() stores depth in mm in the low 13 bits; the top
     * 3 bits are always 000 (no confidence here). So `confidence` below is always 0
     * and max representable depth is 8191 mm. For real per-pixel confidence use
     * Config.DepthMode.RAW_DEPTH_ONLY + frame.acquireRawDepthConfidenceImage().
     * Also: the value is Z-depth (distance to the camera plane), not straight-line
     * range. For off-centre objects, range = Z / cos(angle off the optical axis).
     */
    fun estimateForBox(
        frame: Frame,
        box: RectF,
        minConfidence: Int = 0,
        gridSize: Int = 5,
        // Optional object outline (from YOLO-seg or SAM): sample depth only on the object's own
        // pixels, so background seen through gaps or around the edges is never mixed in.
        inMask: ((Float, Float) -> Boolean)? = null,
        inset: Float = 0.20f
    ): Estimate {
        val depthImage = try {
            frame.acquireDepthImage16Bits()
        } catch (_: NotYetAvailableException) {
            return Estimate(null, null, 0, "Depth not ready")
        } catch (e: Exception) {
            return Estimate(null, null, 0, "Depth error: ${e.javaClass.simpleName}")
        }

        depthImage.use { image ->
            if (image.width <= 0 || image.height <= 0) {
                return Estimate(null, null, 0, "Empty depth image")
            }

            // Without a mask use the middle 60% of the box to reduce edge/background contamination.
            val leftN = (box.left + box.width() * inset).coerceIn(0f, 1f)
            val rightN = (box.right - box.width() * inset).coerceIn(0f, 1f)
            val topN = (box.top + box.height() * inset).coerceIn(0f, 1f)
            val bottomN = (box.bottom - box.height() * inset).coerceIn(0f, 1f)
            if (rightN <= leftN || bottomN <= topN) {
                return Estimate(null, null, 0, "Invalid bounding box")
            }

            val plane = image.planes[0]
            val buffer = plane.buffer.duplicate().order(ByteOrder.LITTLE_ENDIAN)
            val distances = ArrayList<Int>()
            val confidences = ArrayList<Int>()
            val steps = gridSize.coerceIn(3, 15)

            for (gy in 0 until steps) {
                for (gx in 0 until steps) {
                    val nx = leftN + (rightN - leftN) * ((gx + 0.5f) / steps)
                    val ny = topN + (bottomN - topN) * ((gy + 0.5f) / steps)
                    if (inMask != null && !inMask(nx, ny)) continue
                    val x = (nx * image.width).toInt().coerceIn(0, image.width - 1)
                    val y = (ny * image.height).toInt().coerceIn(0, image.height - 1)
                    val offset = y * plane.rowStride + x * plane.pixelStride
                    if (offset < 0 || offset + 1 >= buffer.limit()) continue

                    val packed = buffer.getShort(offset).toInt() and 0xFFFF
                    val mm = packed and 0x1FFF
                    val confidence = (packed ushr 13) and 0x7
                    // Reject zero depth, extremely near/far values, and weak confidence.
                    if (mm in 150..10000 && confidence >= minConfidence) {
                        distances.add(mm)
                        confidences.add(confidence)
                    }
                }
            }

            if (distances.size < 3) {
                return Estimate(null, confidences.maxOrNull(), distances.size,
                    "Low-confidence/insufficient depth (${distances.size} samples)")
            }

            distances.sort()
            val medianMm = distances[distances.size / 2]
            val iqrMm = distances[(distances.size * 3) / 4] - distances[distances.size / 4]
            val medianConfidence = confidences.sorted()[confidences.size / 2]
            return Estimate(medianMm / 1000f, medianConfidence, distances.size, "OK",
                iqrMm / 1000f, image.timestamp)
        }
    }

    /**
     * Depth (m) at quantile q of a small region (normalized image coords, no inset).
     * q = 0.25 picks the nearer surface, so a thin top edge (chair backrest) wins over the
     * wall visible behind it.
     */
    fun quantileForRegion(frame: Frame, region: RectF, q: Float, steps: Int = 5): Float? {
        val depthImage = try { frame.acquireDepthImage16Bits() } catch (_: Exception) { return null }
        depthImage.use { image ->
            if (image.width <= 0 || image.height <= 0 || region.width() <= 0f || region.height() <= 0f) return null
            val plane = image.planes[0]
            val buffer = plane.buffer.duplicate().order(ByteOrder.LITTLE_ENDIAN)
            val mm = ArrayList<Int>()
            for (gy in 0 until 3) for (gx in 0 until steps) {
                val nx = region.left + region.width() * ((gx + 0.5f) / steps)
                val ny = region.top + region.height() * ((gy + 0.5f) / 3)
                val x = (nx * image.width).toInt().coerceIn(0, image.width - 1)
                val y = (ny * image.height).toInt().coerceIn(0, image.height - 1)
                val offset = y * plane.rowStride + x * plane.pixelStride
                if (offset < 0 || offset + 1 >= buffer.limit()) continue
                val d = (buffer.getShort(offset).toInt() and 0xFFFF) and 0x1FFF
                if (d in 150..10000) mm.add(d)
            }
            if (mm.size < 3) return null
            mm.sort()
            return mm[((mm.size - 1) * q).toInt().coerceIn(0, mm.size - 1)] / 1000f
        }
    }
}
