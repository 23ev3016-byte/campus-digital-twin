# Campus Digital Twin

A digital twin of the RGIPT Bengaluru campus. A phone detects and measures real objects, a server puts them on a live map, and a 3D multiplayer tour shows them in the browser.

**[Open the live 3D tour](https://23ev3016-byte.github.io/campus-tour/)** (no install, about 33 MB, best on a laptop)

| Campus today, from above | A concept of the future campus |
|---|---|
| ![Campus today](docs/today.jpg) | ![Future concept](docs/future.jpg) |

## How it works

```mermaid
flowchart LR
  A[Android app<br>YOLO-seg + ARCore] -- detections + token --> B[Flask server]
  B -- admin login --> C[Live map]
  B -- object feed, every 3 s --> D[Unity WebGL tour]
  D -- visitor position --> B
  E[Visitor's phone<br>route and gate pass] <--> B
  F[Guard screen] <--> B
```

## What is in it

**Android app** ([android/](android), Kotlin)
- Finds objects with a YOLO segmentation model on the phone and estimates their distance and size with ARCore depth.
- Detection runs on its own thread. Each finished box is moved to the current camera frame, so slow detection does not block the camera.
- A measuring mode for trees and other fixed objects. Failed uploads wait in a queue and are sent again.

**Server** ([server/](server), Python and Flask)
- Live campus map with detections, photos and visitors.
- Separate access for admin, guard, phone app and public, with rate limits.
- Walking directions on real campus roads. The route is calculated on the visitor's phone.
- Gate pass: form with consent, guard approval, live position and alerts until exit. The guard screen beeps for a new alert. Records are deleted after 7 days.
- Campus Assistant: code answers questions about places and distances, and Google Gemini answers the rest from a list of campus facts. It never receives the visitor's position.
- Campus timeline from 2011 to 2025, based on old satellite pictures.

**3D tour** ([unity/](unity), C#, Unity 6, Photon Fusion)
- Walk around the campus. Visitors on the same link share one space (Photon Fusion).
- Buildings, courts, gate and fences modelled from site photos, map data and satellite pictures. Day, sunset and night, and a camera film.
- Year slider from January 2022 to today, with a view from above, plus a "Future" view based on a master plan picture. It is a concept, not an official plan.
- The player walks around buildings, trees, lamps and fences. An automated test checks this at more than 800,000 places.
- Shows objects measured by the phone app.
- 60 FPS in Chrome on a laptop with integrated graphics.

| Red hill, from the roundabout | Camera film, future view | Night |
|---|---|---|
| ![Hill](docs/hill.jpg) | ![Film](docs/film.jpg) | ![Night](docs/night.jpg) |

| Walking in the tour | Directions to the canteen | Campus timeline |
|---|---|---|
| ![Tour](docs/walk.jpg) | <img src="docs/navigation.jpg" alt="Walking directions" width="220"> | ![Timeline](docs/timeline.jpg) |

## Run the server

You need Python 3.10 or newer.

```bash
cd server
python -m venv venv
venv\Scripts\activate        # Linux or macOS: source venv/bin/activate
pip install -r requirements.txt
python app.py
```

Open http://127.0.0.1:10000. On first start the server creates the admin password, guard password and phone token, and prints them in its window. They are stored outside this folder.

| Optional setting | Use |
|---|---|
| `GEMINI_API_KEY` | Campus Assistant and photo descriptions |
| `ADMIN_PASSWORD`, `GUARD_PASSWORD`, `DETECTION_TOKEN` | Your own values instead of the created ones |
| `PASS_KEEP_DAYS` | Days to keep gate pass records (default 7) |

`campus_info.json` and the `restricted` places in `campus_routes.json` hold example values. Replace them with your own.

## Build the Android app

1. Open `android/` in Android Studio.
2. Put `ARCORE_API_KEY=your_key` in `~/.gradle/gradle.properties`. It is needed only for ARCore Geospatial.
3. Put a `yolov8n-seg.tflite` model next to `server/app.py`. The app downloads it from your server.
4. In the app, enter your server address and the phone token.

## Unity part

`unity/` holds the scripts and data written for this project. The full Unity project is not here because it uses third-party assets (Photon Fusion, tree and character models) that cannot be shared as source. Textures made from the site photos are left out too; `look_tools/` holds the scripts that made them. The finished build is in [campus-tour](https://github.com/23ev3016-byte/campus-tour).

## Status and limits

This is a working prototype, not a finished security product.

- The web tour, server and gate pass were tested on a laptop, with simulated GPS for the gate pass. A field test on campus is still to be done.
- Phone GPS is usually 5 to 10 m off outdoors and worse inside buildings. A browser stops sending the position when the phone is locked, and the guard then gets an alert.
- The multiplayer mode of the current build and its speed on phones are not tested yet.
- Some places in the 3D campus (courts, gate, fences, new building) are estimated from photos and can be a few metres off.
- The heights of unfinished buildings in the year slider are estimates. Building dates were read by eye from satellite pictures.

## Credits

Roads and buildings: OpenStreetMap contributors. Satellite pictures: Esri World Imagery and Wayback. Detection models: Ultralytics YOLO.

**Manas Mishra**, B.Tech Electrical Engineering (EV), RGIPT
