package com.example.objecttracker

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.text.InputType
import android.widget.Button
import android.widget.EditText
import android.widget.Toast
import android.content.pm.PackageManager
import android.graphics.*
import android.opengl.GLES11Ext
import android.opengl.GLES20
import android.opengl.GLSurfaceView
import android.os.Build
import android.os.Bundle
import android.view.Gravity
import android.view.Surface
import android.view.View
import android.widget.FrameLayout
import android.widget.TextView
import androidx.core.app.ActivityCompat
import androidx.core.content.ContextCompat
import com.google.ar.core.ArCoreApk
import com.google.ar.core.Config
import com.google.ar.core.Coordinates2d
import com.google.ar.core.Earth
import com.google.ar.core.Frame
import com.google.ar.core.GeospatialPose
import com.google.ar.core.Plane
import com.google.ar.core.Pose
import com.google.ar.core.Session
import com.google.ar.core.TrackingState
import com.google.ar.core.VpsAvailability
import java.io.BufferedWriter
import java.io.File
import java.io.FileWriter
import java.net.HttpURLConnection
import java.net.URL
import java.util.UUID
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicReference
import org.json.JSONArray
import org.json.JSONObject
import com.google.ar.core.exceptions.NotYetAvailableException
import java.io.ByteArrayOutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.FloatBuffer
import java.util.concurrent.Executors
import javax.microedition.khronos.egl.EGLConfig
import javax.microedition.khronos.opengles.GL10
import kotlin.math.roundToInt
import kotlin.math.sin
import kotlin.math.atan
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sqrt

/** Prototype only: normalized box-to-depth mapping needs device testing/calibration. */
class DepthActivity : Activity(), GLSurfaceView.Renderer {
    private var session: Session? = null
    private lateinit var glView: GLSurfaceView
    private lateinit var statusView: TextView
    private lateinit var overlay: DepthDetectionOverlay
    @Volatile private var viewportWidth = 0
    @Volatile private var viewportHeight = 0
    // Either YOLOv8n-seg (boxes + outlines) or, as fallback, the plain YOLOv8n (boxes only).
    @Volatile private var detector: ((Bitmap) -> List<Detection>)? = null
    @Volatile private var detectorKind = "YOLO"
    @Volatile private var segModelNote = ""
    @Volatile private var modelLoading = true
    @Volatile private var modelError: String? = null
    private val modelExecutor = Executors.newSingleThreadExecutor()
    // YOLO runs on its own thread, so the camera picture never waits for it. ARCore gives depth only
    // for the CURRENT frame, so a finished result is moved to the frame that is on screen by then.
    private class InferResult(val deg: Int, val pose: Pose, val startedMs: Long, val tookMs: Long,
                              val found: List<Detection>, val error: String?)
    private val inferExecutor = Executors.newSingleThreadExecutor()
    private val inferBusy = AtomicBoolean(false)
    private val inferDone = AtomicReference<InferResult?>(null)
    private val tracker = SimpleTracker()
    private var frames = 0
    private var cameraTextureId = -1
    private var program = 0
    private var posHandle = 0
    private var uvHandle = 0
    private var samplerHandle = 0
    private val verts = floatArrayOf(-1f,-1f,0f, 1f,-1f,0f, -1f,1f,0f, 1f,1f,0f)
    private val baseUv = floatArrayOf(0f,1f, 1f,1f, 0f,0f, 1f,0f)
    private lateinit var vertexBuffer: FloatBuffer
    private lateinit var inputUv: FloatBuffer
    private lateinit var outputUv: FloatBuffer
    private val uvArray = FloatArray(8)
    private val permissionRequest = 7001
    // Camera sensor orientation (usually 90 on back cameras). The ARCore CPU image
    // is in sensor orientation (landscape), NOT in the portrait display orientation.
    @Volatile private var sensorOrientation = 90
    private val minScore = 0.45f

    // --- Temporal filtering (per track ID) ---
    // A track is shown only after it has been seen in `minHits` inference rounds,
    // and its distance is the median of the last `windowSize` depth readings.
    private val minHits = 3
    private val windowSize = 5
    private val maxGap = 2            // inference rounds a track may be missed and still count as continuous
    // Set to e.g. setOf("person","car","bicycle","motorcycle","bench") for campus use; null = all classes.
    private val allowedLabels: Set<String>? = null
    // Every reading carries a timestamp so old readings can be thrown away.
    // (Bug seen in the field: a car kept showing 5.66 m from an old frame while depth was failing.)
    // fromSize = distance came from the object-size fallback, not from ARCore depth.
    private class DistSample(val t: Long, val m: Float, val fromSize: Boolean, val src: String = "depth")
    private class GeoFix(val t: Long, val lat: Double, val lon: Double, val sigma: Double, val fromSize: Boolean)

    // --- Fallback distance from object size (pinhole model) ---
    // ARCore depth-from-motion needs the phone to MOVE sideways; outdoors at 4-6 m it often
    // returns "not ready". Then: distance = focal_length_px * real_height_m / box_height_px.
    // Typical heights; real objects vary, so these fixes get a larger (25%) distance error.
    private val typicalHeightM = mapOf(
        "person" to 1.70, "car" to 1.50, "motorcycle" to 1.10, "bicycle" to 1.05,
        "bus" to 3.00, "truck" to 3.00, "bench" to 0.85, "chair" to 0.90,
        "fire hydrant" to 0.75, "stop sign" to 2.10, "dog" to 0.55
    )
    private val sizeDistErrFrac = 0.25
    private val depthDistErrFrac = 0.10
    @Volatile private var lastUprightDeg = 90
    private class SizeSample(val t: Long, val h: Double, val w: Double, val sigmaH: Double, val floor: Boolean = false)
    private class TrackState(
        var hits: Int,
        var lastRound: Int,
        val dist: ArrayDeque<DistSample> = ArrayDeque(),
        // Per-frame geo fixes. Median over these = the track's location.
        val geo: ArrayDeque<GeoFix> = ArrayDeque(),
        // Per-frame size estimates (height, width in metres). Median over these.
        val sizes: ArrayDeque<SizeSample> = ArrayDeque()
    )

    // --- Size estimate + depth-quality checks ---
    private val sizeWindow = 10
    private val sizeMaxAgeMs = 5000L
    private val maxSpreadFrac = 0.35      // depth IQR / median above this: box mixes object + background
    private val staleDepthMs = 1500L      // depth image not updated for this long = frozen
    // --- Ground-plane distance (works beyond ARCore depth's ~8 m) ---
    // Objects that stand on the ground; for these the box bottom = the point where they touch it.
    private val groundClasses = setOf("person", "bicycle", "car", "motorcycle", "bus", "truck", "bench", "chair",
        "dog", "cat", "horse", "cow", "potted plant", "fire hydrant", "stop sign", "parking meter", "couch",
        "dining table", "bed", "suitcase")
    private var lastDepthTs = -1L
    private var lastDepthChangeMs = 0L

    // --- Measure mode: draw a box around ANY object (tree, pole, door...) and name it ---
    @Volatile private var measureMode = false
    @Volatile private var pendingMeasureViewRect: RectF? = null
    private var measureBox: RectF? = null            // IMAGE_NORMALIZED, GL thread only
    private var measureStartMs = 0L
    private val measureDurationMs = 2500L
    private val mDist = ArrayList<Double>(); private val mH = ArrayList<Double>(); private val mW = ArrayList<Double>()
    private val mHSig = ArrayList<Double>(); private val mLat = ArrayList<Double>(); private val mLon = ArrayList<Double>()
    private val mSig = ArrayList<Double>()
    private val mHf = ArrayList<Double>(); private val mHfSig = ArrayList<Double>()
    // ground-plane samples (measure mode)
    private var mOnFloor = 0; private var mOffFloor = 0      // base-on-floor votes (measure mode)
    private val mGd = ArrayList<Double>(); private val mGsd = ArrayList<Double>(); private val mGh = ArrayList<Double>()
    private val mGw = ArrayList<Double>(); private val mGsh = ArrayList<Double>(); private val mDistH = ArrayList<Double>()
    private val mGLat = ArrayList<Double>(); private val mGLon = ArrayList<Double>(); private val mGSig = ArrayList<Double>()
    private var measureViewRect: RectF? = null      // GL thread copy of the set box (view pixels)
    private var mCam: GeospatialPose? = null
    private var measureCount = 0
    private lateinit var measureButton: Button
    private lateinit var serverButton: Button
    @Volatile private var measuring = false

    // --- Tap-to-segment: one tap -> MobileSAM on the laptop server returns the object's outline ---
    // Masks are kept in UPRIGHT image coords (0..1), with the rotation that was used (deg).
    private class SegMask(val deg: Int, val w: Int, val h: Int, val bits: ByteArray, val boxUp: RectF,
                          val polyUp: FloatArray, val score: Double, val area: Double,
        // 3D point under the tap + where it was in the image, so the outline follows the object
                          val anchorW: FloatArray?, val anchorI: FloatArray)
    @Volatile private var pendingTapView: PointF? = null
    @Volatile private var pendingMeasureSeg: SegMask? = null
    @Volatile private var segCands: List<SegMask> = emptyList()
    @Volatile private var segIndex = 0
    @Volatile private var segBusy = false
    @Volatile private var segOutlineDirty = false
    private val segExecutor = Executors.newSingleThreadExecutor()
    private var measureMask: SegMask? = null                  // GL thread
    private var anchorWorld: FloatArray? = null               // object point that the measure box follows
    private var anchorImg: FloatArray? = null
    @Volatile private var lastShapeSource = "box"
    @Volatile private var lastSamScore: Double? = null
    private var measuresCsv: BufferedWriter? = null

    // --- Quality gates (numbers chosen from the 24 Oct CSV analysis) ---
    private val maxSampleAgeMs = 3000L   // distance / geo readings older than this are dropped
    private val warmupMs = 5000L         // first seconds after tracking starts gave garbage depth (7.85 m for a 0.5 m laptop)
    private val maxHAccM = 10.0          // fixes worse than ±10 m produced 17-30 m outliers
    private var trackingSinceMs = 0L     // when ARCore camera tracking (re)started

    // --- Manual heading calibration ---
    // Off campus roads VPS is unavailable and the compass is off by 15-55 deg. ARCore's own
    // tracking (VIO) measures ROTATION very well within a session, it just doesn't know where
    // true north is. Aiming once at a landmark with known lat/lon gives that missing angle.
    @Volatile private var landmark: Pair<Double, Double>? = null
    @Volatile private var landmarkName = "landmark"
    // Every successful calibration in this session. The heading used is their weighted average.
    private data class CalFix(val name: String, val offsetDeg: Double, val sigmaDeg: Double)
    private val calFixes = mutableListOf<CalFix>()
    @Volatile private var calibrateRequested = false
    @Volatile private var headingOffsetDeg: Double? = null   // true bearing = ARCore local bearing + offset
    @Volatile private var calYawUncDeg = 0.0
    @Volatile private var calText = "Heading: compass (not calibrated)"
    private lateinit var calButton: Button
    private var trackingLostSinceMs = 0L
    private var geoGoodSinceMs = 0L      // since when Geospatial accuracy has been good

    // --- Geospatial ---
    @Volatile private var geospatialEnabled = false
    @Volatile private var vpsText = "VPS: unknown"
    private var vpsChecked = false
    private val geoWindow = 9
    private var csv: BufferedWriter? = null

    // --- Upload to the campus map server (Flask app.py -> POST /detections) ---
    // Same Wi-Fi: "http://<laptop IP from ipconfig>:10000/detections"
    // Deployed:   "https://<your-site>/detections"
    // Default only; change it in the app with the "Server" button (saved on the phone, no rebuild).
    private val defaultServerUrl = "https://your-name.ngrok-free.dev/detections"
    @Volatile private var serverUrl = defaultServerUrl
    @Volatile private var serverToken: String? = null   // must match DETECTION_TOKEN on the server, if set
    private val sessionId = UUID.randomUUID().toString().take(8)  // track IDs restart per app launch
    private val uploadExecutor = Executors.newSingleThreadExecutor()
    private val uploadBusy = AtomicBoolean(false)
    private var lastUploadMs = 0L
    @Volatile private var uploadText = "Upload: waiting for geo fix"
    private val trackStates = HashMap<Int, TrackState>()
    private var round = 0

