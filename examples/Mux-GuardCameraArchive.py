import argparse
import csv
from fractions import Fraction
import json
from pathlib import Path
import subprocess
from uuid import uuid4


def run(*arguments):
    response = subprocess.run(arguments, text=True, capture_output=True, encoding="utf-8", errors="replace")
    if response.returncode or response.stderr:
        raise RuntimeError(response.stderr.strip() or f"{arguments[0]} exited with code {response.returncode}")
    return response.stdout


def read_clock(path):
    with path.open(newline="", encoding="utf-8") as file:
        stamps = [int(row["sdk_timestamp"]) for row in csv.DictReader(file)]
    offsets = [(after - before) % (1 << 32) for before, after in zip(stamps, stamps[1:])]
    frame_steps = [step for step in offsets if 0 < step <= 1000]
    if not frame_steps:
        raise ValueError("The SDK did not return usable frame timestamps.")
    mean_step = sum(frame_steps) / len(frame_steps)
    rates = [Fraction(rate) for rate in range(1, 61)] + [Fraction(24_000, 1001), Fraction(30_000, 1001)]
    rate = min(rates, key=lambda candidate: abs(1000 / candidate - mean_step))
    gaps = [index for index, step in enumerate(offsets) if step == 0 or step > max(100, 1800 / rate)]
    return rate, {
        "clock_file": path.name,
        "sdk_frame_count": len(stamps),
        "sdk_first_timestamp": stamps[0],
        "sdk_last_timestamp": stamps[-1],
        "sdk_timestamp_gap_after_frame": gaps,
    }


def mux(source, target):
    clock = Path(f"{source}.pts.csv")
    rate, clock_report = read_clock(clock)
    video, = json.loads(run("ffprobe", "-v", "error", "-select_streams", "v:0",
                           "-show_entries", "stream=codec_name,has_b_frames",
                           "-of", "json", str(source)))["streams"]
    codec = video["codec_name"]
    if codec not in ("h264", "hevc") or video["has_b_frames"]:
        raise ValueError("This elementary stream cannot be timed safely from the SDK display clock.")
    if target.exists():
        raise FileExistsError(target)
    temporary = target.parent / f".{uuid4().hex}.mkv"
    try:
        # The elementary stream has no container timestamps. Use the measured cadence
        # for playback and keep the unmodified SDK clock alongside the source separately.
        tick = Fraction(1_200_000, 1) / rate
        timing = f"setts=pts=N*({tick}):dts=N*({tick}):duration={tick}:time_base=1/1200000"
        run("ffmpeg", "-nostdin", "-v", "error", "-xerror", "-n", "-r", str(rate),
            "-f", codec, "-i", str(source), "-map", "0:v:0", "-c:v", "copy", "-bsf:v", timing, str(temporary))
        run("ffmpeg", "-nostdin", "-v", "error", "-xerror", "-err_detect", "explode",
            "-i", str(temporary), "-map", "0:v:0", "-f", "null", "-")
        report = json.loads(run("ffprobe", "-v", "error", "-count_frames", "-select_streams", "v:0",
                                "-show_entries", "stream=codec_name,width,height,avg_frame_rate,nb_read_frames:format=duration",
                                "-of", "json", str(temporary)))
        stream, = report["streams"]
        if int(stream["nb_read_frames"]) < 1:
            raise ValueError("No decodable frames in archive.")
        temporary.rename(target)
        report["decoded_all"] = True
        report["sdk_clock"] = clock_report
        target.with_suffix(".verify.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    finally:
        temporary.unlink(missing_ok=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Mux the GuardCamera SDK video into MKV and verify decoding.")
    parser.add_argument("source", type=Path)
    parser.add_argument("target", type=Path)
    options = parser.parse_args()
    mux(options.source.resolve(strict=True), options.target.resolve())
