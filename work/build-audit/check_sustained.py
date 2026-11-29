from pathlib import Path
import csv,math
def angle(a,b):return (b-a+180)%360-180
dirs=['illaoi-polished-release/illaoi-flow','illaoi-friend-polish/final/illaoi-movement','illaoi-friend-polish/preview/illaoi-movement','illaoi-friend-polish/final/illaoi-flow']
for folder in dirs:
 p=next((Path('D:/Vesper Private Training/verification')/folder).rglob('walk-start.txt'));s=int(p.read_text())
 for i in (1,2):
  arr=list(csv.DictReader((p.parent/f'client-{i}'/'illaoi-motion.csv').open()))
  have=False;check=False;yaw=0;straight=0;end=-1;old=(0,0);lastclip='Idle';pivots=[]
  for row in arr:
   t=float(row['time']);tick=int(row['tick'])-s
   if tick>210:break
   clip=row['clip'];pos=tuple(float(row[k]) for k in ['groundX','groundZ'])
   if clip not in ('Idle','Run') and clip!=lastclip:have=check=False;straight=0;yaw=float(row.get('desiredYaw') or row['yaw'])
   delta=(pos[0]-old[0],pos[1]-old[1]);d=math.hypot(*delta)
   if .005<d<1:
    if t>=end+.19:have=check=False;straight=0
    end=t+.13
    if clip in ('Idle','Run'):
     req=math.degrees(math.atan2(*delta));a=abs(angle(yaw,req)) if have else 0;ignore=False
     if have and a>115:
      if d<.024:ignore=True
      else:
       if not check:prev=old;st=t;last=t-.04;count=0;check=True
       if t-last>=.025 and d>.026:count+=1;last=t
       dist=math.dist(prev,pos)
       fast=a>150 and straight>1.65 and count>=2 and t-st>=.04 and dist>.35
       if not fast and dist<.86 and t-st<.25:ignore=True
       else:
        pivots.append((tick,round(t-st,3),round(straight,2),fast))
        req=math.degrees(math.atan2(pos[0]-prev[0],pos[1]-prev[1]));run=prev;straight=0
     else:
      if not have or a>40: run=old
      straight=max(0,((pos[0]-run[0])*delta[0]+(pos[1]-run[1])*delta[1])/d)
     if not ignore:yaw=req;have=True;check=False
   old=pos;lastclip=clip
  print(folder,i,pivots)
