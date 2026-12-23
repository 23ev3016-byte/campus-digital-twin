
package com.example.objecttracker

import android.Manifest
import android.content.pm.PackageManager
import android.graphics.*
import android.location.LocationManager
import com.google.ar.core.ArCoreApk
import com.google.ar.core.Config
import com.google.ar.core.Session
import android.os.Bundle
import android.view.View
import android.widget.FrameLayout
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.camera.core.*
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.tensorflow.lite.Interpreter
import java.io.*
import java.net.HttpURLConnection
import java.net.URL
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.math.*

internal data class Detection(
    val label: String,
    val score: Float,
    val box: RectF,
    var trackId: Int = -1,
    // YOLO-seg only: 160x160 mask over the UPRIGHT model input (1 = object pixel), else null.
    val mask: ByteArray? = null,
    // How far the box was moved (image coords) because the phone moved while YOLO was working.
    // The mask itself is not moved: subtract this before looking a point up in it.
    val shiftX: Float = 0f,
    val shiftY: Float = 0f
)

private data class Track(
    val id: Int,
    val label: String,
    var box: RectF,
    var lastSeenFrame: Int,
    var hits: Int = 1
)

internal class SimpleTracker {
    private val tracks = mutableListOf<Track>()
    private var nextId = 1
    private var frame = 0

    @Synchronized
    fun update(detections: List<Detection>): List<Detection> {
        frame++
        val unmatched = tracks.toMutableSet()
        val output = detections.map { det ->
            val candidate = unmatched
                .filter { it.label == det.label && frame - it.lastSeenFrame <= 8 }
                .map { it to iou(it.box, det.box) }
                .filter { it.second >= 0.25f }
                .maxByOrNull { it.second }
            if (candidate != null) {
                val track = candidate.first
                unmatched.remove(track)
                track.box = RectF(det.box)
                track.lastSeenFrame = frame
                track.hits++
                det.copy(trackId = track.id)
            } else {
                val track = Track(nextId++, det.label, RectF(det.box), frame)
                tracks.add(track)
                det.copy(trackId = track.id)
            }
        }
        tracks.removeAll { frame - it.lastSeenFrame > 12 }
        return output
    }

    private fun iou(a: RectF, b: RectF): Float {
        val intersection = RectF(a)
        if (!intersection.intersect(b)) return 0f
        val inter = intersection.width().coerceAtLeast(0f) * intersection.height().coerceAtLeast(0f)
        val union = a.width() * a.height() + b.width() * b.height() - inter
        return if (union > 0f) inter / union else 0f
    }
}

internal class YoloDetector(private val interpreter: Interpreter) {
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

    fun detect(bitmap: Bitmap): List<Detection> {
        val scaled = Bitmap.createScaledBitmap(bitmap, size, size, true)
        val input = ByteBuffer.allocateDirect(size * size * 3 * 4).order(ByteOrder.nativeOrder())
        val pixels = IntArray(size * size)
        scaled.getPixels(pixels, 0, size, 0, 0, size, size)
        for (p in pixels) {
            input.putFloat(((p shr 16) and 255) / 255f)
            input.putFloat(((p shr 8) and 255) / 255f)
            input.putFloat((p and 255) / 255f)
        }
        input.rewind()

        val shape = interpreter.getOutputTensor(0).shape()
        val out = Array(shape[0]) { Array(shape[1]) { FloatArray(shape[2]) } }
        interpreter.run(input, out)
        val tensor = out[0]
        val channelsFirst = tensor.size == 84
        val count = if (channelsFirst) tensor[0].size else tensor.size
        val candidates = mutableListOf<Detection>()

        for (i in 0 until count) {
            fun value(c: Int): Float = if (channelsFirst) tensor[c][i] else tensor[i][c]
            var classId = -1
            var confidence = 0f
            for (c in 0 until 80) {
                val score = value(c + 4)
                if (score > confidence) { confidence = score; classId = c }
            }
            if (confidence < 0.25f || classId !in labels.indices) continue

            var cx = value(0); var cy = value(1); var w = value(2); var h = value(3)
            if (max(max(abs(cx), abs(cy)), max(abs(w), abs(h))) <= 2f) {
                cx *= size; cy *= size; w *= size; h *= size
            }
            val rect = RectF(
                ((cx - w / 2) / size).coerceIn(0f, 1f),
                ((cy - h / 2) / size).coerceIn(0f, 1f),
                ((cx + w / 2) / size).coerceIn(0f, 1f),
                ((cy + h / 2) / size).coerceIn(0f, 1f)
            )
            if (rect.width() > 0f && rect.height() > 0f) candidates.add(Detection(labels[classId], confidence, rect))
        }

        val result = mutableListOf<Detection>()
        for (d in candidates.sortedByDescending { it.score }) {
            if (result.none { it.label == d.label && iou(it.box, d.box) > 0.45f }) result.add(d)
            if (result.size >= 25) break
        }
        scaled.recycle()
        return result
    }

