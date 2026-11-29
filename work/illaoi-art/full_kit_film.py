"""Chapter a verified native duel capture using replicated spell timestamps."""
import argparse
import csv
import json
import subprocess
import wave
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont
from film_clock import clock

def ff(*args):
    subprocess.run(['ffmpeg','-hide_banner','-loglevel','error','-nostdin','-y',*map(str,args)],check=True)

def capture_clock(folder):
    sync=json.loads((folder/'sync.json').read_text())
    client=Path(sync['client'])
    if not (client.parent/'independent-players.txt').exists():
        raise ValueError('Capture requires the verified native duel')
    with (client/'illaoi-events.csv').open() as stream:
        events=list(csv.DictReader(stream))
    to_seconds=clock(folder)
    def time_of(action,index=0):
        tick=[int(e['tick']) for e in events if e['actor']=='200' and e['action']==action][index]
        return to_seconds(tick)
    return time_of

def make_film(folder, destination, defender=None):
    from mix_kit_sounds import render
    render(folder,folder/'kit-sounds.wav')
    owner_clock=capture_clock(folder)
    shots=[
        ('IdolsWake','F', "Idol’s Wake",'The inner wave lands and the wall tentacle answers. The outer ring follows.','idols-wake',2.0),
        ('SpiritLine','M2', 'Spirit Line','The catch points along the cast direction. A hit pulls a violet double away from Vesper.','spirit-line',2.35),
        ('SpiritSpent','M1', 'Idol Strike','Illaoi shatters the double with her idol. Vesper becomes a Vessel.','idol-strike',1.0),
        ('IdolCall','Q', 'Call and Response','The idol strikes first. The tentacle on the wall coils, then sweeps across the second lane.','call-and-response',1.95),
        ('BreakerStep','SPACE', 'Breaker Step','Contact calls the nearby wall tentacle to the landing point.','breaker-step',1.8),
        ('StoneBrace','E', 'Stone Brace','Catch the incoming shot and watch for the delayed close-range counter.','stone-brace',1.65),
        ('SoulClaim','EX M2', 'Soul Claim','Two violet rings signal the longer windup. A hit exposes a stronger spirit.','soul-claim',2.05),
        ('DeepBrace','EX E', 'Deep Brace','The full circle protects Illaoi from a hit arriving at any angle.','deep-brace',1.7),
        ('Undertow','R', 'Undertow','The pool marks its center, then pulls the target toward it.','undertow',1.6)]
    clips=[(folder, owner_clock(action), (action,key,title,caption,slug,after))
           for action,key,title,caption,slug,after in shots]
    defender=defender or folder.parent/"illaoi-readability"
    if (defender/"sync.json").is_file():
        defender_clock=capture_clock(defender)
        render(defender, defender/"kit-sounds.wav")
        for index,title,caption in [(0,"Breaker Step · Miss","Illaoi sweeps past Vesper. The idol carries wide and Vesper holds position."),
                                    (1,"Breaker Step · Hit","Illaoi crosses Vesper. The impact lands on his shoulders and deals 8 damage.")]:
            clips.append((defender,defender_clock("BreakerStep",index),
                          ("BreakerStep","DEFENDER VIEW",title,caption,"breaker-step",1.38)))
    art=Path(__file__).resolve().parents[1]/'native-retail/qa-client/VesperArt/illaoi'
    def font(file,size):
        return ImageFont.truetype('C:/Windows/Fonts/'+file,size)
    chapters=[';FFMETADATA1','title=Illaoi | Private Battlerite']
    manifest=[]
    audio_segments=[]
    total=0
    for i,(source,p,(action,key,title,caption,slug,after)) in enumerate(clips):
        start=max(0,p-(1.15 if action=='SpiritSpent' else .48))
        length=round((p+after-start)*30)
        panel=Image.new('RGB',(1600,148),'#10252a')
        d=ImageDraw.Draw(panel)
        d.rectangle((0,0,1599,2),fill='#ad966d')
        icon=Image.open(art/(slug+'.png')).convert('RGB').resize((104,104),Image.Resampling.LANCZOS)
        panel.paste(icon,(30,22))
        d.text((158,12),'ILLAOI   /   '+key,font=font('segoeuib.ttf',19),fill='#8ce5d0')
        d.text((156,38),title,font=font('georgia.ttf',39),fill='#fff0d6')
        d.text((158,99),caption,font=font('segoeui.ttf',22),fill='#e0efed')
        label=folder/f'kit-card-{i}.png'
        panel.save(label)
        scene=folder/f'kit-scene-{i}.mp4'
        framing='' if action in ('IdolsWake','Undertow') else 'crop=iw*0.67:ih*0.71:(iw-ow)*0.58:(ih-oh)*0.44,'
        if action=='IdolCall':
            framing='crop=iw*0.68:ih*0.98:(iw-ow)*0.53:ih-oh,'
        ff('-ss',format(start,'.6f'),'-i',source/'native.mp4','-loop','1','-framerate',30,'-i',label,
           '-filter_complex_threads',4,'-filter_complex',
           '[0:v]'+framing+'fps=30,scale=1600:752:force_original_aspect_ratio=decrease:flags=lanczos,pad=1600:752:(ow-iw)/2:(oh-ih)/2,setsar=1[g];[g][1:v]vstack,format=yuv420p[v]',
           '-map','[v]','-an','-frames:v',length,'-c:v','libx264','-threads',4,'-preset','veryfast','-crf',17,scene)
        audio_segments.append((source/'kit-sounds.wav',start,length))
        manifest.append("file '"+scene.as_posix()+"'")
        chapters+=['[CHAPTER]','TIMEBASE=1/1000',f'START={round(total*1000/30)}',f'END={round((total+length)*1000/30)}','title='+title]
        total+=length
    (folder/'kit-scenes.txt').write_text('\n'.join(manifest)+'\n')
    (folder/'kit-chapters.txt').write_text('\n'.join(chapters)+'\n',encoding='utf8')
    joined=folder/'kit-film-track.wav'
    # AAC priming is applied once to the finished film, never once per chapter.
    with wave.open(str(joined),'wb') as out:
        out.setparams((1,2,22050,0,'NONE','not compressed'))
        for wav,start,length in audio_segments:
            with wave.open(str(wav),'rb') as src:
                if (src.getnchannels(),src.getsampwidth(),src.getframerate())!=(1,2,22050):
                    raise ValueError('Unexpected authored audio format')
                src.setpos(round(start*22050))
                chunk=src.readframes(length*735)
                if len(chunk)!=length*735*2: raise ValueError('Audio scene outside recording')
                out.writeframesraw(chunk)
    ff('-f','concat','-safe',0,'-i',folder/'kit-scenes.txt','-i',joined,'-f','ffmetadata','-i',folder/'kit-chapters.txt',
       '-map','0:v:0','-map','1:a:0','-map_chapters',2,'-map_metadata',2,'-c:v','copy','-c:a','aac','-b:a','128k','-movflags','+faststart',destination)
    ff('-xerror','-i',destination,'-map','0:v:0','-map','0:a:0','-f','null','-')
    print(destination,round(total/30,2),'seconds')

if __name__=='__main__':
    cli=argparse.ArgumentParser()
    cli.add_argument('folder',type=Path)
    cli.add_argument('output',type=Path)
    cli.add_argument('--defender',type=Path,help='Use this verified defender recording for the final two chapters.')
    args=cli.parse_args()
    make_film(args.folder.resolve(),args.output,args.defender.resolve() if args.defender else None)
