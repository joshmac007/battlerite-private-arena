from pathlib import Path
from PIL import Image,ImageFont,ImageDraw,ImageFilter
import numpy as np
root=Path('work/illaoi-art/fidelity'); target=Path('outputs/Illaoi - Model study.png')
W,H=1800,1090
x,y=np.meshgrid(np.arange(W)/W,np.arange(H)/H)
light=np.exp(-((x-.29)/.37)**2-((y-.43)/.57)**2)
light+=.40*np.exp(-((x-.82)/.28)**2-((y-.47)/.42)**2)
rgb=np.stack([13+24*light,29+32*light,29+27*light],axis=2)
img=Image.fromarray(rgb.clip(0,255).astype('uint8')).convert('RGBA')
def font(name,size):return ImageFont.truetype(str(Path('C:/Windows/Fonts')/name),size)
def asset(name,center_x,bottom,maxw,maxh):
    layer=Image.open(root/(name+'.png')).convert('RGBA')
    box=layer.getchannel('A').point(lambda v:255 if v>18 else 0).getbbox()
    layer=layer.crop((max(0,box[0]-3),max(0,box[1]-3),min(layer.width,box[2]+3),min(layer.height,box[3]+3)))
    scale=min(maxw/layer.width,maxh/layer.height)
    layer=layer.resize((round(layer.width*scale),round(layer.height*scale)),Image.Resampling.LANCZOS)
    px=round(center_x-layer.width*.5);py=bottom-layer.height
    shadow=Image.new('RGBA',img.size);sd=ImageDraw.Draw(shadow)
    width=layer.width*(.28 if name!='relic' else .36)
    sd.ellipse((center_x-width,bottom-17,center_x+width,bottom+5),fill=(0,6,5,127 if name!='relic' else 90))
    img.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(12)))
    img.alpha_composite(layer,(px,py))
asset('three-quarter',483,963,725,798)
asset('rear',1139,948,445,621)
asset('relic',1526,744,380,350)
d=ImageDraw.Draw(img)
cream=(236,225,199);gold=(203,165,98);muted=(166,184,167)
d.text((77,42),'Illaoi',font=font('georgia.ttf',81),fill=cream,stroke_width=0)
d.text((82,137),'The Kraken Priestess',font=font('calibril.ttf',30),fill=muted)
d.line((86,1001,1714,1001),fill=(82,105,89),width=1)
for label,center in [('Three-quarter',483),('Rear',1139),('Golden idol',1526)]:
 d.text((center,1034),label,anchor='mm',font=font('calibri.ttf',26),fill=cream)
img.convert('RGB').save(target,optimize=True)
img.thumbnail((1000,620));img.convert('RGB').save(root/'study-check.jpg')