    companion object {
        fun create(context: android.content.Context): YoloDetector {
            val file = File(context.filesDir, "yolov8n_float32.tflite")
            if (!file.exists() || file.length() < 1_000_000L) {
                val url = URL("https://huggingface.co/SpotLab/YOLOv8Detection/resolve/3005c6751fb19cdeb6b10c066185908faf66a097/yolov8n_saved_model/yolov8n_float32.tflite")
                val conn = (url.openConnection() as HttpURLConnection).apply {
                    connectTimeout = 20000
                    readTimeout = 60000
                    instanceFollowRedirects = true
                }
                try {
                    conn.inputStream.use { input -> FileOutputStream(file).use { output -> input.copyTo(output) } }
                } finally { conn.disconnect() }
                if (file.length() < 1_000_000L) {
                    file.delete()
                    throw IOException("Downloaded YOLO model is incomplete")
                }
            }
            val bytes = file.readBytes()
            val buffer = ByteBuffer.allocateDirect(bytes.size).order(ByteOrder.nativeOrder())
            buffer.put(bytes); buffer.rewind()
            return YoloDetector(Interpreter(buffer, Interpreter.Options().apply { setNumThreads(4) }))
        }
    }
}

private fun iou(a: RectF, b: RectF): Float {
    val intersection = RectF(a)
    if (!intersection.intersect(b)) return 0f
    val inter = intersection.width().coerceAtLeast(0f) * intersection.height().coerceAtLeast(0f)
    val union = a.width() * a.height() + b.width() * b.height() - inter
    return if (union > 0f) inter / union else 0f
}

private class DetectionOverlay(context: android.content.Context) : View(context) {
    var detections: List<Detection> = emptyList()
        set(value) { field = value; postInvalidate() }
    private val boxPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.GREEN; style = Paint.Style.STROKE; strokeWidth = 5f
    }
    private val textPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.WHITE; textSize = 32f; typeface = Typeface.DEFAULT_BOLD
    }
    private val bgPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xCC006400.toInt() }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        // Overlay uses normalized image coordinates; FIT_CENTER preview letterboxing may need further calibration.
        for (d in detections) {
            val r = RectF(d.box.left * width, d.box.top * height, d.box.right * width, d.box.bottom * height)
            canvas.drawRect(r, boxPaint)
            val label = "${d.label} ID:${d.trackId} ${(d.score * 100).roundToInt()}%"
            val labelTop = (r.top - 40f).coerceAtLeast(0f)
            canvas.drawRect(r.left, labelTop, r.left + textPaint.measureText(label) + 16f, labelTop + 40f, bgPaint)
            canvas.drawText(label, r.left + 8f, labelTop + 29f, textPaint)
        }
    }
}

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent { MaterialTheme { TrackerScreen() } }
    }
}

