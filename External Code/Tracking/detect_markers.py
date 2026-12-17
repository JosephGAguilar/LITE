"""
Opens a camera, detects ArUco markers (4x4_50 dictionary, matching generate_size_ladder.py), 
shows a live preview, and sends each marker's position over OSC.

OSC messages sent:
/marker/<id>: (x, y) position, normalized 0.0-1.0 across the frame

(0,0 = top-left of the image, y grows DOWNWARD)
(Positions may be optical-flow estimates during brief 
frames where the marker's ArUco code cannot be decoded.)

/marker/<id>/lost: 1 sent once when a marker hasn't been seen for `lost_after_frames` frames
"""

import argparse
import json
import os
import sys
import threading
import time

import cv2
import numpy as np

#you can adjust the parameters in the config.json file below to customize the tracking system to your specific camera and environment.
#this config was generated for an Epson ELPDC07 Document Camera, but you can modify the parameters to suit your needs.
#make sure to replace "127.0.0.1" with the actual IP address of the target device you want to send OSC messages to.

CONFIG_PATH = os.path.join(os.path.dirname(os.path.abspath(__file__)), "config.json")

DEFAULTS = {
    "camera_index": 1,  # OS camera device number; try 1, 2, 3...
    "frame_width": 1920,
    "frame_height": 1080,
    "camera_fps": 30,
    "camera_buffer_size": 1,  # 1 minimizes latency from camera buffering
    "camera_exposure": None,  # None keeps automatic exposure
    "detection_scale": 0.5,  # lower values improve speed but may reduce accuracy
    "lost_after_frames": 18,  # only used when tracking is off; ~0.6 s at 30 fps
    "send_osc": True,
    "target_ip": "127.0.0.1",
    "target_port": 9000,
    "show_preview": True,
    "tracking_enabled": True,
    "tracking_min_points": 2,  # minimum optical-flow points required to track
    "tracking_max_error": 80.0,
    "tracking_velocity_smoothing": 0.25,
    "tracking_position_smoothing": 0.65,
    "tracking_max_step": 150.0,
    "tracking_edge_margin": 40.0,
    "tracking_max_seconds": 10.0,
    "detector_win_min": 3,
    "detector_win_max": 53,
    "detector_win_step": 10,
    "min_marker_perimeter_rate": 0.02,  # rejects markers that are too small
    "camera_fourcc": "MJPG",
    "preview_scale": 0.5  # 0.5 reduces preview size only, not detection resolution
}

DICTIONARY = cv2.aruco.getPredefinedDictionary(cv2.aruco.DICT_4X4_50)

# load the config.json file if it exists, otherwise write the defaults to it.
def load_config():
    cfg = dict(DEFAULTS)
    if os.path.exists(CONFIG_PATH):
        with open(CONFIG_PATH) as f:
            cfg.update(json.load(f))
    else:
        with open(CONFIG_PATH, "w") as f:
            json.dump(DEFAULTS, f, indent=2)
        print(f"No config.json found -- wrote defaults to {CONFIG_PATH}")
    return cfg

#returns a function: grayscale image -> (corners, ids, rejected).
#handles both the newer and older ArUco APIs.
def make_detector(cfg):
    if hasattr(cv2.aruco, "ArucoDetector"):
        params = cv2.aruco.DetectorParameters()
    else:
        params = cv2.aruco.DetectorParameters_create()

    params.adaptiveThreshWinSizeMin = int(cfg["detector_win_min"])
    params.adaptiveThreshWinSizeMax = int(cfg["detector_win_max"])
    params.adaptiveThreshWinSizeStep = int(cfg["detector_win_step"])
    params.adaptiveThreshConstant = 7
    params.minOtsuStdDev = 3
    params.minMarkerPerimeterRate = float(cfg["min_marker_perimeter_rate"])
    params.cornerRefinementMethod = cv2.aruco.CORNER_REFINE_SUBPIX
    params.cornerRefinementWinSize = 5

    if hasattr(cv2.aruco, "ArucoDetector"):
        detector = cv2.aruco.ArucoDetector(DICTIONARY, params)
        return detector.detectMarkers
    return lambda gray: cv2.aruco.detectMarkers(gray, DICTIONARY, parameters=params)