    private fun directFloats(n: Int) = ByteBuffer.allocateDirect(n * 4).order(ByteOrder.nativeOrder()).asFloatBuffer()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.statusBarColor = android.graphics.Color.BLACK
        window.navigationBarColor = android.graphics.Color.BLACK
        vertexBuffer = directFloats(verts.size).apply { put(verts); position(0) }
        inputUv = directFloats(baseUv.size).apply { put(baseUv); position(0) }
        outputUv = directFloats(baseUv.size)
        glView = GLSurfaceView(this).apply {
            setEGLContextClientVersion(2)
            setRenderer(this@DepthActivity)
            renderMode = GLSurfaceView.RENDERMODE_CONTINUOUSLY
        }
        statusView = TextView(this).apply {
            text = "Loading YOLO model..."
            setTextColor(android.graphics.Color.WHITE)
            textSize = 14f
            setPadding(18,18,18,18)
            setBackgroundColor(0xCC111111.toInt())
            gravity = Gravity.CENTER_VERTICAL
        }
        overlay = DepthDetectionOverlay(this)
        val root = FrameLayout(this)
        root.addView(glView, FrameLayout.LayoutParams(-1,-1))
        root.addView(overlay, FrameLayout.LayoutParams(-1,-1))
        root.addView(statusView, FrameLayout.LayoutParams(-1,-2,Gravity.TOP))
        calButton = Button(this).apply {
            text = "Calibrate heading"
            isAllCaps = false
            setOnClickListener { onCalibrateClicked() }
        }
        root.addView(calButton, FrameLayout.LayoutParams(-2, -2, Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL).apply { bottomMargin = 180 })
        serverButton = Button(this).apply {
            text = "Server"
            isAllCaps = false
            // In measure mode this button becomes "Exit measure".
            setOnClickListener { if (measureMode) toggleMeasureMode() else showServerDialog() }
        }
        root.addView(serverButton, FrameLayout.LayoutParams(-2, -2, Gravity.BOTTOM or Gravity.START).apply { bottomMargin = 180; leftMargin = 24 })
        measureButton = Button(this).apply {
            text = "Measure"
            isAllCaps = false
            setOnClickListener { onMeasureButton() }
        }
        root.addView(measureButton, FrameLayout.LayoutParams(-2, -2, Gravity.BOTTOM or Gravity.END).apply { bottomMargin = 180; rightMargin = 24 })
        setupMeasureTouch()
        getSharedPreferences("server", MODE_PRIVATE).let { prefs ->
            serverUrl = prefs.getString("url", defaultServerUrl) ?: defaultServerUrl
            serverToken = prefs.getString("token", null)?.ifBlank { null }
        }
        uploadPending()                      // measurements that could not be sent last time
        setContentView(root)
        modelExecutor.execute { loadDetector() }
    }

    /** Background: prefer YOLOv8n-seg (fetched once from the laptop server), else plain YOLOv8n. */
    private fun loadDetector() {
        try {
            val seg = SegDetector.create(applicationContext, serverBase(), serverToken)
            detector = { b: Bitmap -> seg.detect(b) }
            detectorKind = "YOLO-seg"; segModelNote = ""; modelError = null
        } catch (e: Exception) {
            segModelNote = "seg model: ${e.message ?: e.javaClass.simpleName} (using boxes)"
            if (detector == null) {
                try {
                    val plain = YoloDetector.create(applicationContext)
                    detector = { b: Bitmap -> plain.detect(b) }
                    detectorKind = "YOLO"
                } catch (e2: Exception) { modelError = e2.message ?: e2.javaClass.simpleName }
            }
        } finally { modelLoading = false }
    }

    override fun onResume() {
        super.onResume()
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED) {
            // Ask for location together with camera: the Geospatial API needs fine location.
            ActivityCompat.requestPermissions(this,
                arrayOf(Manifest.permission.CAMERA, Manifest.permission.ACCESS_FINE_LOCATION), permissionRequest)
            setStatus("Camera + location permission required")
            return
        }
        val locationGranted = ContextCompat.checkSelfPermission(this, Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED
        try {
            val availability = ArCoreApk.getInstance().checkAvailability(this)
            if (availability.isTransient) { setStatus("ARCore checking availability; reopen this screen"); return }
            if (availability != ArCoreApk.Availability.SUPPORTED_INSTALLED) { setStatus("ARCore unavailable: $availability"); return }
            if (session == null) {
                val s = Session(this)
                if (!s.isDepthModeSupported(Config.DepthMode.AUTOMATIC)) { s.close(); setStatus("ARCore Depth API not supported"); return }
                geospatialEnabled = locationGranted && s.isGeospatialModeSupported(Config.GeospatialMode.ENABLED)
                s.configure(Config(s).apply {
                    depthMode = Config.DepthMode.AUTOMATIC
                    planeFindingMode = Config.PlaneFindingMode.HORIZONTAL   // floor / table for the floor-height method
                    if (geospatialEnabled) geospatialMode = Config.GeospatialMode.ENABLED
                })
                sensorOrientation = try {
                    val cm = getSystemService(CAMERA_SERVICE) as android.hardware.camera2.CameraManager
                    cm.getCameraCharacteristics(s.cameraConfig.cameraId)
                        .get(android.hardware.camera2.CameraCharacteristics.SENSOR_ORIENTATION) ?: 90
                } catch (_: Exception) { 90 }
                session = s
            }
            if (csv == null) csv = openCsv()
            session?.resume()
            glView.onResume()
            setStatus("ARCore starting; move phone slowly")
        } catch (e: Exception) { setStatus("ARCore start error: ${e.message ?: e.javaClass.simpleName}") }
    }

    override fun onPause() {
        glView.onPause()
        try { session?.pause() } catch (_: Exception) {}
        try { csv?.flush() } catch (_: Exception) {}
        super.onPause()
    }

    override fun onDestroy() {
        try { session?.close() } catch (_: Exception) {}
        session = null
        try { csv?.close() } catch (_: Exception) {}
        csv = null
        uploadExecutor.shutdownNow()
        modelExecutor.shutdownNow()
        segExecutor.shutdownNow()
        inferExecutor.shutdownNow()
        super.onDestroy()
    }

    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if (requestCode == permissionRequest) setStatus(if (grantResults.firstOrNull() == PackageManager.PERMISSION_GRANTED) "Permission granted; reopen ARCore Depth Test" else "Camera permission denied")
    }

    override fun onSurfaceCreated(gl: GL10?, config: EGLConfig?) {
        val ids = IntArray(1); GLES20.glGenTextures(1, ids, 0); cameraTextureId = ids[0]
        GLES20.glBindTexture(GLES11Ext.GL_TEXTURE_EXTERNAL_OES, cameraTextureId)
        GLES20.glTexParameteri(GLES11Ext.GL_TEXTURE_EXTERNAL_OES, GLES20.GL_TEXTURE_MIN_FILTER, GLES20.GL_LINEAR)
        GLES20.glTexParameteri(GLES11Ext.GL_TEXTURE_EXTERNAL_OES, GLES20.GL_TEXTURE_MAG_FILTER, GLES20.GL_LINEAR)
        program = makeProgram()
        posHandle = GLES20.glGetAttribLocation(program, "aPosition")
        uvHandle = GLES20.glGetAttribLocation(program, "aTexCoord")
        samplerHandle = GLES20.glGetUniformLocation(program, "uTexture")
    }

    override fun onSurfaceChanged(gl: GL10?, width: Int, height: Int) {
        viewportWidth = width; viewportHeight = height; GLES20.glViewport(0,0,width,height)
    }

    override fun onDrawFrame(gl: GL10?) {
        GLES20.glClearColor(0f,0f,0f,1f); GLES20.glClear(GLES20.GL_COLOR_BUFFER_BIT)
        val s = session ?: return
        try {
            if (viewportWidth <= 0 || viewportHeight <= 0) return
            val rotation = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) display?.rotation ?: Surface.ROTATION_0 else {
                @Suppress("DEPRECATION")
                windowManager.defaultDisplay.rotation
            }
            s.setDisplayGeometry(rotation, viewportWidth, viewportHeight)
            s.setCameraTextureName(cameraTextureId)
            val frame: Frame = s.update()
            inputUv.position(0); outputUv.position(0)
            frame.transformDisplayUvCoords(inputUv, outputUv)
            outputUv.position(0); outputUv.get(uvArray,0,uvArray.size)
            drawCamera(uvArray)
            frames++
            if (frame.camera.trackingState.name != "TRACKING") {
                trackingSinceMs = 0L
                // ARCore may rebuild its world frame after losing tracking, which would make the
                // heading offset silently wrong. Short blips are fine; after 2 s we reset to be safe.
                val t = System.currentTimeMillis()
                if (trackingLostSinceMs == 0L) trackingLostSinceMs = t
                if (headingOffsetDeg != null && t - trackingLostSinceMs > 2000) {
                    clearCalibration()
                    calText = "Tracking lost: heading calibration reset, please recalibrate"
                    runOnUiThread { calButton.text = "Calibrate heading" }
                }
                if (frames % 30 == 0) setStatus("Camera state: ${frame.camera.trackingState}\nFrames: $frames")
                return
            }
            if (trackingSinceMs == 0L) trackingSinceMs = System.currentTimeMillis()
            trackingLostSinceMs = 0L
            pendingTapView?.let { pt ->
                pendingTapView = null
                captureAndSegment(frame, pt)
            }
            if (!measuring && (segOutlineDirty || frames % 3 == 0)) {
                segOutlineDirty = false
                segCands.getOrNull(segIndex)?.let { c ->
                    val sh = anchorShiftFor(frame, c.anchorW, c.anchorI)
                    overlay.maskOutline = outlineToView(frame, c, sh[0], sh[1])
                }
            }
            pendingMeasureSeg?.let { sg ->
                pendingMeasureSeg = null
                startMeasurementSeg(frame, sg)
            }
            pendingMeasureViewRect?.let { r ->
                pendingMeasureViewRect = null
                startMeasurement(frame, r)
            }
            if (measureBox != null && frames % 2 == 0) collectMeasurement(frame, s)
            // Rotation needed to make the sensor-oriented CPU image upright on screen.
            val displayDeg = when (rotation) {
                Surface.ROTATION_90 -> 90; Surface.ROTATION_180 -> 180; Surface.ROTATION_270 -> 270; else -> 0
            }
            lastUprightDeg = (sensorOrientation - displayDeg + 360) % 360
            if (frames % 8 == 0) startInference(frame, lastUprightDeg)
            val done = inferDone.getAndSet(null) ?: return
            if (done.startedMs < trackingSinceMs) return        // photo from before tracking was lost
            if (done.error != null) { setStatus("YOLO error: ${done.error}"); return }
            val uprightDeg = done.deg                           // rotation of the photo YOLO saw
            // 1) YOLO saw an upright image (it was trained on upright photos).
            // 2) Boxes are mapped back to IMAGE_NORMALIZED (sensor) coords, which is
            //    the same space the depth image uses -> DepthSampler stays correct.
            // 3) They are shifted by how much the phone moved while YOLO was working.
            val raw = done.found
                .filter { it.score >= minScore && (allowedLabels == null || it.label in allowedLabels) }
                .mapNotNull { moveToFrame(frame, it.copy(box = uprightBoxToImage(it.box, uprightDeg)), done.pose) }
            val tracked = tracker.update(raw)
            round++
            // Earth (Geospatial) state for this frame. Null = not usable right now.
            val earth: Earth? = if (geospatialEnabled) s.earth?.takeIf {
                it.earthState == Earth.EarthState.ENABLED && it.trackingState == TrackingState.TRACKING
            } else null
            val camGeo: GeospatialPose? = earth?.cameraGeospatialPose
            if (camGeo != null && !vpsChecked) {
                vpsChecked = true
                s.checkVpsAvailabilityAsync(camGeo.latitude, camGeo.longitude) { a ->
                    vpsText = if (a == VpsAvailability.AVAILABLE) "VPS: available (high accuracy)"
                    else "VPS: $a (GPS+compass only, lower accuracy)"
                }
            }
            if (calibrateRequested) {
                calibrateRequested = false
                runCalibration(frame, camGeo)
            }
            // --- Quality gates ---
            val now = System.currentTimeMillis()
            val depthWarm = now - trackingSinceMs >= warmupMs
            val geoGood = camGeo != null && camGeo.horizontalAccuracy <= maxHAccM
            if (!geoGood) geoGoodSinceMs = 0L else if (geoGoodSinceMs == 0L) geoGoodSinceMs = now
            val geoWarm = geoGood && now - geoGoodSinceMs >= warmupMs
            val canSave = depthWarm && geoWarm

            var depthFailures = 0
            var depthStale = false
            val groundY = findGroundY(s, frame.camera.pose.ty())
            val results = tracked.mapNotNull { d ->
                // With a YOLO-seg outline: sample only object pixels (denser grid, almost no inset),
                // so wall/road behind a chair or between car and box edge is not mixed in.
                val mk = d.mask
                val eRaw = if (mk != null) DepthSampler.estimateForBox(frame, d.box, minConfidence = 0, gridSize = 9,
                    inMask = { x, y -> segMaskAt(mk, x - d.shiftX, y - d.shiftY, uprightDeg) }, inset = 0.03f)
                    .let { if (it.meters == null) DepthSampler.estimateForBox(frame, d.box, minConfidence = 0, gridSize = 5) else it }
                else DepthSampler.estimateForBox(frame, d.box, minConfidence = 0, gridSize = 5)
                // Frozen-depth check: same depth image timestamp for > staleDepthMs.
                eRaw.timestampNs?.let { ts ->
                    if (ts != lastDepthTs) { lastDepthTs = ts; lastDepthChangeMs = now }
                }
                val depthAgeMs = if (eRaw.timestampNs != null) now - lastDepthChangeMs else null
                val stale = depthAgeMs != null && depthAgeMs > staleDepthMs
                if (stale) depthStale = true
                val e = if (stale && eRaw.meters != null)
                    eRaw.copy(meters = null, message = "Depth frozen, step sideways") else eRaw
                if (e.meters == null) depthFailures++
                // Ground-plane estimate for objects standing on the ground.
                val vb = imageBoxToView(frame, d.box)
                val gr = if (groundY != null && d.label in groundClasses) groundEstimate(frame, vb, groundY) else null
                val useGround = gr != null && baseOnFloor(frame, vb, gr) != false && chooseGround(frame, d.box, e.meters, gr)
                // Prefer ARCore depth or ground; fall back to object size only when both are missing.
                val sizeAlways = sizeDistance(frame, d.label, d.box)     // logged for comparison
                val sizeM = if (e.meters == null && !useGround) sizeAlways else null
                val m: Float? = if (useGround) gr!!.dist.toFloat() else e.meters ?: sizeM
                val fromSize = !useGround && e.meters == null && sizeM != null
                val src = when { useGround -> "ground"; fromSize -> "size"; else -> "depth" }
                // Update this track's history; drop readings older than maxSampleAgeMs.
                val st = trackStates.getOrPut(d.trackId) { TrackState(0, round) }
                st.hits = if (round - st.lastRound <= maxGap) st.hits + 1 else 1
                st.lastRound = round
                if (m != null && depthWarm) {
                    st.dist.addLast(DistSample(now, m, fromSize, src))
                    if (st.dist.size > windowSize) st.dist.removeFirst()
                }
                while (st.dist.isNotEmpty() && now - st.dist.first().t > maxSampleAgeMs) st.dist.removeFirst()
                // Geolocate using THIS frame's raw depth + THIS frame's camera pose.
                if (earth != null && camGeo != null && geoGood && depthWarm && m != null) {
                    (if (useGround) worldToLatLon(frame, earth, camGeo, gr!!.base) else geolocate(frame, earth, camGeo, d.box, m))?.let { g ->
                        val frac = when { useGround -> gr!!.sigmaD / gr.dist; fromSize -> sizeDistErrFrac; else -> depthDistErrFrac }
                        st.geo.addLast(GeoFix(now, g.first, g.second, uncertaintyM(camGeo, m.toDouble(), frac), fromSize))
                        if (st.geo.size > geoWindow) st.geo.removeFirst()
                    }
                }
                while (st.geo.isNotEmpty() && now - st.geo.first().t > maxSampleAgeMs) st.geo.removeFirst()

                // Size only from real, fresh, consistent ARCore depth (never from the size
                // fallback: that would be circular).
                val spreadOk = e.meters != null && e.spreadM != null && e.spreadM / e.meters <= maxSpreadFrac
                if (useGround && depthWarm) {
                    st.sizes.addLast(SizeSample(now, gr!!.h, gr.w, gr.sigmaH, true))
                    if (st.sizes.size > sizeWindow) st.sizes.removeFirst()
                } else if (e.meters != null && depthWarm && spreadOk) {
                    objectSize(frame, d.box, e.meters)?.let { z ->
                        // Prefer "top point - floor" when a floor/table plane is found under the box.
                        val fl = floorHeight(frame, imageBoxToView(frame, d.box), e.meters)
                        st.sizes.addLast(if (fl != null) SizeSample(now, fl.h, z.w, fl.sigma, true)
                        else SizeSample(now, z.h, z.w, sizeSigma(z)))
                        if (st.sizes.size > sizeWindow) st.sizes.removeFirst()
                    }
                }
                while (st.sizes.isNotEmpty() && now - st.sizes.first().t > sizeMaxAgeMs) st.sizes.removeFirst()

                if (st.hits < minHits) return@mapNotNull null   // not confirmed yet
                // If any real-depth readings exist in the window, use only those.
                val distUse = st.dist.filter { !it.fromSize }.ifEmpty { st.dist.toList() }
                val geoUse = st.geo.filter { !it.fromSize }.ifEmpty { st.geo.toList() }
                val smoothed = median(distUse.map { it.m.toDouble() })?.toFloat()
                val usedSize = distUse.isNotEmpty() && distUse.all { it.fromSize }
                val distSource = distUse.lastOrNull()?.src
                val lat = median(geoUse.map { it.lat })
                val lon = median(geoUse.map { it.lon })
                val sigma = median(geoUse.map { it.sigma })
                // 3) Let ARCore map image coords -> view pixels (handles rotation + crop).
                val viewBox = imageBoxToView(frame, d.box)
                val outline = d.mask?.let { maskBoundaryToView(frame, it, uprightDeg, d.shiftX, d.shiftY) }
                FusionDetection(d.label, d.score, RectF(d.box), viewBox, d.trackId, smoothed, e.validSamples,
                    if (!depthWarm) "warming up" else e.message, lat, lon, sigma, e.meters, usedSize, sizeAlways,
                    median(st.sizes.filter { it.floor }.ifEmpty { st.sizes.toList() }.map { it.h }),
                    median(st.sizes.map { it.w }),
                    median(st.sizes.filter { it.floor }.ifEmpty { st.sizes.toList() }.map { it.sigmaH }),
                    e.spreadM, depthAgeMs,
                    if (st.sizes.isEmpty()) null else if (st.sizes.any { it.floor }) "floor" else "box",
                    distSource, gr?.dist, e.meters, outline, d.mask != null)
            }
            // Save + upload only when both depth and Geospatial have settled.
            if (camGeo != null && canSave) {
                results.filter { it.lat != null }.forEach { logCsv(it, camGeo) }
                uploadDetections(results, camGeo)
            }
            val gateLine = when {
                !depthWarm -> "Warm-up: keep object in view and STEP sideways slowly (%.0f s)".format((warmupMs - (now - trackingSinceMs)) / 1000.0)
                camGeo != null && !geoGood -> "Not saving: location ±%.0f m is worse than ±%.0f m".format(camGeo.horizontalAccuracy, maxHAccM)
                camGeo != null && !geoWarm -> "Location settling..."
                depthStale -> "ARCore depth frozen: step 1-2 steps sideways to refresh it"
                groundY == null && results.any { it.meters == null } ->
                    "Point at the ground for 2-3 s so far objects can be measured from it"
                results.isNotEmpty() && depthFailures == tracked.size ->
                    "ARCore depth not ready: using object-size estimate. For real depth, step 1-2 steps sideways"
                else -> ""
            }
            // Forget tracks that have not been seen for a while.
            trackStates.entries.removeAll { round - it.value.lastRound > 12 }
            overlay.detections = results
            val withDepth = results.count { it.meters != null }
            val details = results.take(5).joinToString("\n") { d ->
                val geo = if (d.lat != null && d.lon != null)
                    "  (%.6f, %.6f) ±%.1f m".format(d.lat, d.lon, d.sigma ?: 0.0) else ""
                val dist = d.meters?.let { when {
                    d.sizeBased -> "≈%.1f m (size)".format(it)
                    d.distSource == "ground" -> "%.1f m (ground)".format(it)
                    else -> "%.2f m".format(it) } }
                    ?: "Depth N/A (${d.message})"
                val size = d.heightM?.let { h ->
                    "  H %.2f±%.2f W %.2f m (%s)".format(h, d.heightSigma ?: 0.0, d.widthM ?: 0.0, d.heightMethod ?: "")
                } ?: ""
                "${d.label} ID:${d.trackId} ${(d.score * 100).roundToInt()}% — $dist$size$geo"
            }
            val geoLine = when {
                !geospatialEnabled -> "Geo: disabled (location permission / device support)"
                camGeo == null -> "Geo: Earth ${s.earth?.earthState} / ${s.earth?.trackingState} — go outdoors, look at buildings"
                else -> "Geo: ±%.1f m, yaw ±%.1f° | %s".format(camGeo.horizontalAccuracy, camGeo.orientationYawAccuracy, vpsText)
            }
            setStatus("$detectorKind + ARCore${if (segModelNote.isNotEmpty()) " | $segModelNote" else ""}\nFrames: $frames | YOLO: ${done.tookMs} ms | Detected: ${results.size} | With depth: $withDepth\n$geoLine\n$calText\n$uploadText\n" +
                    (if (gateLine.isNotEmpty()) "$gateLine\n" else "") + details.ifBlank { "No objects detected" })
        } catch (e: Exception) {
            setStatus("Fusion error: ${e.message ?: e.javaClass.simpleName}")
        }
    }

    /** GL thread: copy the camera image and let the YOLO thread work on it (one image at a time). */
    private fun startInference(frame: Frame, deg: Int) {
        val run = detector
        if (run == null) {
            setStatus(if (modelLoading) "Loading YOLO model..." else "YOLO model error: ${modelError ?: "unavailable"}\nARCore active")
            return
        }
        if (!inferBusy.compareAndSet(false, true)) return       // still working on the last image
        try {
            val image = frame.acquireCameraImage()
            val w = image.width; val h = image.height
            val nv21 = image.use { yuvImageToNv21(it) }
            val pose = frame.camera.pose
            val started = System.currentTimeMillis()
            inferExecutor.execute {
                var found = emptyList<Detection>(); var error: String? = null
                try {
                    val bitmap = nv21ToBitmap(nv21, w, h)
                    val upright = rotateBitmap(bitmap, deg)
                    try { found = run(upright) } finally {
                        if (upright !== bitmap) upright.recycle()
                        bitmap.recycle()
                    }
                } catch (e: Exception) { error = e.message ?: e.javaClass.simpleName }
                inferDone.set(InferResult(deg, pose, started, System.currentTimeMillis() - started, found, error))
                inferBusy.set(false)
            }
        } catch (e: Exception) {
            inferBusy.set(false)
            if (e is NotYetAvailableException) setStatus("ARCore camera image not ready; retrying") else throw e
        }
    }

    /**
     * YOLO saw the photo taken at [from]; the phone has moved a little since. Shift the box to where
     * the object is in [frame]. Null = the phone moved too fast to trust this box.
     */
    private fun moveToFrame(frame: Frame, d: Detection, from: Pose): Detection? {
        val b = d.box
        val cx = b.centerX(); val cy = b.centerY()
        val z = DepthSampler.estimateForBox(frame, b).meters ?: 4f      // only matters for sideways steps
        val p = projectToImage(frame, unprojectImage(frame, cx, cy, z, from)) ?: return null
        val sx = p[0] - cx; val sy = p[1] - cy
        if (abs(sx) > 0.2f || abs(sy) > 0.2f) return null
        // An edge cut off by the picture border stays there: size checks rely on seeing that.
        fun edge(v: Float, s: Float) = if (v <= 0.01f || v >= 0.99f) v else (v + s).coerceIn(0f, 1f)
        val box = RectF(edge(b.left, sx), edge(b.top, sy), edge(b.right, sx), edge(b.bottom, sy))
        if (box.width() < 0.005f || box.height() < 0.005f) return null
        return d.copy(box = box, shiftX = sx, shiftY = sy)
    }

    /**
     * Box centre + depth -> 3D point -> lat/lon.
     *  1. Unproject the pixel with the CPU-image intrinsics (pinhole model). ARCore depth is
     *     Z-depth, so the camera-space point is ((u-cx)/fx*Z, -(v-cy)/fy*Z, -Z)
     *     (ARCore camera frame: +X right, +Y up, looking down -Z; image y points down).
     *  2. camera.pose (sensor-aligned, same orientation as the CPU image) -> world frame.
     *  3. Earth converts the world-frame pose to latitude/longitude.
     * This handles phone tilt and heading automatically; no manual bearing maths needed.
     */
    private fun geolocate(frame: Frame, earth: Earth, camGeo: GeospatialPose, box: RectF, depthM: Float): Pair<Double, Double>? = try {
        val intr = frame.camera.imageIntrinsics
        val f = intr.focalLength; val c = intr.principalPoint; val dim = intr.imageDimensions
        val u = box.centerX() * dim[0]
        val v = box.centerY() * dim[1]
        val camPt = floatArrayOf((u - c[0]) / f[0] * depthM, -(v - c[1]) / f[1] * depthM, -depthM)
        worldToLatLon(frame, earth, camGeo, frame.camera.pose.transformPoint(camPt))
    } catch (_: Exception) { null }

    /** A point in ARCore's world frame -> latitude, longitude (Geospatial, or our heading calibration). */
    private fun worldToLatLon(frame: Frame, earth: Earth, camGeo: GeospatialPose, world: FloatArray): Pair<Double, Double>? = try {
        val off = headingOffsetDeg
        if (off == null) {
            // Not calibrated: let Geospatial (GPS + compass/VPS) place the point.
            val g = earth.getGeospatialPose(Pose.makeTranslation(world[0], world[1], world[2]))
            g.latitude to g.longitude
        } else {
            // Calibrated: direction from ARCore tracking + offset, position from GPS.
            val cam = frame.camera.pose.translation
            val dx = (world[0] - cam[0]).toDouble()
            val dz = (world[2] - cam[2]).toDouble()
            val horiz = hypot(dx, dz)
            val b = Math.toRadians(localBearingDeg(dx, dz) + off)
            offsetLatLon(camGeo.latitude, camGeo.longitude, horiz * cos(b), horiz * sin(b))
        }
    } catch (_: Exception) { null }

    // ARCore world: Y is up, X/Z horizontal with an arbitrary rotation. Calling -Z "north" makes
    // +X "east" (right-handed), so a clockwise bearing is atan2(x, -z).
    private fun localBearingDeg(dx: Double, dz: Double) = Math.toDegrees(atan2(dx, -dz))

    private fun bearingDeg(lat1: Double, lon1: Double, lat2: Double, lon2: Double): Double {
        val north = (lat2 - lat1) * 111_320.0
        val east = (lon2 - lon1) * 111_320.0 * cos(Math.toRadians(lat1))
        return Math.toDegrees(atan2(east, north))
    }

    private fun distM(lat1: Double, lon1: Double, lat2: Double, lon2: Double): Double =
        hypot((lat2 - lat1) * 111_320.0, (lon2 - lon1) * 111_320.0 * cos(Math.toRadians(lat1)))

    private fun offsetLatLon(lat: Double, lon: Double, northM: Double, eastM: Double): Pair<Double, Double> =
        (lat + northM / 111_320.0) to (lon + eastM / (111_320.0 * cos(Math.toRadians(lat))))

    private fun wrap180(a: Double) = ((a + 540.0) % 360.0) - 180.0

    /** Runs on the GL thread with the current frame: compares where the camera points vs where the landmark is. */
    private fun runCalibration(frame: Frame, camGeo: GeospatialPose?) {
        val lm = landmark
        if (camGeo == null || lm == null) { calText = "Calibration failed: wait for Geo fix first"; return }
        val dist = distM(camGeo.latitude, camGeo.longitude, lm.first, lm.second)
        if (dist < 15.0) { calText = "Landmark only %.0f m away: pick one 30 m+ away".format(dist); return }
        val pose = frame.camera.pose                       // camera looks down its -Z axis
        val fwd = pose.transformPoint(floatArrayOf(0f, 0f, -1f))
        val cam = pose.translation
        val local = localBearingDeg((fwd[0] - cam[0]).toDouble(), (fwd[2] - cam[2]).toDouble())
        val truth = bearingDeg(camGeo.latitude, camGeo.longitude, lm.first, lm.second)
        val off = wrap180(truth - local)
        // Our position error (h_acc) seen from `dist` metres away + ~1 deg aiming error.
        val sigma = Math.toDegrees(atan(camGeo.horizontalAccuracy / dist)) + 1.0
        val fix = CalFix(landmarkName, off, sigma)
        landmark = null

        // Consistency check: a new landmark should agree with the ones already used.
        val current = headingOffsetDeg
        if (current != null) {
            val diff = abs(wrap180(off - current))
            val tolerance = max(5.0, 3.0 * sqrt(sigma * sigma + calYawUncDeg * calYawUncDeg))
            if (diff > tolerance) {
                runOnUiThread {
                    calButton.text = "Recalibrate heading"
                    AlertDialog.Builder(this)
                        .setTitle("Landmarks disagree")
                        .setMessage("${fix.name} gives a heading %.1f° different from the earlier landmark(s). ".format(diff) +
                                "Either its coordinates are wrong or the + was not on it.")
                        .setPositiveButton("Ignore ${fix.name}", null)
                        .setNegativeButton("Use only ${fix.name}") { _, _ -> clearCalibration(); addCalFix(fix) }
                        .show()
                }
                return
            }
        }
        addCalFix(fix)
        runOnUiThread { calButton.text = "Add another landmark"; Toast.makeText(this, "Heading calibrated", Toast.LENGTH_SHORT).show() }
    }

    /**
     * Combine all calibrations: a weighted circular mean of the offsets, weight = 1/sigma^2.
     * (Circular, because averaging 359 deg and 1 deg must give 0, not 180.)
     */
    @Synchronized private fun addCalFix(fix: CalFix) {
        calFixes.add(fix)
        var sx = 0.0; var sy = 0.0; var sw = 0.0
        for (c in calFixes) {
            val w = 1.0 / (c.sigmaDeg * c.sigmaDeg)
            sx += w * cos(Math.toRadians(c.offsetDeg)); sy += w * sin(Math.toRadians(c.offsetDeg)); sw += w
        }
        headingOffsetDeg = Math.toDegrees(atan2(sy, sx))
        // Independent aiming errors shrink as 1/sqrt(n); floor at 1 deg because the phone's own
        // position error is shared by all landmarks and does not average away fully.
        calYawUncDeg = max(1.0, 1.0 / sqrt(sw))
        val names = calFixes.joinToString(", ") { it.name }
        calText = "Heading: calibrated on ${calFixes.size} landmark(s) [$names] (±%.1f°)".format(calYawUncDeg)
    }

    @Synchronized private fun clearCalibration() {
        calFixes.clear()
        headingOffsetDeg = null
    }

    /** "Server" button: change the upload URL (laptop IP, or the ngrok address) and the token without rebuilding. */
    private fun showServerDialog() {
        val urlInput = EditText(this).apply {
            setText(serverUrl)
            hint = "http://192.168.x.x:10000  or  https://xyz.ngrok-free.dev"
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI
        }
        val tokenInput = EditText(this).apply {
            setText(serverToken ?: "")
            hint = "Token (shown in the Flask server window)"
            inputType = InputType.TYPE_CLASS_TEXT
        }
        val box = android.widget.LinearLayout(this).apply {
            orientation = android.widget.LinearLayout.VERTICAL
            setPadding(48, 16, 48, 0)
            addView(urlInput); addView(tokenInput)
        }
        AlertDialog.Builder(this)
            .setTitle("Map server")
            .setView(box)
            .setPositiveButton("Save") { _, _ ->
                var url = urlInput.text.toString().trim().trimEnd('/')
                if (url.isEmpty()) url = defaultServerUrl
                if (!url.startsWith("http://") && !url.startsWith("https://")) url = "http://$url"
                if (!url.endsWith("/detections")) url += "/detections"
                serverUrl = url
                serverToken = tokenInput.text.toString().trim().ifBlank { null }
                getSharedPreferences("server", MODE_PRIVATE).edit()
                    .putString("url", serverUrl).putString("token", serverToken ?: "").apply()
                uploadText = "Upload: server set to $serverUrl"
                uploadPending()                                  // e.g. the token was wrong until now
                if (detectorKind != "YOLO-seg") modelExecutor.execute { loadDetector() }   // retry seg model download
                Toast.makeText(this, "Saved: $serverUrl", Toast.LENGTH_SHORT).show()
            }
            .setNegativeButton("Cancel", null)
            .show()
    }

    // ---- Saved landmarks (so calibration is "pick + aim + tap", no pasting in the field) ----
    private data class Landmark(val name: String, val lat: Double, val lon: Double)

    private fun loadLandmarks(): MutableList<Landmark> {
        val raw = getSharedPreferences("calibration", MODE_PRIVATE).getString("landmarks", "") ?: ""
        return raw.split(";").mapNotNull { e ->
            val p = e.split("|")
            if (p.size != 3) null else {
                val lat = p[1].toDoubleOrNull(); val lon = p[2].toDoubleOrNull()
                if (lat == null || lon == null) null else Landmark(p[0], lat, lon)
            }
        }.toMutableList()
    }

    private fun saveLandmark(lm: Landmark) {
        val list = loadLandmarks().filterNot { distM(it.lat, it.lon, lm.lat, lm.lon) < 1.0 }.toMutableList()
        list.add(0, lm)                                  // newest first, keep 8
        val raw = list.take(8).joinToString(";") { "${it.name.replace("|", " ").replace(";", " ")}|${it.lat}|${it.lon}" }
        getSharedPreferences("calibration", MODE_PRIVATE).edit().putString("landmarks", raw).apply()
    }

    private fun startAiming(lm: Landmark) {
        landmark = lm.lat to lm.lon
        landmarkName = lm.name
        calButton.text = "Aim + at ${lm.name}, then tap"
    }

    private fun resetCalibration() {
        clearCalibration(); landmark = null
        calText = "Heading: compass (not calibrated)"
        calButton.text = "Calibrate heading"
    }

    private fun onCalibrateClicked() {
        if (landmark != null) {            // step 2: user is aiming the + at the landmark
            calibrateRequested = true
            return
        }
        val saved = loadLandmarks()
        if (saved.isEmpty()) { showNewLandmarkDialog(); return }
        val labels = saved.map { "%s  (%.5f, %.5f)".format(it.name, it.lat, it.lon) } +
                listOf("+ New landmark") + (if (headingOffsetDeg != null) listOf("Reset calibration") else emptyList())
        AlertDialog.Builder(this)
            .setTitle("Calibrate heading on…")
            .setItems(labels.toTypedArray()) { _, which ->
                when {
                    which < saved.size -> startAiming(saved[which])
                    which == saved.size -> showNewLandmarkDialog()
                    else -> resetCalibration()
                }
            }
            .setNegativeButton("Cancel", null)
            .show()
    }

    private fun showNewLandmarkDialog() {
        val input = EditText(this).apply {
            hint = "Main gate, 13.127105, 77.810559"
            inputType = InputType.TYPE_CLASS_TEXT
        }
        AlertDialog.Builder(this)
            .setTitle("New landmark")
            .setMessage("Google Maps (satellite): long-press a building corner / pole you can see, 30–100 m away. Copy its coordinates and paste here. A name in front is optional.")
            .setView(input)
            .setPositiveButton("Next") { _, _ ->
                val lm = parseLandmark(input.text.toString())
                if (lm == null) {
                    Toast.makeText(this, "Could not read lat, lon", Toast.LENGTH_SHORT).show()
                } else {
                    saveLandmark(lm)
                    startAiming(lm)
                }
            }
            .setNeutralButton("Reset") { _, _ -> resetCalibration() }
            .setNegativeButton("Cancel", null)
            .show()
    }

    /** Accepts "13.12, 77.81" or "Main gate, 13.12, 77.81": the first two decimal numbers are lat, lon. */
    private fun parseLandmark(s: String): Landmark? {
        val nums = Regex("-?\\d+\\.\\d+").findAll(s).map { it.value }.toList()
        if (nums.size < 2) return null
        val lat = nums[0].toDoubleOrNull() ?: return null
        val lon = nums[1].toDoubleOrNull() ?: return null
        if (lat !in -90.0..90.0 || lon !in -180.0..180.0) return null
        val name = s.substringBefore(nums[0]).trim().trimEnd(',', ':', '-').trim()
            .ifEmpty { "Landmark %.5f, %.5f".format(lat, lon) }
        return Landmark(name, lat, lon)
    }

    /** Yaw error actually in use: calibration if done, else Geospatial's own estimate. */
    private fun effectiveYawAccDeg(cam: GeospatialPose) =
        if (headingOffsetDeg != null) calYawUncDeg else cam.orientationYawAccuracy

    /** Sends confirmed, geolocated detections to the map server, at most once per second. */
    private fun uploadDetections(results: List<FusionDetection>, cam: GeospatialPose) {
        val now = System.currentTimeMillis()
        if (now - lastUploadMs < 1000) return
        val arr = JSONArray()
        for (d in results) {
            val lat = d.lat ?: continue
            val lon = d.lon ?: continue
            arr.put(JSONObject().apply {
                put("track_id", d.trackId)
                put("label", d.label)
                put("score", d.score.toDouble())
                d.meters?.let { put("distance_m", it.toDouble()) }
                put("lat", lat)
                put("lon", lon)
                d.sigma?.let { put("uncertainty_m", it) }
                put("depth_source", d.distSource ?: if (d.sizeBased) "size" else "depth")
                d.heightM?.let { put("height_m", it) }
                d.widthM?.let { put("width_m", it) }
                d.heightSigma?.let { put("height_sigma_m", it) }
                d.heightMethod?.let { put("height_method", it) }
            })
        }
        if (arr.length() == 0 || !uploadBusy.compareAndSet(false, true)) return
        lastUploadMs = now
        postDetections(arr, cam, arr.length()) { uploadBusy.set(false) }
    }

    /** Sends one batch to the map server on the upload thread. */
    private fun postDetections(arr: JSONArray, cam: GeospatialPose, count: Int, done: () -> Unit = {}) {
        val body = JSONObject().apply {
            put("session", sessionId)
            put("camera", JSONObject().apply {
                put("lat", cam.latitude); put("lon", cam.longitude)
                put("h_acc", cam.horizontalAccuracy); put("yaw_acc", effectiveYawAccDeg(cam))
            })
            put("detections", arr)
        }.toString()
        uploadExecutor.execute {
            var conn: HttpURLConnection? = null
            try {
                conn = (URL(serverUrl).openConnection() as HttpURLConnection).apply {
                    requestMethod = "POST"
                    connectTimeout = 3000; readTimeout = 3000
                    doOutput = true
                    setRequestProperty("Content-Type", "application/json")
                    serverToken?.let { setRequestProperty("X-Detection-Token", it) }
                    setRequestProperty("ngrok-skip-browser-warning", "true")   // harmless elsewhere
                }
                conn.outputStream.use { it.write(body.toByteArray()) }
                val code = conn.responseCode
                uploadText = when (code) {
                    in 200..299 -> "Upload: OK ($count objects)"
                    401 -> "Upload: wrong token (Server button -> Token)"
                    else -> "Upload: HTTP $code"
                }
                if (code in 200..299 && pendingCount() > 0) uploadPending()    // server is back
            } catch (e: Exception) {
                uploadText = "Upload failed: ${e.javaClass.simpleName} (check serverUrl / same Wi-Fi)"
            } finally {
                conn?.disconnect()
                done()
            }
        }
    }

    // ---- Measurements waiting to be uploaded ----
    // A measurement is first written to the phone and removed only after the server said OK, so a
    // field trip without internet loses nothing. The server ignores repeats (same session + id).
    private val pendingLock = Any()
    private fun pendingPrefs() = getSharedPreferences("pending_measurements", MODE_PRIVATE)
    private fun pendingCount() = synchronized(pendingLock) { pendingPrefs().all.size }

    private fun queueMeasurement(id: String, det: JSONObject, cam: GeospatialPose) {
        val body = JSONObject().apply {
            put("session", sessionId)
            put("camera", JSONObject().apply {
                put("lat", cam.latitude); put("lon", cam.longitude)
                put("h_acc", cam.horizontalAccuracy); put("yaw_acc", effectiveYawAccDeg(cam))
            })
            put("detections", JSONArray().put(det))
        }.toString()
        synchronized(pendingLock) { pendingPrefs().edit().putString("$sessionId:$id", body).commit() }
        uploadPending(showResult = true)
    }

    /** Sends everything that is waiting, on the upload thread. Stops at the first failure. */
    private fun uploadPending(showResult: Boolean = false) {
        if (uploadExecutor.isShutdown) return
        uploadExecutor.execute {
            val waiting = synchronized(pendingLock) { pendingPrefs().all.toList() }
            var problem: String? = null
            for ((key, body) in waiting) {
                var conn: HttpURLConnection? = null
                try {
                    conn = (URL(serverUrl).openConnection() as HttpURLConnection).apply {
                        requestMethod = "POST"
                        connectTimeout = 5000; readTimeout = 8000
                        doOutput = true
                        setRequestProperty("Content-Type", "application/json")
                        serverToken?.let { setRequestProperty("X-Detection-Token", it) }
                        setRequestProperty("ngrok-skip-browser-warning", "true")
                    }
                    conn.outputStream.use { it.write(body.toString().toByteArray()) }
                    val code = conn.responseCode
                    if (code in 200..299) synchronized(pendingLock) { pendingPrefs().edit().remove(key).commit() }
                    else problem = if (code == 401) "wrong token (Server button -> Token)" else "HTTP $code"
                } catch (e: Exception) {
                    problem = "no connection to the server"
                } finally { conn?.disconnect() }
                if (problem != null) break
            }
            val left = pendingCount()
            if (waiting.isNotEmpty()) uploadText =
                if (problem == null) "Upload: OK (${waiting.size} measurements)" else "Upload: $left waiting, $problem"
            if (showResult) runOnUiThread {
                if (!isFinishing) Toast.makeText(this,
                    if (problem == null) "On the map now" else "Saved on the phone, not on the map yet: $problem. It will be sent later.",
                    Toast.LENGTH_LONG).show()
            }
        }
    }

    /**
     * How far off the object's lat/lon could be (1-sigma, metres). Three independent parts:
     *  - where the phone is:        horizontal accuracy from Geospatial
     *  - which way the phone faces: a yaw error swings the point sideways by d * sin(yawErr)
     *  - how far the object is:     ARCore depth error, roughly 10% of the distance
     * Independent errors add in squares (root-sum-square), not directly.
     */
    private fun uncertaintyM(cam: GeospatialPose, d: Double, distErrFrac: Double = 0.10): Double {
        val yaw = Math.toRadians(effectiveYawAccDeg(cam).coerceAtMost(90.0))
        val sideways = d * sin(yaw)
        val radial = distErrFrac * d
        return sqrt(cam.horizontalAccuracy * cam.horizontalAccuracy + sideways * sideways + radial * radial)
    }

    private data class SizeEst(val h: Double, val w: Double, val hPx: Double, val wPx: Double)

    /**
     * Real height/width of the object from its box and its ARCore depth.
     *  1. Each box-edge midpoint becomes a ray from the camera (pinhole model, world frame).
     *  2. The object is modelled as a VERTICAL plane through its centre point (at depth Z),
     *     facing the camera horizontally. Intersecting the rays with it removes phone pitch.
     *  3. Height = vertical (world-Y) extent; width = horizontal extent of the other pair.
     *  4. Phone roll makes an axis-aligned box hug a tilted rectangle, inflating both sides by
     *     the other side * sin(roll). Undo it: H = (Hb cos r - Wb sin r) / (cos^2 r - sin^2 r).
     * Checked in simulation: pitch up to 35 deg, roll up to 20 deg -> 3-6% height error.
     * Width is the width SEEN FROM HERE (a car side-on gives its length).
     */
    private fun objectSize(frame: Frame, box: RectF, depthM: Float): SizeEst? = try {
        if (box.left < 0.01f || box.top < 0.01f || box.right > 0.99f || box.bottom > 0.99f) null   // cut by frame edge
        else run {
            val intr = frame.camera.imageIntrinsics
            val f = intr.focalLength; val c = intr.principalPoint; val dim = intr.imageDimensions
            val pose = frame.camera.pose
            val cam = pose.translation
            fun ray(nx: Float, ny: Float): FloatArray {
                val u = nx * dim[0]; val v = ny * dim[1]
                val p = pose.transformPoint(floatArrayOf((u - c[0]) / f[0], -(v - c[1]) / f[1], -1f))
                return floatArrayOf(p[0] - cam[0], p[1] - cam[1], p[2] - cam[2])   // camera-z component = 1
            }
            val cxN = box.centerX(); val cyN = box.centerY()
            val cd = ray(cxN, cyN)
            val pc = floatArrayOf(cam[0] + cd[0] * depthM, cam[1] + cd[1] * depthM, cam[2] + cd[2] * depthM)
            var nx = pc[0] - cam[0]; var nz = pc[2] - cam[2]
            val nLen = hypot(nx.toDouble(), nz.toDouble()).toFloat()
            if (nLen < 0.1f) return@run null
            nx /= nLen; nz /= nLen
            fun hit(a: Float, b: Float): FloatArray? {
                val d = ray(a, b)
                val denom = d[0] * nx + d[2] * nz
                if (denom < 1e-3f) return null
                val t = nLen / denom
                return floatArrayOf(cam[0] + d[0] * t, cam[1] + d[1] * t, cam[2] + d[2] * t)
            }
            val a1 = hit(box.left, cyN) ?: return@run null; val a2 = hit(box.right, cyN) ?: return@run null
            val b1 = hit(cxN, box.top) ?: return@run null;  val b2 = hit(cxN, box.bottom) ?: return@run null
            val aPx = (box.right - box.left) * dim[0].toDouble(); val bPx = (box.bottom - box.top) * dim[1].toDouble()
            val dyA = abs(a1[1] - a2[1]).toDouble(); val dyB = abs(b1[1] - b2[1]).toDouble()
            val bIsVertical = dyB >= dyA
            val (v1, v2) = if (bIsVertical) b1 to b2 else a1 to a2
            val (h1, h2) = if (bIsVertical) a1 to a2 else b1 to b2
            val hb = abs(v1[1] - v2[1]).toDouble()
            val wb = hypot((h1[0] - h2[0]).toDouble(), (h1[2] - h2[2]).toDouble())
            // Roll: world "up" seen in the camera frame vs the image axis we treat as vertical.
            val inv = pose.inverse()
            val o = inv.transformPoint(floatArrayOf(cam[0], cam[1], cam[2]))
            val up = inv.transformPoint(floatArrayOf(cam[0], cam[1] + 1f, cam[2]))
            val ux = (up[0] - o[0]).toDouble(); val uy = (up[1] - o[1]).toDouble()
            val (ax, ay) = if (bIsVertical) 0.0 to 1.0 else 1.0 to 0.0
            var r = atan2(ux * ay - uy * ax, ux * ax + uy * ay)
            r = ((r + Math.PI / 2) % Math.PI + Math.PI) % Math.PI - Math.PI / 2
            val cr = cos(r); val sr = abs(sin(r)); val den = cr * cr - sr * sr
            val (h, w) = if (abs(Math.toDegrees(r)) <= 30.0 && den > 0.3)
                ((hb * cr - wb * sr) / den) to ((wb * cr - hb * sr) / den) else hb to wb
            if (h !in 0.02..40.0 || w !in 0.0..60.0) null
            else SizeEst(h, w, if (bIsVertical) bPx else aPx, if (bIsVertical) aPx else bPx)
        }
    } catch (_: Exception) { null }

    // ================= Measure mode =================

    /** Measure button: off -> show adjustable box; on -> "Set box" starts measuring. */
    private fun onMeasureButton() {
        if (!measureMode) { toggleMeasureMode(); return }
        if (measuring || segBusy) return
        segCands.getOrNull(segIndex)?.let { sg ->          // a tapped shape is shown: measure that
            measuring = true
            pendingMeasureSeg = sg
            measureButton.text = "Measuring..."
            return
        }
        val r = overlay.editRect ?: return
        measuring = true
        overlay.measureRect = RectF(r)
        pendingMeasureViewRect = RectF(r)
        measureButton.text = "Measuring..."
    }

    private fun toggleMeasureMode() {
        measureMode = !measureMode
        measuring = false
        measureBox = null
        overlay.measureRect = null
        clearSegShape()
        if (measureMode) {
            // Default box in the middle of the screen; the user moves / resizes it.
            val w = overlay.width.toFloat(); val h = overlay.height.toFloat()
            overlay.editRect = RectF(w * 0.30f, h * 0.25f, w * 0.70f, h * 0.70f)
            measureButton.text = "Set box"
            serverButton.text = "Exit measure"
            calButton.visibility = View.GONE
            Toast.makeText(this, "TAP the object to outline it automatically, or move/resize the box; then press the button", Toast.LENGTH_LONG).show()
        } else {
            overlay.editRect = null
            measureButton.text = "Measure"
            serverButton.text = "Server"
            calButton.visibility = View.VISIBLE
        }
    }

    /**
     * Adjustable box: touch near a corner = drag that corner; touch inside = move the box;
     * two fingers = stretch width and height separately (finger spread in x and in y).
     */
    @android.annotation.SuppressLint("ClickableViewAccessibility")
    private fun setupMeasureTouch() {
        val handle = 80f
        val minSide = 60f
        var mode = 0                 // 0 none, 1 move, 2 corner, 3 pinch
        var corner = 0               // 0 TL, 1 TR, 2 BR, 3 BL
        var lastX = 0f; var lastY = 0f
        var startRect = RectF(); var startDx = 1f; var startDy = 1f
        var downX = 0f; var downY = 0f; var rectAtDown: RectF? = null; var moved = false
        overlay.setOnTouchListener { v, ev ->
            if (!measureMode) return@setOnTouchListener false
            if (measuring) return@setOnTouchListener true          // box locked while measuring
            // A quick tap (no drag) = "outline this object" via SAM.
            if (ev.actionMasked == android.view.MotionEvent.ACTION_DOWN) {
                downX = ev.x; downY = ev.y; rectAtDown = overlay.editRect?.let { RectF(it) }; moved = false
            }
            if (ev.actionMasked == android.view.MotionEvent.ACTION_MOVE && !moved &&
                hypot((ev.x - downX).toDouble(), (ev.y - downY).toDouble()) > 24.0) {
                moved = true
                if (segCands.isNotEmpty()) runOnUiThread { clearSegShape() }   // dragging = back to the box
            }
            if (ev.actionMasked == android.view.MotionEvent.ACTION_UP && !moved && ev.eventTime - ev.downTime < 350) {
                rectAtDown?.let { overlay.editRect = it }
                mode = 0
                handleShapeTap(ev.x, ev.y)
                return@setOnTouchListener true
            }
            val r = overlay.editRect ?: return@setOnTouchListener true
            val vw = v.width.toFloat(); val vh = v.height.toFloat()
            when (ev.actionMasked) {
                android.view.MotionEvent.ACTION_DOWN -> {
                    val x = ev.x; val y = ev.y
                    val corners = listOf(r.left to r.top, r.right to r.top, r.right to r.bottom, r.left to r.bottom)
                    val near = corners.indexOfFirst { (cx, cy) -> hypot((x - cx).toDouble(), (y - cy).toDouble()) < handle }
                    mode = when { near >= 0 -> { corner = near; 2 }; r.contains(x, y) -> 1; else -> 0 }
                    lastX = x; lastY = y
                }
                android.view.MotionEvent.ACTION_POINTER_DOWN -> if (ev.pointerCount >= 2) {
                    mode = 3
                    startRect = RectF(r)
                    startDx = max(abs(ev.getX(0) - ev.getX(1)), 40f)
                    startDy = max(abs(ev.getY(0) - ev.getY(1)), 40f)
                }
                android.view.MotionEvent.ACTION_MOVE -> {
                    val n = RectF(r)
                    when (mode) {
                        1 -> {
                            var dx = ev.x - lastX; var dy = ev.y - lastY
                            dx = dx.coerceIn(-n.left, vw - n.right); dy = dy.coerceIn(-n.top, vh - n.bottom)
                            n.offset(dx, dy); lastX = ev.x; lastY = ev.y
                        }
                        2 -> {
                            val x = ev.x.coerceIn(0f, vw); val y = ev.y.coerceIn(0f, vh)
                            when (corner) {
                                0 -> { n.left = min(x, n.right - minSide); n.top = min(y, n.bottom - minSide) }
                                1 -> { n.right = max(x, n.left + minSide); n.top = min(y, n.bottom - minSide) }
                                2 -> { n.right = max(x, n.left + minSide); n.bottom = max(y, n.top + minSide) }
                                else -> { n.left = min(x, n.right - minSide); n.bottom = max(y, n.top + minSide) }
                            }
                        }
                        3 -> if (ev.pointerCount >= 2) {
                            val sx = abs(ev.getX(0) - ev.getX(1)) / startDx
                            val sy = abs(ev.getY(0) - ev.getY(1)) / startDy
                            val hw = max(startRect.width() * sx / 2f, minSide / 2f)
                            val hh = max(startRect.height() * sy / 2f, minSide / 2f)
                            val cx = startRect.centerX(); val cy = startRect.centerY()
                            n.set((cx - hw).coerceAtLeast(0f), (cy - hh).coerceAtLeast(0f),
                                (cx + hw).coerceAtMost(vw), (cy + hh).coerceAtMost(vh))
                        }
                    }
                    if (mode != 0) overlay.editRect = n
                }
                android.view.MotionEvent.ACTION_POINTER_UP -> mode = 0      // lift one finger: stop pinch
                android.view.MotionEvent.ACTION_UP, android.view.MotionEvent.ACTION_CANCEL -> mode = 0
            }
            true
        }
    }

    /** Screen box -> ARCore image box (inverse of imageBoxToView). GL thread. */
    private fun viewBoxToImage(frame: Frame, r: RectF): RectF {
        val src = floatArrayOf(r.left, r.top, r.right, r.top, r.right, r.bottom, r.left, r.bottom)
        val dst = FloatArray(8)
        frame.transformCoordinates2d(Coordinates2d.VIEW, src, Coordinates2d.IMAGE_NORMALIZED, dst)
        val xs = floatArrayOf(dst[0], dst[2], dst[4], dst[6]); val ys = floatArrayOf(dst[1], dst[3], dst[5], dst[7])
        return RectF(xs.min().coerceIn(0f, 1f), ys.min().coerceIn(0f, 1f), xs.max().coerceIn(0f, 1f), ys.max().coerceIn(0f, 1f))
    }

    private fun startMeasurement(frame: Frame, viewRect: RectF) {
        measureBox = viewBoxToImage(frame, viewRect)
        measureViewRect = RectF(viewRect)
        measureMask = null; anchorWorld = null; anchorImg = null
        lastShapeSource = "box"; lastSamScore = null
        measureStartMs = System.currentTimeMillis()
        mOnFloor = 0; mOffFloor = 0
        listOf(mDist, mH, mW, mHSig, mLat, mLon, mSig, mHf, mHfSig, mGd, mGsd, mGh, mGw, mGsh, mDistH, mGLat, mGLon, mGSig)
            .forEach { it.clear() }
        mCam = null
    }

    /** Measure a tapped (SAM) shape: its tight box plus the mask itself. */
    private fun startMeasurementSeg(frame: Frame, sg: SegMask) {
        val box = uprightBoxToImage(sg.boxUp, sg.deg)
        val sh = anchorShiftFor(frame, sg.anchorW, sg.anchorI)
        startMeasurement(frame, imageBoxToView(frame, RectF(box).apply { offset(sh[0], sh[1]) }))
        measureBox = box                        // unshifted; collectMeasurement adds the live shift
        measureMask = sg
        anchorWorld = sg.anchorW; anchorImg = sg.anchorW?.let { sg.anchorI }
        lastShapeSource = "sam"; lastSamScore = sg.score
    }

    /** Collects depth, size and location for the drawn box for measureDurationMs, then asks for a name. */
    private fun collectMeasurement(frame: Frame, s: Session) {
        val box0 = measureBox ?: return
        val now = System.currentTimeMillis()
        // The user steps sideways while measuring, so the object moves on screen. Follow it:
        // re-project the object's 3D point and shift the box (and mask) by how much it moved.
        val shift = anchorShift(frame)
        val box = RectF(box0).apply { offset(shift[0], shift[1]) }
        val vrNow = imageBoxToView(frame, box)
        val mask = measureMask
        val inMask: ((Float, Float) -> Boolean)? = mask?.let { mk -> { x: Float, y: Float -> maskAt(mk, x - shift[0], y - shift[1]) } }
        if (mask != null) overlay.maskOutline = outlineToView(frame, mask, shift[0], shift[1])
        else overlay.measureRect = vrNow
        val eRaw = DepthSampler.estimateForBox(frame, box, minConfidence = 0, gridSize = if (mask != null) 11 else 7,
            inMask = inMask, inset = if (mask != null) 0.02f else 0.20f)
        eRaw.timestampNs?.let { ts -> if (ts != lastDepthTs) { lastDepthTs = ts; lastDepthChangeMs = now } }
        val stale = eRaw.timestampNs != null && now - lastDepthChangeMs > staleDepthMs
        val z = if (stale) null else eRaw.meters
        if (z != null && anchorWorld == null) {        // first good depth: remember where the object is in 3D
            anchorWorld = unprojectImage(frame, box.centerX(), box.centerY(), z)
            anchorImg = floatArrayOf(box0.centerX(), box0.centerY())
        }
        val earth = if (geospatialEnabled) s.earth?.takeIf {
            it.earthState == Earth.EarthState.ENABLED && it.trackingState == TrackingState.TRACKING } else null
        val camNow = earth?.cameraGeospatialPose
        val geoOk = earth != null && camNow != null && camNow.horizontalAccuracy <= maxHAccM
        // Ground-plane estimate: no depth needed, so it also works for far objects (trees at 20 m).
        val gy = findGroundY(s, frame.camera.pose.ty())
        if (gy != null) groundEstimate(frame, vrNow, gy)?.let { g ->
            mGd.add(g.dist); mGsd.add(g.sigmaD); mGh.add(g.h); mGw.add(g.w); mGsh.add(g.sigmaH)
            when (baseOnFloor(frame, vrNow, g)) { true -> mOnFloor++; false -> mOffFloor++; null -> {} }
            if (geoOk) worldToLatLon(frame, earth!!, camNow!!, g.base)?.let { ll ->
                mGLat.add(ll.first); mGLon.add(ll.second); mGSig.add(uncertaintyM(camNow, g.dist, g.sigmaD / g.dist)); mCam = camNow
            }
        }
        if (z != null) {
            mDist.add(z.toDouble())
            depthHorizontal(frame, box, z)?.let { mDistH.add(it) }
            val spreadOk = eRaw.spreadM != null && eRaw.spreadM / z <= maxSpreadFrac
            if (spreadOk) objectSize(frame, box, z)?.let { sz -> mH.add(sz.h); mW.add(sz.w); mHSig.add(sizeSigma(sz)) }
            floorHeight(frame, vrNow, z)?.let { fl -> mHf.add(fl.h); mHfSig.add(fl.sigma) }
            if (geoOk) {
                geolocate(frame, earth!!, camNow!!, box, z)?.let { g ->
                    mLat.add(g.first); mLon.add(g.second); mSig.add(uncertaintyM(camNow, z.toDouble())); mCam = camNow
                }
            }
        }
        if (now - measureStartMs < measureDurationMs) return
        // Done: summarise with medians.
        measureBox = null
        measureMask = null; anchorWorld = null; anchorImg = null
        val hBox = median(mH); val hFloor = median(mHf)
        val useFloor = mHf.size >= 3
        val dDepth = median(mDist); val dDepthH = median(mDistH)
        val dGround = if (mGd.size >= 3) median(mGd) else null
        val gSig = median(mGsd)
        // Ground wins when depth is missing, or when it agrees with depth and is more precise.
        // Field test 2 Nov: bottle on a table (depth 0.62 m, ground 0.98 m -> H +87%) and jeans on a
        // door passed the old agreement test. Now the object's BASE must be seen touching the floor:
        // depth at the bottom of the box must match where the floor is at that row.
        val offFloor = mOffFloor > mOnFloor
        val useGround = dGround != null && gSig != null && !offFloor && (dDepthH == null || mOnFloor >= 2 ||
                (abs(dGround - dDepthH) <= 3.0 * hypot(depthDistErrFrac * dDepthH, gSig) + 0.3 && gSig < depthDistErrFrac * dDepthH))
        val dist = if (useGround) dGround else dDepth
        val w = if (useGround) median(mGw) else median(mW)
        val h = when { useGround -> median(mGh); useFloor -> hFloor; else -> hBox }
        val hs = when { useGround -> median(mGsh); useFloor -> median(mHfSig); else -> median(mHSig) }
        val method = when { useGround -> "ground"; useFloor -> "floor"; hBox != null -> "box"; else -> "" }
        val distSource = if (useGround) "ground" else "depth"
        val lat = median(if (useGround) mGLat else mLat); val lon = median(if (useGround) mGLon else mLon)
        val sig = median(if (useGround) mGSig else mSig); val cam = mCam
        val nDepth = mDist.size; val nSize = if (useGround) mGh.size else mH.size
        runOnUiThread {
            measuring = false
            overlay.measureRect = null
            clearSegShape()
            measureButton.text = if (measureMode) "Set box" else "Measure"
            if (dist == null) {
                Toast.makeText(this, if (stale) "Depth frozen: step sideways slowly and try again"
                else "No distance: within ~8 m step sideways; farther away, point at the ground for 2-3 s first " +
                        "and keep the object's base inside the box", Toast.LENGTH_LONG).show()
                return@runOnUiThread
            }
            showSaveMeasurementDialog(dist, h, w, hs, lat, lon, sig, cam, nDepth, nSize, method, hBox, hFloor,
                distSource, dDepth, dGround)
        }
    }

    private fun showSaveMeasurementDialog(dist: Double, h: Double?, w: Double?, hs: Double?, lat: Double?, lon: Double?,
                                          sig: Double?, cam: GeospatialPose?, nDepth: Int, nSize: Int,
                                          method: String, hBox: Double?, hFloor: Double?,
                                          distSource: String, dDepth: Double?, dGround: Double?) {
        val summary = buildString {
            append("Distance: %.2f m (%s)\n".format(dist, if (distSource == "ground") "ground plane" else "ARCore depth"))
            if (distSource == "ground" && dDepth != null) append("  (depth said %.2f m)\n".format(dDepth))
            if (distSource == "depth" && dGround != null) append("  (ground plane said %.2f m)\n".format(dGround))
            if (h != null) {
                append("Height: %.2f ± %.2f m (%s method)\n".format(h, hs ?: 0.0, method))
                if (method == "floor" && hBox != null) append("  (box method would say %.2f m)\n".format(hBox))
                if (method == "box") append("  (no floor found under the box: point at the floor first)\n")
                append("Width (seen from here): %.2f m\n".format(w ?: 0.0))
            }
            else append("Height: not available (box mixes object and background, or touches the edge)\n")
            if (lat != null && lon != null) append("Location: %.6f, %.6f (±%.1f m)\n".format(lat, lon, sig ?: 0.0))
            else append("Location: no Geospatial fix (saved without map pin)\n")
            append("Samples: $nDepth depth, $nSize size")
            append(if (lastShapeSource == "sam") "\nShape: tapped outline (SAM, score %.2f)".format(lastSamScore ?: 0.0)
            else "\nShape: box")
        }
        val input = EditText(this).apply { hint = "Name, e.g. Neem tree near gate"; inputType = InputType.TYPE_CLASS_TEXT }
        AlertDialog.Builder(this)
            .setTitle("Measurement")
            .setMessage(summary)
            .setView(input)
            .setPositiveButton("Save") { _, _ ->
                val name = input.text.toString().trim().ifEmpty { "object ${measureCount + 1}" }
                    .replace(",", " ").replace("\n", " ").take(40)
                saveMeasurement(name, dist, h, w, hs, lat, lon, sig, cam, nDepth, nSize, method, hBox, hFloor,
                    distSource, dDepth, dGround)
            }
            .setNegativeButton("Discard", null)
            .show()
    }

    /** Saves to measurements.csv and, when it has a location, puts it on the map like a detection. */
    private fun saveMeasurement(name: String, dist: Double, h: Double?, w: Double?, hs: Double?, lat: Double?, lon: Double?,
                                sig: Double?, cam: GeospatialPose?, nDepth: Int, nSize: Int,
                                method: String, hBox: Double?, hFloor: Double?,
                                distSource: String, dDepth: Double?, dGround: Double?) {
        measureCount++
        try {
            if (measuresCsv == null) {
                val file = File(getExternalFilesDir(null), "measurements_v4.csv")
                val isNew = !file.exists()
                measuresCsv = BufferedWriter(FileWriter(file, true)).also {
                    if (isNew) it.write("time_ms,session,name,distance_m,height_m,height_sigma_m,width_m,obj_lat,obj_lon,uncertainty_m," +
                            "cam_lat,cam_lon,cam_h_acc_m,cam_yaw_acc_deg,heading_calibrated,depth_samples,size_samples," +
                            "height_method,height_box_m,height_floor_m,dist_source,distance_depth_m,distance_ground_m,shape_source,sam_score\n")
                }
            }
            fun f(x: Double?, p: Int) = x?.let { "%.${p}f".format(it) } ?: ""
            measuresCsv?.apply {
                write(listOf(System.currentTimeMillis().toString(), sessionId, name, f(dist, 2), f(h, 3), f(hs, 3), f(w, 3),
                    f(lat, 7), f(lon, 7), f(sig, 2), f(cam?.latitude, 7), f(cam?.longitude, 7), f(cam?.horizontalAccuracy, 2),
                    f(cam?.let { effectiveYawAccDeg(it) }, 2), if (headingOffsetDeg != null) "1" else "0",
                    nDepth.toString(), nSize.toString(), method, f(hBox, 3), f(hFloor, 3),
                    distSource, f(dDepth, 2), f(dGround, 2), lastShapeSource, f(lastSamScore, 3)).joinToString(",") + "\n")
                flush()
            }
        } catch (_: Exception) {}
        if (lat != null && lon != null && cam != null) {
            val det = JSONObject().apply {
                put("track_id", "M$measureCount")
                put("label", name); put("score", 1.0)
                put("distance_m", dist); put("lat", lat); put("lon", lon)
                sig?.let { put("uncertainty_m", it) }
                put("depth_source", if (distSource == "ground") "ground" else "manual")
                h?.let { put("height_m", it) }; w?.let { put("width_m", it) }; hs?.let { put("height_sigma_m", it) }
                put("height_method", method)
            }
            queueMeasurement("M$measureCount", det, cam)
            Toast.makeText(this, "Saved: $name. Sending to the map...", Toast.LENGTH_SHORT).show()
        } else {
            Toast.makeText(this, "Saved on the phone only: $name has no GPS position, so it cannot go on the map", Toast.LENGTH_LONG).show()
        }
    }

    // ================= Tap-to-segment (SAM) =================

    // Upright image <-> ARCore (sensor) image, both normalized 0..1. Inverse pairs of uprightBoxToImage.
    private fun uprightToImagePt(u: Float, v: Float, deg: Int): FloatArray = when (deg) {
        90 -> floatArrayOf(v, 1f - u); 180 -> floatArrayOf(1f - u, 1f - v); 270 -> floatArrayOf(1f - v, u)
        else -> floatArrayOf(u, v)
    }
    private fun imageToUprightPt(x: Float, y: Float, deg: Int): FloatArray = when (deg) {
        90 -> floatArrayOf(1f - y, x); 180 -> floatArrayOf(1f - x, 1f - y); 270 -> floatArrayOf(y, 1f - x)
        else -> floatArrayOf(x, y)
    }

    /** YOLO-seg mask (160x160 over the upright image) lookup for an ARCore-image point. */
    private fun segMaskAt(bits: ByteArray, x: Float, y: Float, deg: Int): Boolean {
        val up = imageToUprightPt(x, y, deg)
        val n = SegDetector.MASK_SIZE
        val i = (up[0] * n).toInt(); val j = (up[1] * n).toInt()
        if (i < 0 || j < 0 || i >= n || j >= n) return false
        return bits[j * n + i].toInt() != 0
    }

    /** Boundary cells of a YOLO-seg mask -> view pixels, for drawing the outline as dots. */
    private fun maskBoundaryToView(frame: Frame, bits: ByteArray, deg: Int, sx: Float, sy: Float): FloatArray? {
        val n = SegDetector.MASK_SIZE
        val pts = ArrayList<Float>()
        for (j in 0 until n) for (i in 0 until n) {
            if (bits[j * n + i].toInt() == 0) continue
            val edge = i == 0 || j == 0 || i == n - 1 || j == n - 1 ||
                    bits[j * n + i - 1].toInt() == 0 || bits[j * n + i + 1].toInt() == 0 ||
                    bits[(j - 1) * n + i].toInt() == 0 || bits[(j + 1) * n + i].toInt() == 0
            if (!edge) continue
            val p = uprightToImagePt((i + 0.5f) / n, (j + 0.5f) / n, deg)
            pts.add(p[0] + sx); pts.add(p[1] + sy)
        }
        if (pts.size < 6) return null
        var src = pts.toFloatArray()
        val maxPts = 500
        if (src.size / 2 > maxPts) {                // thin out long outlines
            val step = (src.size / 2 + maxPts - 1) / maxPts
            src = FloatArray((src.size / 2 + step - 1) / step * 2).also { o ->
                var k = 0; var q = 0
                while (k + 1 < src.size && q + 1 < o.size) { o[q] = src[k]; o[q + 1] = src[k + 1]; q += 2; k += 2 * step }
            }
        }
        val dst = FloatArray(src.size)
        frame.transformCoordinates2d(Coordinates2d.IMAGE_NORMALIZED, src, Coordinates2d.VIEW, dst)
        return dst
    }

    /** Is ARCore-image point (x, y) inside the mask? */
    private fun maskAt(m: SegMask, x: Float, y: Float): Boolean {
        val up = imageToUprightPt(x, y, m.deg)
        val i = (up[0] * m.w).toInt(); val j = (up[1] * m.h).toInt()
        if (i < 0 || j < 0 || i >= m.w || j >= m.h) return false
        return m.bits[j * m.w + i].toInt() != 0
    }

    /** Mask outline -> screen coordinates (x0, y0, x1, y1, ...), shifted by (sx, sy) in image coords. */
    private fun outlineToView(frame: Frame, m: SegMask, sx: Float, sy: Float): FloatArray? {
        if (m.polyUp.size < 6) return null
        val src = FloatArray(m.polyUp.size)
        var k = 0
        while (k < m.polyUp.size) {
            val p = uprightToImagePt(m.polyUp[k], m.polyUp[k + 1], m.deg)
            src[k] = p[0] + sx; src[k + 1] = p[1] + sy; k += 2
        }
        val dst = FloatArray(src.size)
        frame.transformCoordinates2d(Coordinates2d.IMAGE_NORMALIZED, src, Coordinates2d.VIEW, dst)
        return dst
    }

    /** ARCore image point + depth -> world point. */
    private fun unprojectImage(frame: Frame, x: Float, y: Float, z: Float, pose: Pose = frame.camera.pose): FloatArray {
        val intr = frame.camera.imageIntrinsics
        val f = intr.focalLength; val c = intr.principalPoint; val dim = intr.imageDimensions
        return pose.transformPoint(floatArrayOf((x * dim[0] - c[0]) / f[0] * z, -(y * dim[1] - c[1]) / f[1] * z, -z))
    }

    /** World point -> ARCore image point (normalized), or null if behind the camera. */
    private fun projectToImage(frame: Frame, p: FloatArray): FloatArray? {
        val pc = frame.camera.pose.inverse().transformPoint(p)
        if (pc[2] > -0.05f) return null
        val intr = frame.camera.imageIntrinsics
        val f = intr.focalLength; val c = intr.principalPoint; val dim = intr.imageDimensions
        val u = c[0] + f[0] * pc[0] / -pc[2]; val v = c[1] - f[1] * pc[1] / -pc[2]
        return floatArrayOf(u / dim[0], v / dim[1])
    }

    /** How far (image coords) the anchored object has moved since the measurement started. */
    private fun anchorShift(frame: Frame): FloatArray = anchorShiftFor(frame, anchorWorld, anchorImg)

    private fun anchorShiftFor(frame: Frame, a: FloatArray?, a0: FloatArray?): FloatArray {
        if (a == null || a0 == null) return floatArrayOf(0f, 0f)
        val p = projectToImage(frame, a) ?: return floatArrayOf(0f, 0f)
        return floatArrayOf((p[0] - a0[0]).coerceIn(-0.3f, 0.3f), (p[1] - a0[1]).coerceIn(-0.3f, 0.3f))
    }

    private fun clearSegShape() {
        segCands = emptyList(); segIndex = 0
        overlay.maskOutline = null
        if (measureMode && !measuring) measureButton.text = "Set box"
    }

    /** UI thread: a tap inside the shown outline cycles to the next candidate; elsewhere asks SAM. */
    private fun handleShapeTap(x: Float, y: Float) {
        if (segBusy) return
        val outline = overlay.maskOutline
        if (segCands.size > 1 && outline != null && polygonBounds(outline).contains(x, y)) {
            segIndex = (segIndex + 1) % segCands.size
            segOutlineDirty = true
            val c = segCands[segIndex]
            Toast.makeText(this, "Shape ${segIndex + 1}/${segCands.size} (score %.2f)".format(c.score), Toast.LENGTH_SHORT).show()
            return
        }
        segBusy = true
        measureButton.text = "Finding shape..."
        pendingTapView = PointF(x, y)
    }

    private fun polygonBounds(p: FloatArray): RectF {
        val r = RectF(p[0], p[1], p[0], p[1]); var k = 2
        while (k + 1 < p.size) { r.union(p[k], p[k + 1]); k += 2 }
        return r
    }

    private fun segFail(msg: String) = runOnUiThread {
        segBusy = false
        measureButton.text = if (segCands.isNotEmpty()) "Measure shape" else "Set box"
        Toast.makeText(this, msg, Toast.LENGTH_LONG).show()
    }

    private fun serverBase(): String = serverUrl.removeSuffix("/").removeSuffix("/detections")

    /** GL thread: grab this camera frame upright as JPEG, then ask the server for the outline. */
    private fun captureAndSegment(frame: Frame, tap: PointF) {
        val deg = lastUprightDeg
        val bmp = try { frame.acquireCameraImage().use { yuvImageToBitmap(it) } } catch (_: Exception) {
            segFail("Camera image not ready, tap again"); return
        }
        val up = rotateBitmap(bmp, deg)
        if (up !== bmp) bmp.recycle()
        val jpeg = ByteArrayOutputStream().also { up.compress(Bitmap.CompressFormat.JPEG, 85, it) }.toByteArray()
        up.recycle()
        val n = viewPointToImage(frame, tap.x, tap.y)
        val t = imageToUprightPt(n[0], n[1], deg)
        // Depth under the finger -> 3D anchor, so the outline stays on the object if the phone moves.
        val zTap = DepthSampler.quantileForRegion(frame, RectF(n[0] - 0.02f, n[1] - 0.02f, n[0] + 0.02f, n[1] + 0.02f), 0.5f)
        val aW = zTap?.let { unprojectImage(frame, n[0], n[1], it) }
        val aI = floatArrayOf(n[0], n[1])
        segExecutor.execute { requestSegment(jpeg, t[0], t[1], deg, aW, aI) }
    }

    /** Background thread: POST /segment, parse up to 3 candidate outlines (best first). */
    private fun requestSegment(jpeg: ByteArray, u: Float, v: Float, deg: Int, aW: FloatArray?, aI: FloatArray) {
        var conn: HttpURLConnection? = null
        try {
            val body = JSONObject().apply {
                put("image", android.util.Base64.encodeToString(jpeg, android.util.Base64.NO_WRAP))
                put("points", JSONArray().put(JSONArray().put(u.toDouble()).put(v.toDouble())))
            }.toString()
            conn = (URL(serverBase() + "/segment").openConnection() as HttpURLConnection).apply {
                requestMethod = "POST"; connectTimeout = 4000; readTimeout = 30000; doOutput = true
                setRequestProperty("Content-Type", "application/json")
                serverToken?.let { setRequestProperty("X-Detection-Token", it) }
                setRequestProperty("ngrok-skip-browser-warning", "true")
            }
            conn.outputStream.use { it.write(body.toByteArray()) }
            if (conn.responseCode !in 200..299) { segFail("Segment: server said HTTP ${conn.responseCode}"); return }
            val json = JSONObject(conn.inputStream.bufferedReader().readText())
            val arr = json.optJSONArray("candidates") ?: JSONArray()
            val list = ArrayList<SegMask>()
            for (i in 0 until arr.length()) {
                val c = arr.getJSONObject(i)
                val b = c.getJSONArray("bbox")
                val mk = c.getJSONObject("mask")
                val polyJ = c.optJSONArray("polygon") ?: JSONArray()
                val poly = FloatArray(polyJ.length() * 2)
                for (k in 0 until polyJ.length()) {
                    val pt = polyJ.getJSONArray(k); poly[2 * k] = pt.getDouble(0).toFloat(); poly[2 * k + 1] = pt.getDouble(1).toFloat()
                }
                list.add(SegMask(deg, mk.getInt("w"), mk.getInt("h"),
                    android.util.Base64.decode(mk.getString("data"), android.util.Base64.DEFAULT),
                    RectF(b.getDouble(0).toFloat(), b.getDouble(1).toFloat(), b.getDouble(2).toFloat(), b.getDouble(3).toFloat()),
                    poly, c.optDouble("score", 0.0), c.optDouble("area", 0.0), aW, aI))
            }
            if (list.isEmpty()) { segFail("No object found there, tap again on the object"); return }
            segCands = list; segIndex = 0; segOutlineDirty = true
            runOnUiThread {
                segBusy = false
                measureButton.text = "Measure shape"
                val best = list[0]
                val hint = if (best.area > 0.35) " This looks like floor/sky/wall: tap the object itself." else
                    if (list.size > 1) " Tap inside it to try the next shape." else ""
                Toast.makeText(this, "Shape found (score %.2f).%s".format(best.score, hint), Toast.LENGTH_LONG).show()
            }
        } catch (e: Exception) {
            segFail("Segment failed: ${e.javaClass.simpleName} (is the laptop server running with SAM?)")
        } finally { conn?.disconnect() }
    }

    // ================= Ground-plane method =================
    private data class GroundEst(val dist: Double, val base: FloatArray, val h: Double, val w: Double,
                                 val sigmaD: Double, val sigmaH: Double)

    /** Height (world Y) of the ground: the biggest upward plane at least 0.5 m below the phone. */
    private fun findGroundY(s: Session, camY: Float): Float? = try {
        s.getAllTrackables(Plane::class.java)
            .filter { it.type == Plane.Type.HORIZONTAL_UPWARD_FACING && it.trackingState == TrackingState.TRACKING &&
                    it.subsumedBy == null && it.centerPose.ty() < camY - 0.5f }
            .maxByOrNull { it.extentX * it.extentZ }?.centerPose?.ty()
    } catch (_: Exception) { null }

    /** World-frame direction of the ray through a screen point (camera-z component = 1). */
    private fun viewRay(frame: Frame, x: Float, y: Float): FloatArray {
        val n = viewPointToImage(frame, x, y)
        val intr = frame.camera.imageIntrinsics
        val f = intr.focalLength; val c = intr.principalPoint; val dim = intr.imageDimensions
        val pose = frame.camera.pose; val cam = pose.translation
        val p = pose.transformPoint(floatArrayOf((n[0] * dim[0] - c[0]) / f[0], -(n[1] * dim[1] - c[1]) / f[1], -1f))
        return floatArrayOf(p[0] - cam[0], p[1] - cam[1], p[2] - cam[2])
    }

    /**
     * Distance and size from the ground plane, no depth needed (so it works far beyond 8 m):
     *  1. The ray through the box's bottom-centre meets the ground at the object's base B.
     *     Horizontal distance = |B - camera|.
     *  2. A vertical plane through B, facing the camera, catches the rays through the box top
     *     and sides: height = top.y - ground, width = left-right distance.
     * Error: d = h / tan(a)  =>  sigma_d = d^2 / h * sigma_a, with sigma_a from ~3 px of box-bottom
     * placement and ~0.3 deg of ground slope. Simulated: 10 m -> ~6%, 20 m -> ~11%.
     * Assumes the object stands on that ground and its bottom edge is visible.
     */
    private fun groundEstimate(frame: Frame, vr: RectF, groundY: Float): GroundEst? = try {
        run {
            if (vr.bottom > viewportHeight - 4f || vr.top < 2f) return@run null      // base or top cut off
            val cam = frame.camera.pose.translation
            val camH = (cam[1] - groundY).toDouble()
            if (camH < 0.3) return@run null
            val db = viewRay(frame, vr.centerX(), vr.bottom)
            if (db[1] > -1e-4f) return@run null                                       // bottom edge above the horizon
            val t = (groundY - cam[1]) / db[1]
            val base = floatArrayOf(cam[0] + db[0] * t, groundY, cam[2] + db[2] * t)
            val dx = (base[0] - cam[0]).toDouble(); val dz = (base[2] - cam[2]).toDouble()
            val dist = hypot(dx, dz)
            if (dist !in 0.5..60.0) return@run null
            val nx = dx / dist; val nz = dz / dist
            fun onPlane(x: Float, y: Float): FloatArray? {
                val r = viewRay(frame, x, y)
                val den = r[0] * nx + r[2] * nz
                if (den < 1e-3) return null
                val k = (dist / den).toFloat()
                return floatArrayOf(cam[0] + r[0] * k, cam[1] + r[1] * k, cam[2] + r[2] * k)
            }
            val top = onPlane(vr.centerX(), vr.top) ?: return@run null
            val l = onPlane(vr.left, vr.centerY()) ?: return@run null
            val r = onPlane(vr.right, vr.centerY()) ?: return@run null
            val h = (top[1] - groundY).toDouble()
            val w = hypot((l[0] - r[0]).toDouble(), (l[2] - r[2]).toDouble())
            if (h !in 0.05..40.0) return@run null
            val fpx = frame.camera.imageIntrinsics.focalLength[1].toDouble()
            val sigA = hypot(3.0 / fpx, Math.toRadians(0.3))
            val sigD = dist * dist / camH * sigA
            val sigH = hypot(h * sigD / dist, 3.0 * dist / fpx)
            GroundEst(dist, base, h, w, sigD, sigH)
        }
    } catch (_: Exception) { null }

    /**
     * Use the ground estimate? Only if it is more precise than ARCore depth (sigma 10%) and,
     * when depth exists, the two agree within 3 sigma (otherwise the object is not standing on
     * that ground, e.g. a bottle on a table, so the ground answer would be wrong).
     */
    /**
     * Does the object really stand on the floor? Compare ARCore depth in a thin strip at the bottom
     * of the box with the depth the floor would have there (camera Z of the ground point under the
     * box). On the floor they match; a bottle on a table or jeans on a door are much nearer.
     * null = no depth there (far away / not ready): cannot tell.
     */
    private fun baseOnFloor(frame: Frame, vr: RectF, g: GroundEst): Boolean? {
        val strip = RectF(vr.left + vr.width() * 0.2f, vr.bottom - vr.height() * 0.08f,
            vr.right - vr.width() * 0.2f, vr.bottom)
        val zMeas = DepthSampler.quantileForRegion(frame, viewBoxToImage(frame, strip), 0.5f) ?: return null
        val zFloor = -frame.camera.pose.inverse().transformPoint(g.base)[2]
        if (zFloor <= 0.2f || zFloor > 7.5f) return null          // floor beyond depth range: no test
        return abs(zMeas - zFloor) <= max(0.12f, 0.15f * zFloor)
    }

    private fun chooseGround(frame: Frame, box: RectF, depthZ: Float?, g: GroundEst): Boolean {
        if (depthZ == null) return true
        val hd = depthHorizontal(frame, box, depthZ) ?: return false
        val sd = depthDistErrFrac * hd
        val agree = abs(g.dist - hd) <= 3.0 * hypot(sd, g.sigmaD) + 0.3
        return agree && g.sigmaD < sd
    }

    /** Horizontal distance of the box centre at ARCore depth Z (to compare with the ground method). */
    private fun depthHorizontal(frame: Frame, box: RectF, z: Float): Double? = try {
        val intr = frame.camera.imageIntrinsics
        val f = intr.focalLength; val c = intr.principalPoint; val dim = intr.imageDimensions
        val pose = frame.camera.pose; val cam = pose.translation
        val p = pose.transformPoint(floatArrayOf((box.centerX() * dim[0] - c[0]) / f[0] * z,
            -(box.centerY() * dim[1] - c[1]) / f[1] * z, -z))
        hypot((p[0] - cam[0]).toDouble(), (p[2] - cam[2]).toDouble())
    } catch (_: Exception) { null }

    private data class FloorEst(val h: Double, val sigma: Double)

    /** One screen point -> normalized ARCore image point. */
    private fun viewPointToImage(frame: Frame, x: Float, y: Float): FloatArray {
        val out = FloatArray(2)
        frame.transformCoordinates2d(Coordinates2d.VIEW, floatArrayOf(x, y), Coordinates2d.IMAGE_NORMALIZED, out)
        return out
    }

    /**
     * Height of an object that stands on a floor or table: TOP POINT minus FLOOR.
     * The box method treats the object as a flat wall, so a deep object seen from above
     * (chair seat, car bonnet) adds its depth to the height: field test chair +51..+88%.
     *  1. Floor: hit-test the bottom-centre of the box against ARCore's horizontal planes
     *     (inside a detected polygon first, else the lowest upward-facing plane = the floor).
     *  2. Top: depth in a thin strip along the box top, 25th percentile = the object's own
     *     near surface, not the wall behind a thin backrest.
     *  3. Height = world-Y of the top point - world-Y of the floor. Tilt-free by construction.
     * Simulated on a chair-shaped object: box method +21..+66%, this method 0..1%.
     */
    private fun floorHeight(frame: Frame, viewRect: RectF, centreDepthM: Float): FloorEst? = try {
        run {
            val pose = frame.camera.pose
            val cam = pose.translation
            val hits = frame.hitTest(viewRect.centerX(), viewRect.bottom - 2f).filter { h ->
                val t = h.trackable
                t is Plane && t.type == Plane.Type.HORIZONTAL_UPWARD_FACING && t.trackingState == TrackingState.TRACKING
            }
            if (hits.isEmpty()) return@run null
            val hit = hits.firstOrNull { (it.trackable as Plane).isPoseInPolygon(it.hitPose) }
                ?: hits.minByOrNull { it.hitPose.ty() } ?: return@run null
            val floorY = hit.hitPose.ty()
            if (floorY > cam[1] - 0.15f) return@run null                 // a "floor" above the phone: wrong plane
            val intr = frame.camera.imageIntrinsics
            val f = intr.focalLength; val c = intr.principalPoint; val dim = intr.imageDimensions
            // The base must be near the object: compare with the box centre's horizontal distance.
            val cn = viewPointToImage(frame, viewRect.centerX(), viewRect.centerY())
            val cp = pose.transformPoint(floatArrayOf((cn[0] * dim[0] - c[0]) / f[0] * centreDepthM,
                -(cn[1] * dim[1] - c[1]) / f[1] * centreDepthM, -centreDepthM))
            val dCentre = hypot((cp[0] - cam[0]).toDouble(), (cp[2] - cam[2]).toDouble())
            val dBase = hypot((hit.hitPose.tx() - cam[0]).toDouble(), (hit.hitPose.tz() - cam[2]).toDouble())
            if (abs(dBase - dCentre) > max(0.8, 0.5 * dCentre)) return@run null
            // Top strip: middle 40% of the width, top 12% of the height.
            val stripH = max(viewRect.height() * 0.12f, 12f)
            val strip = RectF(viewRect.centerX() - viewRect.width() * 0.2f, viewRect.top + 1f,
                viewRect.centerX() + viewRect.width() * 0.2f, viewRect.top + stripH)
            val zTop = DepthSampler.quantileForRegion(frame, viewBoxToImage(frame, strip), 0.25f) ?: return@run null
            val tn = viewPointToImage(frame, viewRect.centerX(), viewRect.top)
            val top = pose.transformPoint(floatArrayOf((tn[0] * dim[0] - c[0]) / f[0] * zTop,
                -(tn[1] * dim[1] - c[1]) / f[1] * zTop, -zTop))
            val h = (top[1] - floorY).toDouble()
            if (h !in 0.05..15.0) return@run null
            // 1-sigma: plane 2 cm, box top placement ~4 px at zTop, depth error mostly along the ray (~0.3 of 10%).
            val sigma = sqrt(0.02 * 0.02 + (4.0 * zTop / f[1]).let { it * it } + (0.03 * zTop).let { it * it } + (0.03 * h).let { it * it })
            FloorEst(h, sigma)
        }
    } catch (_: Exception) { null }

    /** 1-sigma height error: depth 10%, box looseness 5%, plus about 4 px of box jitter. */
    private fun sizeSigma(z: SizeEst): Double {
        val rel = sqrt(0.10 * 0.10 + 0.05 * 0.05 + (4.0 / max(z.hPx, 1.0)).let { it * it })
        return z.h * rel
    }

    /**
     * Distance from apparent size: d = f * H / h. Uses the image axis that is vertical on screen
     * (the CPU image is landscape, so with a 90/270 rotation the vertical is the image x-axis).
     * Returns null for unknown classes or boxes cut by the image edge (height would be too small).
     */
    private fun sizeDistance(frame: Frame, label: String, box: RectF): Float? {
        val realH = typicalHeightM[label] ?: return null
        val intr = frame.camera.imageIntrinsics
        val dim = intr.imageDimensions; val f = intr.focalLength
        val sideways = lastUprightDeg == 90 || lastUprightDeg == 270
        val lo = if (sideways) box.left else box.top
        val hi = if (sideways) box.right else box.bottom
        if (lo <= 0.01f || hi >= 0.99f) return null          // truncated by the frame edge
        val hPx = (hi - lo) * (if (sideways) dim[0] else dim[1])
        val focal = if (sideways) f[0] else f[1]
        if (hPx < 8f) return null
        val dist = (focal * realH / hPx).toFloat()
        return if (dist in 0.5f..40f) dist else null
    }

    private fun median(xs: List<Double>): Double? =
        if (xs.isEmpty()) null else xs.sorted().let { it[it.size / 2] }

    // v2 file: new columns, so it does not mix with the old detections.csv.
    private fun openCsv(): BufferedWriter? = try {
        val file = File(getExternalFilesDir(null), "detections_v6.csv")
        val isNew = !file.exists()
        BufferedWriter(FileWriter(file, true)).also {
            if (isNew) {
                it.write("time_ms,session,track_id,label,score,distance_m,raw_distance_m,obj_lat,obj_lon,uncertainty_m," +
                        "cam_lat,cam_lon,cam_h_acc_m,cam_yaw_acc_deg,vps,heading_calibrated,depth_source,size_distance_m," +
                        "height_m,width_m,height_sigma_m,depth_spread_m,depth_age_ms,height_method,dist_source,distance_depth_m,distance_ground_m\n")
                it.flush()
            }
        }
    } catch (_: Exception) { null }

    private fun logCsv(d: FusionDetection, cam: GeospatialPose) {
        val w = csv ?: return
        try {
            val vps = if (vpsText.contains("available (")) 1 else 0
            w.write("${System.currentTimeMillis()},$sessionId,${d.trackId},${d.label},%.2f,%s,%s,%.7f,%.7f,%.2f,%.7f,%.7f,%.2f,%.2f,%d,%d,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s\n".format(
                d.score,
                d.meters?.let { "%.2f".format(it) } ?: "",
                d.rawMeters?.let { "%.2f".format(it) } ?: "",
                d.lat, d.lon, d.sigma ?: -1.0,
                cam.latitude, cam.longitude, cam.horizontalAccuracy, effectiveYawAccDeg(cam), vps,
                if (headingOffsetDeg != null) 1 else 0, if (d.sizeBased) "size" else "depth",
                d.sizeMeters?.let { "%.2f".format(it) } ?: "",
                d.heightM?.let { "%.3f".format(it) } ?: "", d.widthM?.let { "%.3f".format(it) } ?: "",
                d.heightSigma?.let { "%.3f".format(it) } ?: "", d.depthSpread?.let { "%.3f".format(it) } ?: "",
                d.depthAgeMs?.toString() ?: "", d.heightMethod ?: "", d.distSource ?: "",
                d.depthDist?.let { "%.2f".format(it) } ?: "", d.groundDist?.let { "%.2f".format(it) } ?: ""))
            if (round % 10 == 0) w.flush()
        } catch (_: Exception) {}
    }

    /** Maps a normalized box from ARCore image space to view pixels via ARCore itself. */
    private fun imageBoxToView(frame: Frame, b: RectF): RectF {
        val src = floatArrayOf(b.left, b.top, b.right, b.top, b.right, b.bottom, b.left, b.bottom)
        val dst = FloatArray(8)
        frame.transformCoordinates2d(Coordinates2d.IMAGE_NORMALIZED, src, Coordinates2d.VIEW, dst)
        val xs = floatArrayOf(dst[0], dst[2], dst[4], dst[6])
        val ys = floatArrayOf(dst[1], dst[3], dst[5], dst[7])
        return RectF(xs.min(), ys.min(), xs.max(), ys.max())
    }

    private fun rotateBitmap(src: Bitmap, degrees: Int): Bitmap {
        if (degrees == 0) return src
        val m = Matrix().apply { postRotate(degrees.toFloat()) }
        return Bitmap.createBitmap(src, 0, 0, src.width, src.height, m, true)
    }

    private fun yuvImageToBitmap(image: android.media.Image): Bitmap =
        nv21ToBitmap(yuvImageToNv21(image), image.width, image.height)

    private fun yuvImageToNv21(image: android.media.Image): ByteArray {
        val w = image.width; val h = image.height
        val yp = image.planes[0]; val up = image.planes[1]; val vp = image.planes[2]
        val y = yp.buffer.duplicate(); val u = up.buffer.duplicate(); val v = vp.buffer.duplicate()
        val nv21 = ByteArray(w * h + w * h / 2)
        var out = 0
        for (row in 0 until h) { y.position(row * yp.rowStride); y.get(nv21, out, w); out += w }
        for (row in 0 until h / 2) for (col in 0 until w / 2) {
            nv21[out++] = v.get(row * vp.rowStride + col * vp.pixelStride)
            nv21[out++] = u.get(row * up.rowStride + col * up.pixelStride)
        }
        return nv21
    }

    private fun nv21ToBitmap(nv21: ByteArray, w: Int, h: Int): Bitmap {
        val stream = ByteArrayOutputStream()
        YuvImage(nv21, ImageFormat.NV21, w, h, null).compressToJpeg(Rect(0,0,w,h), 85, stream)
        val bytes = stream.toByteArray()
        return BitmapFactory.decodeByteArray(bytes,0,bytes.size) ?: throw IllegalStateException("Camera image conversion failed")
    }

    private fun drawCamera(uv: FloatArray) {
        if (program == 0 || cameraTextureId < 0) return
        val tex = directFloats(uv.size).apply { put(uv); position(0) }
        vertexBuffer.position(0); GLES20.glUseProgram(program)
        GLES20.glEnableVertexAttribArray(posHandle)
        GLES20.glVertexAttribPointer(posHandle,3,GLES20.GL_FLOAT,false,0,vertexBuffer)
        GLES20.glEnableVertexAttribArray(uvHandle)
        GLES20.glVertexAttribPointer(uvHandle,2,GLES20.GL_FLOAT,false,0,tex)
        GLES20.glActiveTexture(GLES20.GL_TEXTURE0)
        GLES20.glBindTexture(GLES11Ext.GL_TEXTURE_EXTERNAL_OES,cameraTextureId)
        GLES20.glUniform1i(samplerHandle,0); GLES20.glDrawArrays(GLES20.GL_TRIANGLE_STRIP,0,4)
        GLES20.glDisableVertexAttribArray(posHandle); GLES20.glDisableVertexAttribArray(uvHandle)
    }

    private fun makeProgram(): Int {
        val vs = compile(GLES20.GL_VERTEX_SHADER,"attribute vec4 aPosition;attribute vec2 aTexCoord;varying vec2 vTexCoord;void main(){gl_Position=aPosition;vTexCoord=aTexCoord;}")
        val fs = compile(GLES20.GL_FRAGMENT_SHADER,"#extension GL_OES_EGL_image_external : require\nprecision mediump float;varying vec2 vTexCoord;uniform samplerExternalOES uTexture;void main(){gl_FragColor=texture2D(uTexture,vTexCoord);}")
        val p = GLES20.glCreateProgram(); GLES20.glAttachShader(p,vs); GLES20.glAttachShader(p,fs); GLES20.glLinkProgram(p)
        val status = IntArray(1); GLES20.glGetProgramiv(p,GLES20.GL_LINK_STATUS,status,0)
        if (status[0] == 0) { val error = GLES20.glGetProgramInfoLog(p); GLES20.glDeleteProgram(p); throw IllegalStateException("GL link error: $error") }
        GLES20.glDeleteShader(vs); GLES20.glDeleteShader(fs); return p
    }

    private fun compile(type: Int, source: String): Int {
        val shader = GLES20.glCreateShader(type); GLES20.glShaderSource(shader,source); GLES20.glCompileShader(shader)
        val status = IntArray(1); GLES20.glGetShaderiv(shader,GLES20.GL_COMPILE_STATUS,status,0)
        if (status[0] == 0) { val error = GLES20.glGetShaderInfoLog(shader); GLES20.glDeleteShader(shader); throw IllegalStateException("GL shader error: $error") }
        return shader
    }

    private fun setStatus(message: String) {
        runOnUiThread { if (::statusView.isInitialized) statusView.text = message }
    }
}