@Composable
private fun TrackerScreen() {
    val context = LocalContext.current
    var cameraGranted by remember {
        mutableStateOf(ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED)
    }
    var locationText by remember { mutableStateOf("GPS: not checked") }
    var modelStatus by remember { mutableStateOf("YOLO model not loaded") }
    var cameraStatus by remember { mutableStateOf("Camera not started") }
    var depthStatus by remember { mutableStateOf("ARCore Depth: not tested") }
    var detections by remember { mutableStateOf<List<Detection>>(emptyList()) }
    val detectorState = remember { mutableStateOf<YoloDetector?>(null) }
    val tracker = remember { SimpleTracker() }
    val busy = remember { AtomicBoolean(false) }
    val executor = remember { Executors.newSingleThreadExecutor() }
    val cameraPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { cameraGranted = it }

    LaunchedEffect(Unit) {
        modelStatus = "Loading YOLOv8n model…"
        try {
            val detector = withContext(Dispatchers.IO) { YoloDetector.create(context) }
            detectorState.value = detector
            modelStatus = "YOLOv8n loaded — tracking active"
        } catch (e: Exception) {
            modelStatus = "YOLO model error: ${e.message ?: e.javaClass.simpleName}"
        }
    }

    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
        Text("ObjectTracker — YOLOv8n + Tracking", style = MaterialTheme.typography.headlineSmall)
        Text("Live detections with simple frame-to-frame tracking IDs.")
        Text(modelStatus)
        Text(cameraStatus)
        Button(
            onClick = {
                // Launch a separate ARCore camera session; Activity lifecycle pauses CameraX first.
                context.startActivity(android.content.Intent(context, DepthActivity::class.java))
            },
            modifier = Modifier.fillMaxWidth()
        ) { Text("Open ARCore Depth Test") }
        Text("ARCore depth test runs in a separate screen so the existing YOLO/CameraX screen remains unchanged.")

        if (cameraGranted) {
            AndroidView(
                modifier = Modifier.fillMaxWidth().height(430.dp),
                factory = { ctx ->
                    val frame = FrameLayout(ctx)
                    val preview = PreviewView(ctx).apply { scaleType = PreviewView.ScaleType.FIT_CENTER }
                    val overlay = DetectionOverlay(ctx)
                    frame.addView(preview, FrameLayout.LayoutParams(-1, -1))
                    frame.addView(overlay, FrameLayout.LayoutParams(-1, -1))
                    val future = ProcessCameraProvider.getInstance(ctx)
                    future.addListener({
                        try {
                            val provider = future.get()
                            val previewUseCase = Preview.Builder().build().also { it.setSurfaceProvider(preview.surfaceProvider) }
                            val analysis = ImageAnalysis.Builder()
                                .setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
                                .build()
                            analysis.setAnalyzer(executor) { image ->
                                val detector = detectorState.value
                                if (detector == null || !busy.compareAndSet(false, true)) {
                                    image.close()
                                } else {
                                    try {
                                        val bitmap = imageProxyToBitmap(image)
                                        val rotated = rotateBitmap(bitmap, image.imageInfo.rotationDegrees)
                                        if (rotated !== bitmap) bitmap.recycle()
                                        val raw = detector.detect(rotated)
                                        val tracked = tracker.update(raw)
                                        rotated.recycle()
                                        detections = tracked
                                        overlay.detections = tracked
                                    } catch (_: Exception) {
                                    } finally {
                                        image.close()
                                        busy.set(false)
                                    }
                                }
                            }
                            provider.unbindAll()
                            provider.bindToLifecycle(context as ComponentActivity, CameraSelector.DEFAULT_BACK_CAMERA, previewUseCase, analysis)
                            cameraStatus = "Live camera running"
                        } catch (e: Exception) {
                            cameraStatus = "Camera error: ${e.message}"
                        }
                    }, ContextCompat.getMainExecutor(ctx))
                    frame
                }
            )
        } else {
            Button(onClick = { cameraPermission.launch(Manifest.permission.CAMERA) }) { Text("Grant Camera Permission") }
        }

        Text("Currently detected: ${detections.size}")
        detections.take(15).forEach { Text("• ${it.label} ID:${it.trackId} — ${(it.score * 100).roundToInt()}%") }
        Button(onClick = {
            try {
                val manager = context.getSystemService(android.content.Context.LOCATION_SERVICE) as LocationManager
                val fine = ContextCompat.checkSelfPermission(context, Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED
                val coarse = ContextCompat.checkSelfPermission(context, Manifest.permission.ACCESS_COARSE_LOCATION) == PackageManager.PERMISSION_GRANTED
                if (!fine && !coarse) {
                    locationText = "GPS permission missing — grant it in Android Settings"
                } else {
                    val locations = manager.getProviders(true).mapNotNull {
                        try { manager.getLastKnownLocation(it) } catch (_: SecurityException) { null }
                    }
                    val best = locations.minByOrNull { it.accuracy }
                    locationText = if (best != null) "GPS: ${best.latitude}, ${best.longitude} (±${best.accuracy} m; may be stale)"
                    else "GPS: no last-known location; enable location and retry outdoors"
                }
            } catch (e: Exception) { locationText = "GPS error: ${e.message}" }
        }, modifier = Modifier.fillMaxWidth()) { Text("Check GPS") }
        Text(locationText)
        Text("Distance: not measured. Object GPS/map coordinates are not implemented yet.")
    }
}

private fun imageProxyToBitmap(image: ImageProxy): Bitmap {
    val y = image.planes[0].buffer.duplicate()
    val ySize = image.width * image.height
    val nv21 = ByteArray(ySize + image.width * image.height / 2)
    // Row by row: some phones pad every row (rowStride > width), which skewed the picture.
    val yRow = image.planes[0].rowStride
    for (row in 0 until image.height) {
        y.position(row * yRow)
        y.get(nv21, row * image.width, image.width)
    }
    val chromaHeight = image.height / 2
    val chromaWidth = image.width / 2
    var out = ySize
    val ub = image.planes[1].buffer.duplicate()
    val vb = image.planes[2].buffer.duplicate()
    val uRow = image.planes[1].rowStride
    val vRow = image.planes[2].rowStride
    val uPixel = image.planes[1].pixelStride
    val vPixel = image.planes[2].pixelStride
    for (row in 0 until chromaHeight) {
        for (col in 0 until chromaWidth) {
            nv21[out++] = vb.get(row * vRow + col * vPixel)
            nv21[out++] = ub.get(row * uRow + col * uPixel)
        }
    }
    val yuv = YuvImage(nv21, ImageFormat.NV21, image.width, image.height, null)
    val stream = ByteArrayOutputStream()
    yuv.compressToJpeg(Rect(0, 0, image.width, image.height), 85, stream)
    return BitmapFactory.decodeByteArray(stream.toByteArray(), 0, stream.size())
}

private fun rotateBitmap(source: Bitmap, degrees: Int): Bitmap {
    if (degrees == 0) return source
    val matrix = Matrix().apply { postRotate(degrees.toFloat()) }
    return Bitmap.createBitmap(source, 0, 0, source.width, source.height, matrix, true)
}


