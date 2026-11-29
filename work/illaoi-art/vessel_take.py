"""Trim one continuous in-game take and caption the authoritative cast events."""
import argparse
import bisect
import csv
import json
from pathlib import Path

from full_kit_film import ff
from mix_kit_sounds import render
from PIL import Image, ImageDraw, ImageFont


def cut(folder, output):
    capture = json.loads((folder / "sync.json").read_text())
    client = Path(capture["client"])
    if not (client.parent / "independent-players.txt").is_file():
        raise ValueError("The two-client gameplay verification must pass before editing")
    with (client / "illaoi-events.csv").open() as stream:
        events = list(csv.DictReader(stream))
    ticks, times = zip(*capture["samples"])

    def stamp(name, marks=None, index=0):
        matches = [row for row in events if row["action"] == name and
                   (marks is None or int(row["marks"]) == marks)]
        tick = int(matches[index]["tick"])
        i = bisect.bisect_left(ticks, tick)
        if not 0 < i < len(ticks):
            raise ValueError(f"{name} falls outside the recorded video")
        return times[i-1] + (tick-ticks[i-1]) * (times[i]-times[i-1]) / (ticks[i]-ticks[i-1])

    start = max(0, stamp("SpiritLine") - .75)
    end = min(times[-1], max(stamp("LessonSlam", 2, -1),stamp("BreakerStep", index=1)) + 1.30)
    captions = [
        (start, "Spirit Line", "Vesper retreats. The spirit stays within reach of Illaoi’s idol."),
        (stamp("IdolsWake"), "Idol’s Wake", "Shattering the spirit marks Vesper as a Vessel and empowers the wall tentacle."),
        (stamp("BreakerStep"), "Breaker Step", "Two lunges. Each hit calls a separate tentacle slam."),
    ]
    def font(name, size):
        return ImageFont.truetype("C:/Windows/Fonts/" + name, size)
    label = font("georgia.ttf", 36)
    detail = font("segoeui.ttf", 23)
    caption_inputs = []
    filters = ["[0:v]crop=iw*.48:ih*.55:(iw-ow)*.55:(ih-oh)*.46,scale=1280:610:flags=lanczos,pad=1280:720:0:0,setsar=1[base]"]
    for i, (when, name, description) in enumerate(captions):
        panel = Image.new("RGB", (1280, 110), "#122829")
        draw = ImageDraw.Draw(panel)
        draw.line((0, 1, 1280, 1), fill="#c7a56d", width=3)
        draw.text((32, 10), name, font=label, fill="#ffefcf")
        draw.text((32, 66), description, font=detail, fill="#d7e8e3")
        file = folder / f"vessel-caption-{i}.png"
        panel.save(file)
        caption_inputs.extend(["-i", file])
        source = "base" if i == 0 else f"cap{i-1}"
        filters.append(f"[{source}][{i+1}:v]overlay=0:610:enable='gte(t,{when-start:.4f})'[cap{i}]")
    audio = folder / "kit-sounds.wav"
    render(folder, audio)
    ff("-ss", start, "-i", folder/"native.mp4", *caption_inputs, "-ss", start, "-i", audio,
       "-filter_complex_threads", 3, "-filter_complex", ";".join(filters),
       "-map", f"[cap{len(captions)-1}]", "-map", f"{len(captions)+1}:a",
       "-t", end-start, "-c:v", "libx264", "-crf", 16, "-pix_fmt", "yuv420p",
       "-c:a", "aac", "-movflags", "+faststart", output)
    ff("-xerror", "-i", output, "-f", "null", "-")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("folder", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    cut(args.folder, args.output)