/**
 * Inverse of rotating an image clockwise by [degrees]: takes a normalized box in the
 * rotated (upright) image and returns it in the original (sensor) image's normalized coords.
 * Forward rotations (u,v = rotated coords, x,y = original):
 *   90:  u = 1 - y, v = x      ->  x = v,     y = 1 - u
 *   180: u = 1 - x, v = 1 - y  ->  x = 1 - u, y = 1 - v
 *   270: u = y,     v = 1 - x  ->  x = 1 - v, y = u
 */
internal fun uprightBoxToImage(b: RectF, degrees: Int): RectF = when (degrees) {
    90 -> RectF(b.top, 1f - b.right, b.bottom, 1f - b.left)
    180 -> RectF(1f - b.right, 1f - b.bottom, 1f - b.left, 1f - b.top)
    270 -> RectF(1f - b.bottom, b.left, 1f - b.top, b.right)
    else -> RectF(b)
}

private data class FusionDetection(val label: String, val score: Float, val box: RectF, val viewBox: RectF, val trackId: Int, val meters: Float?, val validSamples: Int, val message: String, val lat: Double? = null, val lon: Double? = null,
                                   val sigma: Double? = null, val rawMeters: Float? = null, val sizeBased: Boolean = false,
                                   val sizeMeters: Float? = null,
                                   val heightM: Double? = null, val widthM: Double? = null, val heightSigma: Double? = null,
                                   val depthSpread: Float? = null, val depthAgeMs: Long? = null, val heightMethod: String? = null,
                                   val distSource: String? = null, val groundDist: Double? = null, val depthDist: Float? = null,
                                   val outline: FloatArray? = null,        // YOLO-seg boundary points in view pixels (x0, y0, x1, y1, ...)
                                   val masked: Boolean = false)            // depth was sampled on the outline, not the box