#returns {marker_id: (center_x_px, center_y_px)} for everything detected.
def marker_centers(corners, ids):
    centers = {}
    if ids is None:
        return centers
    for c, marker_id in zip(corners, ids.flatten()):
        cx, cy = c.reshape(4, 2).mean(axis=0)
        centers[int(marker_id)] = (float(cx), float(cy))
    return centers


#returns {marker_id: four corner points} in the current image.
def marker_points(corners, ids):
    points = {}
    if ids is None:
        return points
    for c, marker_id in zip(corners, ids.flatten()):
        points[int(marker_id)] = c.reshape(4, 2).astype("float32")
    return points

#track known markers that ArUco could not decode in this frame.
def track_missing_markers(trackers, gray, detected_points, frame_shape, cfg):
    tracked_centers = {}
    min_points = max(int(cfg["tracking_min_points"]), 2)
    max_error = float(cfg["tracking_max_error"])
    velocity_smoothing = float(cfg["tracking_velocity_smoothing"])
    position_smoothing = float(cfg["tracking_position_smoothing"])
    max_step = float(cfg["tracking_max_step"])
    height, width = frame_shape[:2]

    for marker_id, tracker in list(trackers.items()):
        if marker_id in detected_points:
            continue

        tracker["missing"] += 1
        # follow the marker's 4 corners from the last frame into this one.
        old_points = tracker["points"].reshape(-1, 1, 2)
        new_points, status, errors = cv2.calcOpticalFlowPyrLK(
            tracker["gray"],
            gray,
            old_points,
            None,
            winSize=(21, 21),
            maxLevel=3,
            criteria=(
                cv2.TERM_CRITERIA_EPS | cv2.TERM_CRITERIA_COUNT,
                20,
                0.03,
            ),
        )
        # flow counts only if enough corners were found with low error,
        # and their median movement isn't an impossible jump.
        valid_flow = new_points is not None and status is not None
        if valid_flow:
            good = status.reshape(-1).astype(bool)
            if errors is not None:
                good &= errors.reshape(-1) <= max_error
            valid_flow = int(good.sum()) >= min_points

        if valid_flow:
            current_points = new_points.reshape(-1, 2)
            displacements = current_points[good] - old_points.reshape(-1, 2)[good]
            displacement = np.median(displacements, axis=0).astype("float32")
            valid_flow = float(np.linalg.norm(displacement)) <= max_step

        if valid_flow:
            # blend the measured position with a velocity-based prediction to reduce jitter.
            previous_center = tracker["center"]
            measured_center = previous_center + displacement
            tracker["velocity"] = (
                (1.0 - velocity_smoothing) * tracker["velocity"]
                + velocity_smoothing * displacement
            )
            predicted_center = previous_center + tracker["velocity"]
            tracker["center"] = (
                position_smoothing * measured_center
                + (1.0 - position_smoothing) * predicted_center
            )
            tracker["points"] = tracker["points"] + displacement
            tracker["confidence"] = min(
                1.0, float(good.sum()) / len(good) + 0.1
            )
        else:
            #keep a short-term prediction instead of dropping the marker on the first frame in which optical flow fails
            tracker["velocity"] *= 0.9
            tracker["center"] = tracker["center"] + tracker["velocity"]
            tracker["points"] = tracker["points"] + tracker["velocity"]
            tracker["confidence"] *= 0.92

        # only report it if it's still near the frame and hasn't been missing too long.
        center_x, center_y = tracker["center"]
        outside = (
            center_x < -float(cfg["tracking_edge_margin"])
            or center_x > width + float(cfg["tracking_edge_margin"])
            or center_y < -float(cfg["tracking_edge_margin"])
            or center_y > height + float(cfg["tracking_edge_margin"])
        )
        timed_out = tracker["missing"] / max(float(cfg["camera_fps"]), 1.0) >= float(
            cfg["tracking_max_seconds"]
        )
        if not outside and not timed_out:
            tracked_centers[marker_id] = (
                float(tracker["center"][0]),
                float(tracker["center"][1]),
            )

    return tracked_centers

