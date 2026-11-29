"""Decode the finished cut and compare the final AAC with the edit master."""
from array import array
import io
import json
from pathlib import Path
import subprocess
import sys
import wave
from PIL import Image, ImageDraw

folder, movie = map(Path, sys.argv[1:])
info = json.loads(subprocess.check_output(["ffprobe","-v","error","-show_chapters","-show_streams","-of","json",movie]))
chapters = info["chapters"]
assert len(chapters)==11
track = array("h",subprocess.check_output(["ffmpeg","-v","error","-i",movie,"-map","0:a:0","-f","s16le","-"]))
with wave.open(str(folder/"kit-film-track.wav")) as wav:
    assert wav.getframerate()==22050 and wav.getnchannels()==1
    master=array("h",wav.readframes(wav.getnframes()))
assert len(track)>=len(master)-735
for ch in chapters[-2:]:
    lo=int(float(ch["start_time"])*22050)+50
    hi=int(float(ch["end_time"])*22050)-50
    original=next(i for i in range(lo,hi) if abs(master[i])>80)
    decoded=next(i for i in range(lo,hi) if abs(track[i])>80)
    # The AAC encoder can alter the exact first nonzero sample slightly.
    assert abs(original-decoded)<int(.025*22050),(original,decoded)
    print(ch["tags"]["title"],"AAC relative PCM onset ms",round(1000*(decoded-original)/22050,1))
contact=Image.new("RGB",(4*340,3*205),"#10252a")
for i,ch in enumerate(chapters):
    sec=float(ch["start_time"])+(1.22 if i==3 else .85)
    buffer=subprocess.check_output(["ffmpeg","-v","error","-threads","2","-ss",str(sec),"-i",movie,"-frames:v","1","-vf","scale=340:192","-c:v","png","-f","image2pipe","-"])
    tile=Image.open(io.BytesIO(buffer))
    contact.paste(tile,((i%4)*340,(i//4)*205))
contact.save(folder/"chapter-review.jpg",quality=95)
for stream in info["streams"]:
    print({key:stream.get(key) for key in ("codec_name","width","height","sample_rate","nb_frames","duration")})
