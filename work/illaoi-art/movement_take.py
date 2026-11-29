"""Pair a real-time turning drill with the verified combo take."""
import bisect
import json
import subprocess
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


folder, combo, output = map(Path, sys.argv[1:])
sync = json.loads((folder / "sync.json").read_text())
run = Path(sync["client"]).parent
assert (run / "independent-players.txt").is_file()
start = int((run / "walk-start.txt").read_text())
samples = sync["samples"]
ticks = [tick for tick, _ in samples]


def timestamp(tick):
    i = bisect.bisect_left(ticks, tick)
    assert 0 < i < len(ticks)
    a, b = samples[i-1:i+1]
    return a[1] + (tick - a[0]) * (b[1] - a[1]) / (b[0] - a[0])


def ff(*args):
    subprocess.run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-nostdin", "-y", *map(str, args)], check=True)


panel = Image.new("RGB", (1440, 112), "#102329")
draw = ImageDraw.Draw(panel)
draw.line((0, 1, 1440, 1), fill="#c5aa76", width=3)
for xy, label, font, size, color in [
    ((28, 13), "PRIVATE BATTLERITE   /   REAL TIME", "segoeuib.ttf", 18, "#83dcca"),
    ((28, 43), "Turn, stop, Breaker Step", "georgia.ttf", 34, "#fff2d6"),
    ((615, 49), "Watch her feet as she stops, reverses and dashes left.", "segoeui.ttf", 21, "#e0ece7"),
]:
    draw.text(xy, label, font=ImageFont.truetype("C:/Windows/Fonts/" + font, size), fill=color)
card = folder / "movement-panel.png"
panel.save(card)
begin, end = timestamp(start + 2), timestamp(start + 174)
take = folder / "movement-cut.mp4"
filters = ("[0:v]crop=iw*.49:ih*.64:(iw-ow)*.54:(ih-oh)*.46,setpts=PTS-STARTPTS,fps=30,"
           "scale=1440:698:force_original_aspect_ratio=decrease:flags=lanczos,"
           "pad=1440:698:(ow-iw)/2:(oh-ih)/2,setsar=1[g];[g][1:v]vstack,format=yuv420p[v]")
ff("-ss", begin, "-t", end-begin, "-i", folder/"native.mp4", "-loop", 1, "-i", card,
   "-ss", begin, "-t", end-begin, "-i", folder/"kit-sounds.wav", "-filter_complex_threads", 4,
   "-filter_complex", filters, "-map", "[v]", "-map", "2:a", "-t", end-begin, "-c:v", "libx264",
   "-threads", 4, "-preset", "veryfast", "-crf", 16, "-c:a", "aac", "-b:a", "128k", take)
manifest = folder / "movement-edits.txt"
manifest.write_text("".join("file '" + p.resolve().as_posix() + "'\n" for p in (take, combo)))
ff("-f", "concat", "-safe", 0, "-i", manifest, "-map", "0:v", "-map", "0:a",
   "-c", "copy", "-movflags", "+faststart", output)
ff("-xerror", "-i", output, "-f", "null", "-")
