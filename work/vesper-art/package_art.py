from pathlib import Path
import json
from zipfile import ZipFile, ZIP_DEFLATED
from PIL import Image, ImageDraw, ImageFont

base = Path(__file__).resolve().parent
assets = base / "deliver"
outputs = base.parent.parent / "outputs"
kit = json.loads((outputs / "Vesper - Private ability design.json").read_text(encoding="utf-8-sig"))
entries = [(a["name"], a["binding"]) for a in kit["abilities"]] + [("Resonance", "Status")]
bind = {"M1 aimed at own echo":"M1  /  AIM AT ECHO","Space recast with Aftertone":"SPACE  /  AFTERTONE"}
page = Image.new("RGB",(1232,1100),"#0E2027")
d = ImageDraw.Draw(page)
fonts = Path("C:/Windows/Fonts")
def font(f,s):
    return ImageFont.truetype(str(fonts / f),s)
large = font("georgia.ttf",49)
title = font("georgia.ttf",25)
tag = font("segoeuib.ttf",14)
d.text((56,33),"Vesper, the Bellkeeper",font=large,fill="#F7EFDF")
d.text((1176,60),"SPELLS  /  RESONANCE",font=tag,anchor="rm",fill="#A8DACA")
d.line((56,105,1176,105),fill="#5B7269",width=1)
for i,(name,key) in enumerate(entries):
    x = 56 + (i%4)*285
    y = 128 + (i//4)*321
    slug = name.lower().replace(" ","-")
    with Image.open(assets / "icons" / (slug+".png")) as icon:
        tile = icon.resize((235,235),Image.Resampling.LANCZOS)
        page.paste(tile,(x,y))
    d.rectangle((x-1,y-1,x+235,y+235),outline="#917953")
    d.text((x,y+245),name,font=title,fill="#F7EFDF")
    d.text((x,y+281),bind.get(key,key.upper()),font=tag,fill="#A8DACA")
sheet = outputs / "Vesper - Spellbook.png"
page.save(sheet,optimize=True)

readme = """Vesper, the Bellkeeper

Open Vesper.blend in Blender 4.2 or import Vesper.glb in a glTF 2.0 editor.
The GLB has 13,540 triangles, a 20-bone armature and 15 materials.
The native game mesh has 13,828 triangles so both sides of the cape render.
The editable source opens on Idle. To audition another action in Blender,
mute the Idle track and unmute the desired action in the NLA Editor.
The GLB is self-contained and includes all thirteen clips.

Idle and Run loop. Eleven cast clips have distinct authored gestures.
motion.json lists timings in frames at 30 fps, including contact and release
cues. Root motion stays in place so the match host can own displacement.

icons/ contains eleven ability icons and one Resonance status icon at 256 px.
portrait.png is the 512 px character portrait used in the private client.
The atlas is arranged in four columns, read left to right, top to bottom.
Spellbook.png identifies each icon and its intended binding.
Ability design.json describes how the spells and battlerites interact.

VesperArt.bin contains the model and sampled animation data used by the
private Battlerite client. The separate Private Training Kit includes the
playable host, duels and spell gameplay. All thirteen clips can also be
auditioned in the editable model or a glTF animation viewer.

Source/build.py rebuilds the three model formats from model.py and animate.py
using Blender in background mode. The output is written to Source/deliver.

    blender -b --python-exit-code 1 -P Source/build.py

To use an edited model with the existing local Training setup, close the
private client and copy the new VesperArt.bin into private/client/VesperArt
inside the installed match kit. Custom icon replacements use the filenames
in that folder's icons subdirectory.
Keep the retail Steam installation separate.

Source/Training includes the private rig loader, cast and HUD presentation
code, cue format and the effects for the private ability set.
"""
release = outputs / "Vesper - Bellkeeper Art Pack.zip"
with ZipFile(release,"w",ZIP_DEFLATED,compresslevel=7) as z:
    z.writestr("Read me.txt",readme)
    for f in sorted(assets.rglob("*")):
        if f.is_file():
            z.write(f,f.relative_to(assets))
    z.write(sheet,"Spellbook.png")
    z.write(outputs / "Vesper - Private ability design.json","Ability design.json")
    for name in ("Hero.png","Action poses.png","Motion.mp4","Original model in Training.png","Training cast details.png","Banked Chime with two players.png","Native duel result.png"):
        z.write(outputs / ("Vesper - "+name),"Gallery/"+name)
    for name in ("VesperCastFx.cs","VesperRig.cs","VesperPresentation.cs","VesperArenaFx.cs","VesperCue.cs","VesperCostumeLight.cs","VesperPortrait.cs"):
        z.write(base.parent / "native-retail" / name,"Source/Training/"+name)
    for f in ("build.py","model.py","animate.py","portrait.py","showcase.py"):
        z.write(base / f,"Source/"+f)
with ZipFile(release) as z:
    assert z.testzip() is None and len([n for n in z.namelist() if n.startswith("icons/")])==12
print(release,release.stat().st_size)
