from pathlib import Path
import io
import json
import subprocess
from PIL import Image, ImageChops, ImageStat

root=Path(__file__).resolve().parent
film=root.parents[1]/"outputs/Vesper - In-game ability highlights.mp4"
probe=subprocess.check_output(["ffprobe","-v","error","-show_format","-show_chapters","-show_streams","-of","json",str(film)])
meta=json.loads(probe)
video=next(s for s in meta["streams"] if s["codec_type"]=="video")
assert (video["codec_name"],video["width"],video["height"],video["avg_frame_rate"])==("h264",1600,900,"30/1")
assert len(meta["chapters"])==6 and float(meta["format"]["duration"])>30
subprocess.run(["ffmpeg","-v","error","-xerror","-i",str(film),"-map","0:v:0","-f","null","-"],check=True)
def frame(seconds):
    data=subprocess.check_output(["ffmpeg","-v","error","-ss",str(seconds),"-i",str(film),"-frames:v","1","-vf","scale=520:-2","-f","image2pipe","-c:v","png","-"])
    return Image.open(io.BytesIO(data)).convert("RGB")
sheet=Image.new("RGB",(1040,876))
for i,chapter in enumerate(meta["chapters"]):
    start,end=map(float,[chapter["start_time"],chapter["end_time"]])
    a=frame(start+(end-start)*.25)
    b=frame(start+(end-start)*.63)
    region=(90,30,430,235)
    movement=ImageStat.Stat(ImageChops.difference(a.crop(region),b.crop(region))).mean
    assert max(movement)>1,(i,movement)
    sheet.paste(b,((i%2)*520,(i//2)*292))
    print(round(start,2),chapter["tags"]["title"],"motion",round(max(movement),1))
sheet.save(root/"film-final-qa.jpg")
print("Decoded all frames",video["nb_frames"],"duration",meta["format"]["duration"])
