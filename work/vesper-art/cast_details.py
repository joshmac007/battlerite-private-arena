"""Lay two pixel-for-pixel native screenshots side by side at their actual scale."""
from pathlib import Path
from sys import argv
from PIL import Image, ImageDraw, ImageFont

capture=Path(argv[1])
outputs=Path(__file__).resolve().parents[2]/"outputs"
page=Image.new("RGB",(1036,473),"#0E2027")
d=ImageDraw.Draw(page)
font=ImageFont.truetype("C:/Windows/Fonts/georgia.ttf",26)
sub=ImageFont.truetype("C:/Windows/Fonts/segoeui.ttf",16)
for i,(filename,title,detail) in enumerate((
    ("vesper-art-chime-front.png","Chime","Forked pulse leaving the bell"),
    ("vesper-art-knell.png","Death Knell","Third ring after consuming Resonance"))):
    with Image.open(capture/filename) as img:
        w,h=img.size
        crop=img.crop((w//2-250,h//2-240,w//2+250,h//2+130))
        x=12+i*512
        page.paste(crop,(x,12))
        d.text((x+5,394),title,fill="#F6EDD9",font=font)
        d.text((x+5,432),detail,fill="#AACDC5",font=sub)
page.save(outputs/"Vesper - Training cast details.png",optimize=True)
