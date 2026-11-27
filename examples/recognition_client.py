"""Read Vision Desk MJPEG without a growing inference backlog.

pip install opencv-python
python recognition_client.py --url "COPIED_LOCAL_URL"
python recognition_client.py --url "COPIED_LOCAL_URL" --plugin my_model.py

The optional Python module defines process_frame(frame), receiving a full-size
OpenCV BGR ndarray. It may return a JSON-compatible result or None.
"""
import argparse
import importlib.util
import json
import threading
from pathlib import Path
from urllib.parse import urlsplit

import cv2


def load_model(path):
    spec = importlib.util.spec_from_file_location("vision_desk_model", Path(path).resolve())
    if spec is None or spec.loader is None:
        raise ValueError("Could not open model plugin")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    process = getattr(module, "process_frame", None)
    if not callable(process):
        raise ValueError("Model plugin must define process_frame(frame)")
    return process


def run(url, process, display=True, limit=0):
    address = urlsplit(url)
    if address.scheme != "http" or address.hostname != "127.0.0.1" or address.username:
        raise ValueError("Use the local HTTP link copied from Vision Desk")
    capture = cv2.VideoCapture(url, cv2.CAP_FFMPEG, [cv2.CAP_PROP_OPEN_TIMEOUT_MSEC, 5000, cv2.CAP_PROP_READ_TIMEOUT_MSEC, 3000])
    if not capture.isOpened():
        raise RuntimeError("Stream is unavailable; start the camera and enable AI stream in Vision Desk")
    condition = threading.Condition()
    stopped = threading.Event()
    state = {"frame": None, "sequence": 0, "ended": False}

    def read_latest():
        try:
            while not stopped.is_set():
                ok, frame = capture.read()
                if not ok:
                    break
                with condition:
                    state.update(frame=frame, sequence=state["sequence"] + 1)
                    condition.notify_all()
        finally:
            capture.release()
            with condition:
                state["ended"] = True
                condition.notify_all()

    reader = threading.Thread(target=read_latest, daemon=True)
    reader.start()
    seen = processed = 0
    try:
        while not stopped.is_set():
            with condition:
                condition.wait_for(lambda: state["sequence"] != seen or state["ended"])
                if state["sequence"] == seen:
                    break
                frame, seen = state["frame"], state["sequence"]
            result = process(frame)
            processed += 1
            if result is not None:
                print(json.dumps({"frame": seen, "result": result}, ensure_ascii=False), flush=True)
            if display:
                cv2.imshow("Vision Desk - model input (Esc to exit)", frame)
                if cv2.waitKey(1) & 0xFF == 27:
                    break
            if limit and processed >= limit:
                break
    finally:
        stopped.set()
        reader.join(timeout=2)
        if display:
            cv2.destroyAllWindows()
    return processed


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--url", required=True)
    parser.add_argument("--plugin", help="Python module containing process_frame(frame)")
    parser.add_argument("--no-display", action="store_true")
    parser.add_argument("--frames", type=int, default=0, help="Stop after this many processed frames; 0 means continuously")
    args = parser.parse_args()
    process = load_model(args.plugin) if args.plugin else lambda frame: {"width": frame.shape[1], "height": frame.shape[0]}
    try:
        run(args.url, process, not args.no_display, args.frames)
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
