from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

project = Path(__file__).resolve().parents[2]
art = project / 'work/native-retail/qa-client/VesperArt/illaoi'
canvas = Image.new('RGB', (1280, 804), '#0c1c21')
draw = ImageDraw.Draw(canvas)

def font(name, size):
    return ImageFont.truetype('C:/Windows/Fonts/' + name, size)

def text(x, y, value, size, color, fontfile='segoeui.ttf'):
    draw.text((x, y), value, font=font(fontfile, size), fill=color)

portrait = Image.open(art / 'portrait.png').convert('RGB').resize((128,128),Image.Resampling.LANCZOS)
canvas.paste(portrait, (38, 26))
text(195, 25, 'BATTLERITE   /   PRIVATE ARENA', 18, '#7bdac6', 'segoeuib.ttf')
text(192, 47, 'Illaoi', 63, '#fff1d2', 'georgia.ttf')
text(197, 125, 'The Kraken Priestess', 21, '#d4c9a5')
draw.line((38, 179, 1242, 179), fill='#846f50', width=2)

moves = [
    ('M1','Idol Strike','idol-strike','Swing at body or spirit.'),
    ('M2','Spirit Line','spirit-line','Break the spirit to mark its owner.'),
    ('SPACE','Breaker Step','breaker-step','Lunge and command a wall slam.'),
    ('Q','Call and Response','call-and-response','Two crossing lanes, two beats.'),
    ('E','Stone Brace','stone-brace','Face a hit to arm the counter.'),
    ('R   /   25 ENERGY','Undertow','undertow','Pull enemies toward the pool.'),
    ('SHIFT + M2   /   25 ENERGY','Soul Claim','soul-claim','Strengthen the bolt and its echo.'),
    ('SHIFT + E   /   25 ENERGY','Deep Brace','deep-brace','Catch one hit from any side.'),
    ('F   /   100 ENERGY', "Idol’s Wake",'idols-wake','Land a wave to empower the root.'),
]
for i,(key,name,slug,tip) in enumerate(moves):
    x = 38 + (i % 3)*407
    y = 219 + (i // 3)*185
    icon = Image.open(art/(slug+'.png')).convert('RGB').resize((110,110),Image.Resampling.LANCZOS)
    canvas.paste(icon,(x,y))
    draw.rectangle((x-1,y-1,x+110,y+110), outline='#927d59')
    text(x+124,y+8,key,13,'#77d9c0','segoeuib.ttf')
    text(x+123,y+35,name,25,'#f8e8ca','georgia.ttf')
    text(x+124,y+79,tip,15,'#c5d5d6')
    draw.line((x,y+141,x+376,y+141),fill='#2d4245')
text(38,752,'WASD to move     ·     Mouse to aim',17,'#b0c4c2')
canvas.save(project/'outputs/Illaoi - Ability reference.png')
