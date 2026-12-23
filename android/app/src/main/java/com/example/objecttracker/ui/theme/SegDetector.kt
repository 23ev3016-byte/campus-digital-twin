package com.example.objecttracker

import android.graphics.Bitmap
import android.graphics.RectF
import org.tensorflow.lite.Interpreter
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.FloatBuffer
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min

/**
 * YOLOv8n-seg on the phone: same 80 COCO classes as the plain detector, but every detection
 * also gets an outline (mask), so depth can be sampled ONLY on the object's own pixels.
 *
 * Model (exported on the laptop: `yolo export model=yolov8n-seg.pt format=litert imgsz=640`):
 *   input  [1, 3, 640, 640] float32, planar RGB / 255 (NCHW, unlike the plain model's NHWC)
 *   output [1, 116, 8400]  = 4 box (cx, cy, w, h) + 80 class scores + 32 mask coefficients
 *   output [1, 32, 160, 160] = mask prototypes
 *   mask = sigmoid(coef . protos) > 0.5  <=>  coef . protos > 0, cropped to the box.
 *
 * Masks are MASK_SIZE x MASK_SIZE over the whole (upright, stretched) input image, 1 byte per cell.
 */
internal class SegDetector(private val interpreter: Interpreter) {
    private val size = 640
    private val labels = listOf(
        "person","bicycle","car","motorcycle","airplane","bus","train","truck","boat",
        "traffic light","fire hydrant","stop sign","parking meter","bench","bird","cat","dog",
        "horse","sheep","cow","elephant","bear","zebra","giraffe","backpack","umbrella",
        "handbag","tie","suitcase","frisbee","skis","snowboard","sports ball","kite",
        "baseball bat","baseball glove","skateboard","surfboard","tennis racket","bottle",
        "wine glass","cup","fork","knife","spoon","bowl","banana","apple","sandwich",
        "orange","broccoli","carrot","hot dog","pizza","donut","cake","chair","couch",
        "potted plant","bed","dining table","toilet","tv","laptop","mouse","remote",
        "keyboard","cell phone","microwave","oven","toaster","sink","refrigerator",
        "book","clock","vase","scissors","teddy bear","hair drier","toothbrush"
    )

    // Find which output is which by shape (the order can differ between exports).
    private val detIdx: Int
    private val protoIdx: Int
    private val ch: Int          // 116
    private val n: Int           // 8400
    private val nm: Int          // 32
    private val mh: Int          // 160
    private val mw: Int
    private val input = ByteBuffer.allocateDirect(size * size * 3 * 4).order(ByteOrder.nativeOrder())
    private val pixels = IntArray(size * size)
    private val detBuf: ByteBuffer
    private val protoBuf: ByteBuffer

    init {
        val s0 = interpreter.getOutputTensor(0).shape()
        val s1 = interpreter.getOutputTensor(1).shape()
        if (s0.size == 3) { detIdx = 0; protoIdx = 1 } else { detIdx = 1; protoIdx = 0 }
        val ds = if (detIdx == 0) s0 else s1
        val ps = if (protoIdx == 0) s0 else s1
        require(ds.size == 3 && ps.size == 4) { "Not a YOLO-seg model: ${s0.contentToString()} ${s1.contentToString()}" }
        ch = ds[1]; n = ds[2]; nm = ps[1]; mh = ps[2]; mw = ps[3]
        require(ch == 4 + labels.size + nm) { "Unexpected output channels $ch" }
        detBuf = ByteBuffer.allocateDirect(ch * n * 4).order(ByteOrder.nativeOrder())
        protoBuf = ByteBuffer.allocateDirect(nm * mh * mw * 4).order(ByteOrder.nativeOrder())
    }