private class DepthDetectionOverlay(context: android.content.Context) : View(context) {
    @Volatile var detections: List<FusionDetection> = emptyList()
        set(value) { field = value; postInvalidate() }
    private val boxPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = android.graphics.Color.GREEN; style = Paint.Style.STROKE; strokeWidth = 5f }
    private val textPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = android.graphics.Color.WHITE; textSize = 30f; typeface = Typeface.DEFAULT_BOLD }
    private val bgPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xCC006400.toInt() }
    private val crossPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = android.graphics.Color.YELLOW; strokeWidth = 4f }
    // Measure mode: the box being dragged, and the box being measured.
    @Volatile var editRect: RectF? = null
        set(value) { field = value; postInvalidate() }
    private val segDotPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xFF22D3EE.toInt(); strokeWidth = 7f; strokeCap = Paint.Cap.ROUND }
    private val handlePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = android.graphics.Color.YELLOW; style = Paint.Style.FILL }
    @Volatile var maskOutline: FloatArray? = null
        set(value) { field = value; postInvalidate() }
    private val outlinePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xFF22D3EE.toInt(); style = Paint.Style.STROKE; strokeWidth = 6f }
    private val outlineFill = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0x4422D3EE; style = Paint.Style.FILL }
    @Volatile var measureRect: RectF? = null
        set(value) { field = value; postInvalidate() }
    private val measurePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = android.graphics.Color.YELLOW; style = Paint.Style.STROKE; strokeWidth = 6f
        pathEffect = DashPathEffect(floatArrayOf(24f, 12f), 0f)
    }
    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        val m = measureRect
        val e = editRect
        maskOutline?.let { o ->
            if (o.size >= 6) {
                val path = Path(); path.moveTo(o[0], o[1]); var k = 2
                while (k + 1 < o.size) { path.lineTo(o[k], o[k + 1]); k += 2 }
                path.close()
                canvas.drawPath(path, outlineFill); canvas.drawPath(path, outlinePaint)
            }
        }
        if (m == null && e != null && maskOutline == null) {
            canvas.drawRect(e, measurePaint)
            for ((x, y) in listOf(e.left to e.top, e.right to e.top, e.right to e.bottom, e.left to e.bottom))
                canvas.drawCircle(x, y, 18f, handlePaint)
            canvas.drawText("Move / resize, then Set box", e.left + 7f, (e.top - 12f).coerceAtLeast(30f), textPaint)
        }
        measureRect?.let {
            canvas.drawRect(it, measurePaint)
            canvas.drawText("Measuring... step sideways slowly", it.left + 7f, (it.top - 12f).coerceAtLeast(30f), textPaint)
        }
        // Centre "+" : aim this at the landmark when calibrating heading.
        val cx = width / 2f; val cy = height / 2f
        canvas.drawLine(cx - 30f, cy, cx + 30f, cy, crossPaint)
        canvas.drawLine(cx, cy - 30f, cx, cy + 30f, crossPaint)
        for (d in detections) {
            // viewBox is already in view pixels (ARCore handled rotation + crop).
            val r = d.viewBox
            d.outline?.let { canvas.drawPoints(it, segDotPaint) }
            canvas.drawRect(r, boxPaint)
            val dist = (d.meters?.let { "%.2f m".format(it) } ?: "Depth N/A") +
                    (d.heightM?.let { " · H %.2f m".format(it) } ?: "")
            val label = "${d.label} ID:${d.trackId} $dist"
            val top = (r.top - 38f).coerceAtLeast(0f)
            canvas.drawRect(r.left, top, (r.left + textPaint.measureText(label) + 14f).coerceAtMost(width.toFloat()), top + 38f, bgPaint)
            canvas.drawText(label, r.left + 7f, top + 28f, textPaint)
        }
    }
}
