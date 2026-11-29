"""Measure the orange fighter and native red bar in the 30fps blind drill exports."""
import math
from pathlib import Path
from statistics import median
import subprocess
import sys

from PIL import Image


def cluster(points, width, height):
    if len(points) < 10:
        raise ValueError("Too few trackable pixels in the capture")
    best = max(([(x, y) for x, y in points if abs(x-cx) < width and abs(y-cy) < height]
                for cx, cy in points), key=len)
    return median(x for x, y in best), median(y for x, y in best)


def projected(track):
    start, end = track[0], track[-1]
    dx, dy = end[0]-start[0], end[1]-start[1]
    assert math.hypot(dx, dy) > 55, "Insufficient net travel for this capture framing"
    return [((x-start[0])*dx+(y-start[1])*dy)/(dx*dx+dy*dy) for x, y in track]


def measure(path):
    w, h = 480, 286
    rate = subprocess.check_output(["ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries",
                                    "stream=r_frame_rate", "-of", "default=nw=1:nk=1", str(path)], text=True)
    assert rate.strip()=="30/1", rate
    raw = subprocess.check_output(["ffmpeg", "-v", "error", "-i", str(path), "-vf", f"scale={w}:{h}",
                                   "-f", "rawvideo", "-pix_fmt", "rgb24", "-"])
    size = 3*w*h
    frames = [Image.frombytes("RGB", (w,h), raw[i:i+size]) for i in range(0,len(raw),size)]
    first, last = frames[0].load(), frames[-1].load()
    body, bar = [], []
    for frame in frames:
        pixels = frame.load()
        skin, red = [], []
        for y in range(72, 228):
            for x in range(106, 355):
                rgb = pixels[x,y]
                r,g,b = rgb
                if 130<=x<335 and 78<=y<200 and r>157 and g<67 and b<62 and r-g>109:
                    red.append((x,y))
                # Require temporal change to exclude the map's static gold trim.
                if r>233 and 98<g<187 and b<133 and r-b>111:
                    if any(sum(abs(c-d) for c,d in zip(rgb,bg[x,y]))>99 for bg in (first,last)):
                        skin.append((x,y))
        body.append(cluster(skin,14,15))
        bar.append(cluster(red,16,3))
    p, h = projected(body), projected(bar)
    pair = next(((a,b) for a,pa in enumerate(p) for b,pb in enumerate(p)
                 if b>a and .12<=pa<=.52 and .48<=pb<=.88 and pb-pa>=.22), None)
    moving = range(next(i for i,v in enumerate(p) if v>.07),next(i for i,v in enumerate(p) if v>.92)+1)
    # Skin-pixel centroids move a few pixels as the animated upper body rotates.
    rewind = max([0]+[p[i-1]-p[i] for i in moving])
    hud_gap = max(abs(a-b) for a,b in zip(p,h))
    print(f"{path.name}: two travel frames {pair}; worst reverse {rewind:.0%}; maximum bar lead/lag {hud_gap:.0%}.")
    print("Body progress:", " ".join(f"{i}={p[i]:.0%}" for i in moving))
    return pair is not None and rewind<.1 and hud_gap<.22


if __name__=="__main__":
    if len(sys.argv)<2:
        raise SystemExit("Usage: verify_dash_video.py dash-hit.mp4 dash-miss.mp4")
    results = [measure(Path(p)) for p in sys.argv[1:]]
    raise SystemExit(0 if all(results) else 1)
