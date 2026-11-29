"""Cut three real-time excerpts from verified private match recordings."""
import bisect
import csv
import json
import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont
from full_kit_film import ff


def excerpt(folder, marks, title, note):
    sync = json.loads((folder/"sync.json").read_text())
    client = Path(sync["client"])
    assert (client.parent/"independent-players.txt").is_file()
    start = int((client.parent/"walk-start.txt").read_text())
    with (client/"illaoi-events.csv").open() as stream:
        events = list(csv.DictReader(stream))
    samples = sync["samples"]
    ticks = [t for t, _ in samples]
    def stamp(action, offset):
        tick = start if action is None else next(int(e["tick"]) for e in events if e["actor"]=="200" and e["action"]==action)
        tick += offset
        i = bisect.bisect_left(ticks, tick)
        assert 0 < i < len(ticks), tick
        a, b = samples[i-1:i+1]
        return a[1] + (tick-a[0])*(b[1]-a[1])/(b[0]-a[0])
    begin, end = [stamp(*m) for m in marks]
    panel = Image.new("RGB",(1440,100),"#102329")
    draw = ImageDraw.Draw(panel)
    draw.line((0,1,1440,1),fill="#c5aa76",width=3)
    draw.text((28,28),title,font=ImageFont.truetype("C:/Windows/Fonts/georgia.ttf",34),fill="#fff2d6")
    draw.text((525,36),note,font=ImageFont.truetype("C:/Windows/Fonts/segoeui.ttf",23),fill="#deece7")
    card, result = folder/"playtest-panel.png", folder/"playtest-cut.mp4"
    panel.save(card)
    filters=("[0:v]crop=iw*.49:ih*.65:(iw-ow)*.55:(ih-oh)*.46,setpts=PTS-STARTPTS,fps=30,"
             "scale=1440:710:force_original_aspect_ratio=decrease:flags=lanczos,"
             "pad=1440:710:(ow-iw)/2:(oh-ih)/2,setsar=1[g];[g][1:v]vstack,format=yuv420p[v]")
    ff("-ss",begin,"-t",end-begin,"-i",folder/"native.mp4","-loop",1,"-i",card,
       "-ss",begin,"-t",end-begin,"-i",folder/"kit-sounds.wav","-filter_complex_threads",4,
       "-filter_complex",filters,"-map","[v]","-map","2:a","-t",end-begin,"-c:v","libx264",
       "-threads",4,"-preset","veryfast","-crf",16,"-c:a","aac","-b:a","128k",result)
    return result


if __name__=="__main__":
    movement, flow, spirit, output = map(Path, sys.argv[1:])
    clips = [
        excerpt(movement,((None,38),(None,161)),"Turn and plant","Watch the supporting foot as Illaoi reverses direction."),
        excerpt(flow,(("IdolStrike",-8),("TentacleSlam",23)),"Idol swing into Breaker Step","The idol strikes first. The wall lane stays visible through the dash."),
        excerpt(spirit,(("SpiritLine",-12),("SpiritSpent",23)),"Strike the exposed spirit","Vesper leaves the anchor. Illaoi sidesteps and hits the spirit for 8."),
    ]
    manifest=spirit/"playtest-cuts.txt"
    manifest.write_text("".join("file '"+p.resolve().as_posix()+"'\n" for p in clips))
    ff("-f","concat","-safe",0,"-i",manifest,"-map","0:v","-map","0:a","-c","copy","-movflags","+faststart",output)
    ff("-xerror","-i",output,"-f","null","-")