#reads the camera on its own thread and always hands back the newest frame.
#without this, the camera's buffer fills while detection is busy and the picture lags and stutters.
#in this case, slow frames are simply skipped.
class LatestFrameReader:
    # set up shared state and start the background reading thread.
    def __init__(self, cap):
        self.cap = cap
        self.cond = threading.Condition()
        self.frame = None
        self.seq = 0
        self.last_seq = 0
        self.ok = True
        self.running = True
        self.thread = threading.Thread(target=self._loop, daemon=True)
        self.thread.start()

    # runs on the background thread: keep grabbing frames, overwriting the old one.
    def _loop(self):
        while self.running:
            ok, frame = self.cap.read()
            with self.cond:
                self.ok = ok
                if ok:
                    self.frame = frame
                    self.seq += 1
                self.cond.notify_all()
            if not ok:
                break

    # wait for a frame newer than the last one returned; fails after timeout seconds.
    def read(self, timeout=2.0):
        with self.cond:
            end = time.time() + timeout
            while self.seq == self.last_seq and self.ok and self.running:
                left = end - time.time()
                if left <= 0:
                    return False, None
                self.cond.wait(left)
            if self.seq == self.last_seq:
                return False, None
            self.last_seq = self.seq
            return True, self.frame

    # tell the background thread to exit.
    def stop(self):
        self.running = False


# open the camera and apply the format, size, fps, buffer and exposure from config.
def open_camera(cfg):
    t0 = time.time()
    index = cfg["camera_index"]
    if isinstance(index, int) and sys.platform == "darwin" and hasattr(cv2, "CAP_AVFOUNDATION"):
        cap = cv2.VideoCapture(index, cv2.CAP_AVFOUNDATION)
    else:
        cap = cv2.VideoCapture(index)
    if not cap.isOpened():
        return cap
    # ask for the compressed format FIRST, then size and rate, so the camera only renegotiates once. 
    if cfg.get("camera_fourcc"):
        cap.set(cv2.CAP_PROP_FOURCC, cv2.VideoWriter_fourcc(*cfg["camera_fourcc"]))
    cap.set(cv2.CAP_PROP_FRAME_WIDTH, cfg["frame_width"])
    cap.set(cv2.CAP_PROP_FRAME_HEIGHT, cfg["frame_height"])
    cap.set(cv2.CAP_PROP_FPS, cfg["camera_fps"])
    cap.set(cv2.CAP_PROP_BUFFERSIZE, cfg["camera_buffer_size"])
    if cfg["camera_exposure"] is not None:
        cap.set(cv2.CAP_PROP_EXPOSURE, cfg["camera_exposure"])
    print(f"Camera opened in {time.time() - t0:.1f} s", flush=True)
    return cap