    fun detect(bitmap: Bitmap): List<Detection> {
        val scaled = Bitmap.createScaledBitmap(bitmap, size, size, true)
        scaled.getPixels(pixels, 0, size, 0, 0, size, size)
        scaled.recycle()
        input.rewind()
        val fb = input.asFloatBuffer()
        val plane = size * size
        for (i in 0 until plane) {
            val p = pixels[i]
            fb.put(i, ((p shr 16) and 255) / 255f)
            fb.put(plane + i, ((p shr 8) and 255) / 255f)
            fb.put(2 * plane + i, (p and 255) / 255f)
        }
        input.rewind(); detBuf.rewind(); protoBuf.rewind()
        val outs = HashMap<Int, Any>()
        outs[detIdx] = detBuf; outs[protoIdx] = protoBuf
        interpreter.runForMultipleInputsOutputs(arrayOf<Any>(input), outs)
        detBuf.rewind(); protoBuf.rewind()
        val det: FloatBuffer = detBuf.asFloatBuffer()
        val proto: FloatBuffer = protoBuf.asFloatBuffer()

        class Cand(val cls: Int, val score: Float, val box: RectF, val anchor: Int)
        val cands = ArrayList<Cand>()
        for (i in 0 until n) {
            var best = -1; var conf = 0f
            for (c in labels.indices) {
                val sc = det.get((4 + c) * n + i)
                if (sc > conf) { conf = sc; best = c }
            }
            if (conf < 0.25f || best < 0) continue
            var cx = det.get(i); var cy = det.get(n + i); var w = det.get(2 * n + i); var h = det.get(3 * n + i)
            if (max(max(abs(cx), abs(cy)), max(abs(w), abs(h))) > 2f) { cx /= size; cy /= size; w /= size; h /= size }
            val r = RectF((cx - w / 2).coerceIn(0f, 1f), (cy - h / 2).coerceIn(0f, 1f),
                (cx + w / 2).coerceIn(0f, 1f), (cy + h / 2).coerceIn(0f, 1f))
            if (r.width() > 0f && r.height() > 0f) cands.add(Cand(best, conf, r, i))
        }
        val kept = ArrayList<Cand>()
        for (c in cands.sortedByDescending { it.score }) {
            if (kept.none { it.cls == c.cls && iouF(it.box, c.box) > 0.45f }) kept.add(c)
            if (kept.size >= 25) break
        }

        val coef = FloatArray(nm)
        return kept.map { c ->
            for (k in 0 until nm) coef[k] = det.get((4 + labels.size + k) * n + c.anchor)
            val bits = ByteArray(mw * mh)
            val x0 = (c.box.left * mw).toInt().coerceIn(0, mw - 1)
            val x1 = (c.box.right * mw).toInt().coerceIn(x0, mw - 1)
            val y0 = (c.box.top * mh).toInt().coerceIn(0, mh - 1)
            val y1 = (c.box.bottom * mh).toInt().coerceIn(y0, mh - 1)
            var on = 0
            for (y in y0..y1) for (x in x0..x1) {
                var v = 0f
                val base = y * mw + x
                for (k in 0 until nm) v += coef[k] * proto.get(k * mh * mw + base)
                if (v > 0f) { bits[base] = 1; on++ }
            }
            // A mask that covers almost nothing is useless: fall back to the box for this one.
            Detection(labels[c.cls], c.score, c.box, mask = if (on >= 6) bits else null)
        }
    }

    companion object {
        const val MASK_SIZE = 160
        const val FILE_NAME = "yolov8n-seg.tflite"

        /**
         * Loads the seg model from the phone's storage; if it is not there yet, downloads it once
         * from the laptop server (GET <server>/models/yolov8n-seg.tflite, file placed next to app.py).
         */
        fun create(context: android.content.Context, serverBase: String, token: String?): SegDetector {
            val file = File(context.filesDir, FILE_NAME)
            if (!file.exists() || file.length() < 1_000_000L) {
                val tmp = File(context.filesDir, "$FILE_NAME.part")
                val conn = (URL("${serverBase.removeSuffix("/")}/models/$FILE_NAME").openConnection() as HttpURLConnection).apply {
                    connectTimeout = 5000; readTimeout = 60000
                    token?.let { setRequestProperty("X-Detection-Token", it) }
                    setRequestProperty("ngrok-skip-browser-warning", "true")
                }
                try {
                    if (conn.responseCode != 200) throw IOException("server has no seg model (HTTP ${conn.responseCode})")
                    conn.inputStream.use { inp -> FileOutputStream(tmp).use { out -> inp.copyTo(out) } }
                } finally { conn.disconnect() }
                if (tmp.length() < 1_000_000L) { tmp.delete(); throw IOException("seg model download incomplete") }
                tmp.renameTo(file)
            }
            val bytes = file.readBytes()
            val buffer = ByteBuffer.allocateDirect(bytes.size).order(ByteOrder.nativeOrder())
            buffer.put(bytes); buffer.rewind()
            return try {
                SegDetector(Interpreter(buffer, Interpreter.Options().apply { setNumThreads(4) }))
            } catch (e: Exception) {
                file.delete()          // bad file: try again next start
                throw e
            }
        }
    }
}

private fun iouF(a: RectF, b: RectF): Float {
    val l = max(a.left, b.left); val t = max(a.top, b.top); val r = min(a.right, b.right); val btm = min(a.bottom, b.bottom)
    if (r <= l || btm <= t) return 0f
    val inter = (r - l) * (btm - t)
    val union = a.width() * a.height() + b.width() * b.height() - inter
    return if (union > 0f) inter / union else 0f
}
