import csv,math
from pathlib import Path
from statistics import median
run=next(Path('D:/Vesper Private Training/verification/illaoi-polished-release').rglob('walk-start.txt'));s=int(run.read_text())
def diff(a,b):return (b-a+180)%360-180
for seat in ('client-1','client-2'):
 rows=list(csv.DictReader((run.parent/seat/'illaoi-motion.csv').open()))
 for first,last,axis in [(1,40,90),(151,205,352)]:
  a=[r for r in rows if first<=int(r['tick'])-s<=last]
  old_time=float(a[0]['time']);pos=(float(a[0]['groundX']),float(a[0]['groundZ']))
  face=float(a[0]['yaw']);have=False;pending=False;straight=0.;heading=face;moving_until=-1;before=[];after=[]
  for r in a:
   now=float(r['time']);newpos=(float(r['groundX']),float(r['groundZ']));dx,dy=[b-a for a,b in zip(pos,newpos)]
   if .005<math.hypot(dx,dy)<1:
    if now>=moving_until+.19:have=pending=False;straight=0.
    moving_until=now+.13; requested=math.degrees(math.atan2(dx,dy))
    angle=abs(diff(heading,requested))
    if have and angle>115 and math.hypot(dx,dy)<.024:pass
    elif have and angle>115:
     if not pending: pending=True;prev=pos;begin=now;last=now-.04;count=0
     if now-last>=.025 and math.hypot(dx,dy)>.026: count+=1;last=now
     if (angle>150 and straight>1.65 and count>=2 and now-begin>=.046 and math.dist(prev,newpos)>.39) or math.dist(prev,newpos)>=.86 or now-begin>=.25:
      heading=math.degrees(math.atan2(newpos[0]-prev[0],newpos[1]-prev[1]));pending=False;straight=0.;print("pivot",seat,int(r["tick"])-s)
    else:
     if angle>40 or pending:straight=0.
     elif have:straight+=math.hypot(dx,dy)
     heading=requested;have=True;pending=False
   face=(face+diff(face,heading)*(1-math.exp(-max(0,now-old_time)*(19 if now<moving_until else 43))))%360
   if now>float(a[0]['time'])+.15:
    before.append(abs(diff(axis,float(r['yaw']))));after.append(abs(diff(axis,face)))
   pos=newpos;old_time=now
  print(seat,first,len(before),sum(n>90 for n in before),sum(n>90 for n in after),round(float(a[-1]['yaw'])),round(face))
