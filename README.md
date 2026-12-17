# LITE: Live Interactive Theater Engine

LITE is a low-cost Unity engine for interactive theater. It brings three live inputs into one game master console:

- **Audience voting.** Audience members scan a QR code and vote from their phones. They don't need to install an app.
- **Performer controllers.** A phone running ZIG SIM streams its motion sensors over OSC, so a performer can use it as a handheld controller.
- **Reactive digital set.** An overhead camera reads ArUco markers worn on performers' shoulders, and the digital set responds to where they stand.

Every show-level action is a single method. A sensor, a vote or the game master pressing a button all call that same method, so the manual override is the same code path as the automation. Lighting and sound stay in QLab, which LITE will trigger over OSC (not yet built).

<p align="center">
  <img src="./tilt_kermit.JPG" height="300" alt="A hand holds a phone running ZIG SIM, and a 3D Kermit puppet on screen tilts to match the phone">
  <img src="./Join the show.png" height="300" alt="Phone voting page asking 'What would Kermit like to eat?' with Apple and Orange options and a 12-second countdown">
</p>
<p align="center"><em>Left: Kermit follows the tilt of a phone running ZIG SIM. Right: the audience voting page.</em></p>

LITE is being built for *O, Canada!*, a zombie-apocalypse choose-your-own-adventure play.

## Repository layout

| Path | What it is |
|---|---|
| `Assets/TrackingComponent/` | Receives marker positions over OSC (`MarkerTracker`). Maps them onto the stage (`StagePlane`), moves the hitboxes (`MarkerHitbox`) and fires zone events (`ZoneTrigger`). |
| `Assets/AudienceComponent/` | Opens and closes votes (`AudienceVotes`, `VoteConsole`). Shows tallies, the vote-open banner, the join QR code and the scene selector. |
| `Assets/ControllerComponent/` | Aiming through `IAimSource` (`PhoneAimSource`), plus an aim beam and targets. |
| `Assets/Kermit Demo/` | Example puppet driven by the phone (`PhonePuppet/`, through `IPuppetInput`), with an untested Joy-Con version in `JoyCon Puppet/` and edible fruit zones. |
| `Assets/Scenes/KermitDemo.unity` | Demo scene. Display 1 is the console and Display 2 is the audience screen. |
| `Assets/extOSC/` | Third-party OSC library ([extOSC](https://github.com/Iam1337/extOSC)). |
| `External Code/Tracking/` | Python/OpenCV marker tracker, marker generator and a fake OSC sender for testing. |
| `External Code/Audience/` | Node.js vote relay and the phone voting page. See its [README](External%20Code/Audience/README.md). |

## Quick start

**Unity.** Open the project in Unity 6 (`6000.6.3f1`) and load `Assets/Scenes/KermitDemo.unity`. In Player settings, turn on **Allow downloads over HTTP** so the QR image can load. Press **R** to recenter the phone controller.

**Tracker** (Python 3 with `opencv-contrib-python`, `numpy` and `python-osc`):

```bash
cd "External Code/Tracking"
python generate_markers.py                        # print ArUco 4x4_50 markers
python detect_markers.py --ip <unity-ip> --port 9000
python fake_sender.py                              # test without a camera
```

The camera, resolution, detector and tracking settings are in `config.json`.

**Audience relay** (Node 18 or newer):

```bash
cd "External Code/Audience"
npm install && npm start      # npm test runs the tests, npm run simulate fakes an audience
```

**Phone controller.** In ZIG SIM, set the protocol to UDP and the format to OSC, enter the Unity machine's IP, and send quaternion, gravity, accel, gyro and touch.

## Ports and OSC messages

| Port | Use |
|---|---|
| UDP 9000 | Unity receives the tracker, the relay and ZIG SIM. |
| UDP 9001 | The relay receives vote commands from Unity. |
| HTTP 3000 | Phones load the voting page (`/qr` is the QR page, `/admin` is the admin page). |

| Message | Contents |
|---|---|
| `/marker/<id>` | `[x, y]`, normalized 0 to 1, origin at the top left. |
| `/marker/<id>/lost` | Sent once when a track expires. |
| `/vote/open`, `/close`, `/cancel`, `/force` | Unity to the relay. |
| `/vote/opened`, `/tally`, `/result` | The relay to Unity. |
| `/ZIGSIM/<device>/…` | Phone sensor data. |

## How tracking works

ArUco detection gives each marker its identity in every frame, so performers' identities don't swap when they cross. If blur makes a known marker undecodable, the tracker follows its last four corners with pyramidal Lucas–Kanade optical flow. It moves the track by the median displacement of those corners, rejects any jump over 150 px, smooths the result with velocity prediction and drops the track after 10 s without a successful decode. Every successful decode re-anchors the track. For reliable detection, a marker should appear at least about 50 px wide. With a 1080p camera covering 7.7 m, that means a marker about 20 cm wide.

<p align="center">
  <img src="./motion_blur.jpg" width="400" alt="Tracker view: a still marker labelled with red coordinates, and a motion-blurred marker in a moving hand labelled with blue optical-flow coordinates">
</p>
<p align="center"><em>Red coordinates: decoded ArUco position. Blue: optical-flow estimate while the marker is blurred.</em></p>

## Status

**Built:** the hybrid tracker, the Unity digital set, the game master console, the audience voting path (with a double-click override and a `forced` flag), the phone controller and the Kermit demo.

**Next:**
- QLab integration
- Testing in a real venue (lighting, LED wall, camera height, possibly infrared markers)
- A trial with a full audience on the venue network
- Testing the Joy-Con input
- A calibration routine for stage managers
- A UI for theater makers who don't code

**Known limits:**
- Phone yaw drifts until the controller is recentered.
- Optical flow carries no identity and drifts between successful decodes.
- Shadows, harsh lighting and performers lying down can still lose markers.
