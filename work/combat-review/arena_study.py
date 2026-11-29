from pathlib import Path
import subprocess

from PIL import Image, ImageDraw, ImageFont


work = Path(__file__).resolve().parent
out = work.parents[1] / 'outputs' / 'Battlerite - Bakko and Thorn arena study.mp4'
raw = Path('D:/Vesper Private Training/verification/illaoi-bakko-thorn/stock-replay')
title = ImageFont.truetype('C:/Windows/Fonts/georgia.ttf', 36)
body = ImageFont.truetype('C:/Windows/Fonts/segoeui.ttf', 26)
clips = [
    ('Bakko', 'Bulwark', 'The gold arc stays in front of his shield as he turns.', (228, 181, 100), 47.75, 4.1, 475, 65),
    ('Thorn', 'Branch trail', 'Green tips draw the eye outward. The dark branches linger on the sand.', (163, 211, 115), 7.65, 4.6, 360, 85),
]
def ffmpeg(*args):
    subprocess.run(['ffmpeg', '-hide_banner', '-loglevel', 'error', '-y', *map(str, args)], check=True)


for name, move, line, color, start, seconds, x, y in clips:
    footer = Image.new('RGB', (1280, 112), (24, 29, 32))
    pen = ImageDraw.Draw(footer)
    pen.rectangle((0, 0, 1279, 2), fill=color)
    pen.text((36, 14), name, font=title, fill=(249, 245, 232))
    name_length = pen.textlength(name, font=title)
    pen.text((52 + name_length, 22), move, font=body, fill=color)
    pen.text((36, 63), line, font=body, fill=(221, 225, 221))
    footer.save(work / f'{name}-caption.png')
    ffmpeg('-ss', start, '-i', raw / f'{name.lower()}-view/stock-combat.mp4',
           '-i', work / f'{name}-caption.png', '-t', seconds,
           '-filter_complex', f'[0:v]crop=990:470:{x}:{y},scale=1280:608:flags=lanczos,setsar=1[v];[v][1:v]vstack,fps=30[out]',
           '-map', '[out]', '-an', '-c:v', 'libx264', '-crf', 16, '-preset', 'fast',
           '-pix_fmt', 'yuv420p', work / f'{name}-stock-excerpt.mp4')

playlist = work / 'stock-clips.txt'
playlist.write_text("file 'Bakko-stock-excerpt.mp4'\nfile 'Thorn-stock-excerpt.mp4'\n", encoding='ascii')
ffmpeg('-f', 'concat', '-safe', '0', '-i', playlist, '-c', 'copy', '-movflags', '+faststart', out)
