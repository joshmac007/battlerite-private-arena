"""Track the defender-camera enemy HP strip on the actual encoded 30-fps frames."""
from PIL import Image, ImageChops
from pathlib import Path
import itertools
import math
import re
import statistics
import subprocess
import sys

width,height=600,344
def centers(path):
    raw=subprocess.check_output(["ffmpeg","-v","error","-i",str(path),"-frames:v","36",
        "-vf",f"fps=30,crop={width}:{height}:(iw-ow)/2:(ih-oh)/2","-pix_fmt","rgb24","-f","rawvideo","-"])
    result=[]
    for i in range(0,len(raw),width*height*3):
        img=Image.frombytes("RGB",(width,height),raw[i:i+width*height*3])
        r,g,b=img.split()
        red=ImageChops.darker(r.point(lambda x:255 if x>=150 else 0),
                              g.point(lambda x:255 if x<=60 else 0))
        red=ImageChops.darker(red,b.point(lambda x:255 if x<=60 else 0)).tobytes()
        runs=[]
        for y in range(20,height-8):
            line=red[y*width:(y+1)*width]
            for m in re.finditer(b"\xff{18,}",line):
                if m.start()>12 and m.end()<width-12:
                    runs.append((m.end()-m.start(),(m.end()+m.start())/2,y))
        if not runs:
            result.append(None)
            continue
        length=max(row[0] for row in runs)
        found=[row for row in runs if row[0]>=length-4]
        result.append(tuple(statistics.median(row[i] for row in found) for i in (1,2)))
    return result


def report(file):
    points=centers(file)
    start,end=points[3],points[-4]
    if start is None or end is None or math.dist(start,end)<70:
        raise ValueError((file,start,end))
    dx,dy=end[0]-start[0],end[1]-start[1]
    f=[None if p is None else round(((p[0]-start[0])*dx+(p[1]-start[1])*dy)/(dx*dx+dy*dy),2) for p in points]
    sequence=[k for k,_ in itertools.groupby(f) if k is not None]
    print(file.name,"distance",round(math.dist(start,end)), "px; projected screen progress",sequence)
    return sequence


if __name__=="__main__":
    for arg in sys.argv[1:]:
        report(Path(arg))