# set everything up, then loop: read frame -> detect/track markers -> print, send osc, draw preview.
def main():
    # load settings; --ip / --port override config.json.
    cfg = load_config()
    parser = argparse.ArgumentParser()
    parser.add_argument("--ip", help="OSC destination IP (overrides config.json)")
    parser.add_argument("--port", type=int, help="OSC destination port (overrides config.json)")
    args = parser.parse_args()
    if args.ip:
        cfg["target_ip"] = args.ip
    if args.port:
        cfg["target_port"] = args.port

    # create the osc sender, or run without one if disabled or python-osc is missing.
    client = None
    if cfg["send_osc"]:
        try:
            from pythonosc import udp_client
            client = udp_client.SimpleUDPClient(cfg["target_ip"], int(cfg["target_port"]))
            print(f"Sending OSC to {cfg['target_ip']}:{cfg['target_port']}")
        except ImportError:
            print("python-osc isn't installed -- running detection only.")

    # open the camera, or quit with a hint if it can't be found.
    cap = open_camera(cfg)
    if not cap.isOpened():
        print(f"Couldn't open camera {cfg['camera_index']}. Try a different "
              f"camera_index in config.json (1, 2, ...).")
        sys.exit(1)
    actual_fps = cap.get(cv2.CAP_PROP_FPS)
    print(f"Camera: {cfg['frame_width']}x{cfg['frame_height']} at "
          f"{actual_fps:.1f} FPS (requested {cfg['camera_fps']})")

    # detector, frame reader, and state carried between frames.
    detect = make_detector(cfg)
    detection_scale = max(float(cfg["detection_scale"]), 0.1)
    preview_scale = min(max(float(cfg["preview_scale"]), 0.1), 1.0)
    reader = LatestFrameReader(cap)
    detect_ms, frames_done, run_start = 0.0, 0, time.time()
    trackers = {}  # marker id -> optical-flow tracking state
    frames_missing = {}  # marker id -> missed frames (tracking off only)
    previous_gray = None
    fps, last_t = 0.0, time.time()
    last_report_t = 0.0
    last_visible_ids = None
    report_interval = 0.25

    try:
        while True:
            # get the newest camera frame.
            ok, frame = reader.read()
            if not ok:
                print("Camera read failed -- stopping.")
                break
            h, w = frame.shape[:2]

            # detect markers on a downscaled grayscale copy, then scale corners back to full size.
            gray = cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY)
            t_detect = time.perf_counter()
            if detection_scale != 1.0:
                detection_gray = cv2.resize(
                    gray, None, fx=detection_scale, fy=detection_scale,
                    interpolation=cv2.INTER_AREA if detection_scale < 1.0 else cv2.INTER_CUBIC,
                )
                detected_corners, ids, _ = detect(detection_gray)
                corners = [corner / detection_scale for corner in detected_corners]
            else:
                corners, ids, _ = detect(gray)
            detect_ms = 0.9 * detect_ms + 0.1 * (time.perf_counter() - t_detect) * 1000.0
            frames_done += 1
            centers = marker_centers(corners, ids)
            detected_points = marker_points(corners, ids)

            # estimate positions of known markers that weren't decoded this frame.
            if cfg["tracking_enabled"]:
                tracked_centers = {}
                if previous_gray is not None:
                    tracked_centers = track_missing_markers(
                        trackers, gray, detected_points, gray.shape, cfg
                    )

                # reset each decoded marker's tracker to the real detection,
                # carrying over a smoothed velocity if we'd seen it before.
                for marker_id, points in detected_points.items():
                    center = centers[marker_id]
                    velocity = np.zeros(2, dtype="float32")
                    if marker_id in trackers:
                        current_center = np.array(center, dtype="float32")
                        displacement = current_center - trackers[marker_id]["center"]
                        trackers[marker_id]["velocity"] = (
                            0.7 * trackers[marker_id]["velocity"]
                            + 0.3 * displacement
                        )
                        velocity = trackers[marker_id]["velocity"]
                    trackers[marker_id] = {
                        "points": points,
                        "center": np.array(center, dtype="float32"),
                        "velocity": velocity,
                        "gray": gray,
                        "confidence": 1.0,
                        "missing": 0,
                    }

                # a marker that was neither decoded nor tracked (off-screen or timed out) expires.
                expired_ids = set()
                for marker_id in list(trackers):
                    if marker_id in centers:
                        continue
                    if marker_id not in tracked_centers:
                        expired_ids.add(marker_id)
                        del trackers[marker_id]

                # this frame becomes the reference image for next frame's optical flow.
                for tracker in trackers.values():
                    tracker["gray"] = gray
                output_centers = dict(centers)
                output_centers.update(tracked_centers)
            else:
                # no tracking: count missed frames per marker and send lost once it passes the limit.
                output_centers = centers
                for marker_id in centers:
                    frames_missing[marker_id] = 0
                for marker_id in list(frames_missing):
                    if marker_id not in centers:
                        frames_missing[marker_id] += 1
                        if frames_missing[marker_id] >= cfg["lost_after_frames"]:
                            del frames_missing[marker_id]
                            if client:
                                client.send_message(
                                    f"/marker/{marker_id}/lost", 1
                                )

            # report the current detection state without flooding the terminal.
            now = time.time()
            visible_ids = tuple(sorted(output_centers))
            should_report = (
                visible_ids != last_visible_ids
                or now - last_report_t >= report_interval
            )
            if should_report:
                if output_centers:
                    coordinates = ", ".join(
                        f"ID {marker_id}: ({cx:.0f}, {cy:.0f}) px"
                        f"{' [tracked]' if marker_id not in centers else ''} "
                        f"[{cx / w:.3f}, {cy / h:.3f}]"
                        for marker_id, (cx, cy) in sorted(output_centers.items())
                    )
                    print(f"ArUco markers visible: {coordinates}", flush=True)
                elif last_visible_ids != ():
                    print("No ArUco markers visible.", flush=True)
                last_report_t = now
                last_visible_ids = visible_ids

            # send positions for decoded and successfully tracked markers.
            for marker_id, (cx, cy) in output_centers.items():
                if client:
                    client.send_message(
                        f"/marker/{marker_id}",
                        [float(cx) / w, float(cy) / h],
                    )

            # a tracker is removed above after the configured number of failed frames. 
            # send lost once, at the point where tracking expires.
            if cfg["tracking_enabled"]:
                for marker_id in expired_ids:
                    if client:
                        client.send_message(f"/marker/{marker_id}/lost", 1)

            # draw outlines, center dots and labels (red = decoded, blue = tracked), plus fps.
            if cfg["show_preview"]:
                view = frame
                ps = preview_scale
                if ps < 1.0:
                    view = cv2.resize(frame, None, fx=ps, fy=ps, interpolation=cv2.INTER_AREA)
                if ids is not None:
                    cv2.aruco.drawDetectedMarkers(view, [c * ps for c in corners], ids)
                for marker_id, (cx, cy) in output_centers.items():
                    is_tracked = marker_id not in centers
                    color = (255, 165, 0) if is_tracked else (0, 0, 255)
                    cv2.circle(view, (int(cx * ps), int(cy * ps)), 6, color, -1)
                    cv2.putText(view, f"{marker_id}: {cx / w:.2f}, {cy / h:.2f}",
                                (int(cx * ps) + 10, int(cy * ps) - 10),
                                cv2.FONT_HERSHEY_SIMPLEX, 0.6, color, 2)
                if not output_centers:
                    cv2.putText(view, "No markers visible", (10, 55),
                                cv2.FONT_HERSHEY_SIMPLEX, 0.7, (0, 165, 255), 2)
                now = time.time()
                fps = 0.9 * fps + 0.1 / max(now - last_t, 1e-6)
                last_t = now
                cv2.putText(view, f"{fps:.0f} fps   detect {detect_ms:.0f} ms", (10, 25),
                            cv2.FONT_HERSHEY_SIMPLEX, 0.7, (0, 255, 0), 2)
                cv2.imshow("LITE marker detection (q to quit)", view)
                if cv2.waitKey(1) & 0xFF == ord("q"):
                    break
            previous_gray = gray
    except KeyboardInterrupt:
        pass
    finally:
        # always release the camera, close the window and print a summary.
        reader.stop()
        elapsed = max(time.time() - run_start, 1e-6)
        print(f"Processed {frames_done} frames in {elapsed:.1f} s "
              f"({frames_done / elapsed:.1f} fps), detection {detect_ms:.1f} ms/frame")
        cap.release()
        cv2.destroyAllWindows()
        print("Stopped.")


if __name__ == "__main__":
    main()
