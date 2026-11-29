from pathlib import Path
import math
import sys

from PIL import Image, ImageDraw, ImageFilter, ImageFont


old,new,out=map(Path,sys.argv[1:])
width,height=1920,1180
small=Image.new("RGB",(480,260));pixels=small.load()
for y in range(small.height):
    for x in range(small.width):
        light=max(math.exp(-((x-cx)/100)**2-((y-150)/135)**2) for cx in (112,355))
        pixels[x,y]=tuple(int(base+span*light) for base,span in ((17,24),(32,30),(32,24)))
canvas=small.resize((width,height),Image.Resampling.BICUBIC).convert("RGBA")
draw=ImageDraw.Draw(canvas)
def font(face,point):
    return ImageFont.truetype(str(Path("C:/Windows/Fonts")/face),point)
cream=(244,233,206);mist=(192,202,183);gold=(203,169,109)
draw.text((64,25),"Illaoi",font=font("georgia.ttf",80),fill=cream)
draw.text((1850,79),"Character and idol study",font=font("calibri.ttf",31),fill=mist,anchor="rm")
draw.line((68,142,1852,142),fill=(76,101,91),width=2)
draw.line((960,174,960,1079),fill=(64,88,80),width=1)
def add(source,left,top,w,h,shadow=False):
    pic=Image.open(source).convert("RGBA").resize((w,h),Image.Resampling.LANCZOS)
    if shadow:
        bbox=pic.getchannel("A").point(lambda v:255 if v>40 else 0).getbbox()
        assert bbox is not None
        mid=left+(bbox[0]+bbox[2])*.5
        foot=top+bbox[3]-2
        layer=Image.new("RGBA",canvas.size)
        ImageDraw.Draw(layer).ellipse((mid-w*.20,foot-8,mid+w*.20,foot+9),fill=(0,6,4,100))
        canvas.alpha_composite(layer.filter(ImageFilter.GaussianBlur(10)))
    canvas.alpha_composite(pic,(left,top))
for base,directory,label in [(0,old,"Previous model"),(936,new,"Revised model")]:
    draw.text((base+69,173),label,font=font("calibri.ttf",41),fill=cream)
    add(directory/"front.png",base+5,285,629,764,True)
    detail_x=base+642
    for view,title,y,w,h in [
            ("face","Face",226,269,178),
            ("back","Rear silhouette",466,260,281),
            ("idol","Idol",807,287,190)]:
        draw.text((detail_x,y),title,font=font("calibri.ttf",25),fill=gold)
        add(directory/(view+".png"),detail_x+(285-w)//2,y+38,w,h,view=="back")
draw.line((68,1099,1852,1099),fill=(76,101,91),width=1)
draw.text((68,1120),"Exported idle models under matched cameras and studio lighting.",font=font("calibri.ttf",26),fill=mist)
canvas.convert("RGB").save(out,optimize=True)
