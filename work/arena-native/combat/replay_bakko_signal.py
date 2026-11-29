from pathlib import Path
from struct import unpack_from,unpack
from math import ceil
from collections import Counter
import sys, re
here=Path(__file__).parent
bakko=1422481252
net=Path(r'D:/Steam/steamapps/common/Battlerite/Old/409/NetworkStructure.bin').read_bytes()
count=unpack_from('<i',net,4)[0]; s=8; keys=[]
for _ in range(count):
 n,id=unpack_from('<ii',net,s);keys.append(id);s+=4+(n+7)//8
keys=sorted(keys); idx=keys.index(bakko)+1
from replay_world import Bits, entries, records
schema=(here/'bakko-409-row.txt').read_text('utf-8-sig').splitlines()
states={}; ends=[45,48,72,80,82,103]
for line in schema:
 m=re.search(r'SLOT\s+(\d+)\s+(-?\d+)\s+([\w ]*?)\s*sync=(\w+) type=(\w+) min=(.*?) max=(.*?) prec=(\d+) def=',line)
 if m:states[int(m[1])]=m.groups()[1:]
def value(e,typ,mi,ma,pre):
 if typ=='Bool':return bool(e.get(1))
 if typ=='GameObjectId':return (e.get(10),e.get(8))
 if typ=='GameObjectTypeId':
  i=e.get(14);return keys[i-1] if i else 0
 if typ in ('Int','Float'):
  if mi==ma:
   if typ=='Int':return e.get(32)
   e.align();return unpack('<f',e.get(32).to_bytes(4,'little'))[0]
  factor=10**int(pre) if typ=='Float' else 1; width=round((float(ma)-float(mi))*factor).bit_length()
  return e.get(width)/factor+float(mi)
 if typ=='Vector2':
  xy=lambda s:list(map(float,re.findall(r'[XY]:([-\d.]+)',s)))
  lo,hi=xy(mi),xy(ma)
  if lo==hi:
   e.align();return (unpack('<f',e.get(32).to_bytes(4,'little'))[0],unpack('<f',e.get(32).to_bytes(4,'little'))[0])
  return tuple(value(e,'Float',str(a),str(b),pre) for a,b in zip(lo,hi))
 if typ in ('ModificationId','StateListenerId'):return None
 if typ=='EnumValue':return e.get(32)
 if typ=='UserId':return e.get(6),e.get(8)
 raise ValueError(typ)
def signals(path):
 p=path.read_bytes();spawns=set()
 for t,tick,ent,gen,tp,e in entries(p):
  if tp==idx: spawns.add(ent)
 print(path.name,'stock Bakko type wire',idx,'entities',spawns)
 found=Counter();active={}
 for t,tick,ent,gen,tp,e in entries(p):
  if tp:active[ent]=tp
  if active.get(ent)!=idx:continue
  if not e.get(1):continue
  local=bool(e.get(1)); start=0;data={}
  try:
   for end in ends:
    include=start==0 or e.get(1)
    for i in range(start,end):
     if not include:break
     key,name,sync,typ,mi,ma,prec=states[i]
     if sync=='Code' or (sync=='LocalUser' and not local) or (sync=='OtherUsers' and local):continue
     if e.get(1):
      v=value(e,typ,mi,ma,prec)
      if name.strip() in ('MaxHealth','Health') or i in [3,6,10,32,38,40,41,43,83]:data[i]=v
    start=end
  except (ValueError,KeyError,IndexError):continue
  if data and all(0<=data[k]<=350 for k in (21,89) if k in data):
   for k,v in data.items():
    found[(k,v)]+=1
    if k in (21,89) and found[(k,v)]==1: print(round(t,2),tick,ent,k,v)
   if 1055<=tick<=1088: print('phase',round(t,2),tick,ent,data)
   if 32 in data and data[32] in (713928362,1029450594,375275413):print('WAR',round(t,2),tick,ent,data)
 print('MAX HEALTH',[(k,v) for k,v in found.items() if k[0]==21])
if __name__=='__main__':signals(Path(sys.argv[1]))
