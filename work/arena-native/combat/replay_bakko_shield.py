"""Compare the three first-slot release objects to the unmodified v410 Thorn match."""
from pathlib import Path
import re,sys,struct
import replay_bakko_signal as wire
here=Path(__file__).parent
p=Path(r"D:/Steam/steamapps/common/Battlerite")
net=(p/"Old/409/NetworkStructure.bin").read_bytes()
offset=8
keys=[]
for i in range(struct.unpack_from("<i",net,4)[0]):
 bits,key=struct.unpack_from("<ii",net,offset)
 keys.append(key);offset+=4+(bits+7)//8
wire.keys=sorted(keys)
rows={}
for line in (here/"bakko-shield-rows.txt").read_text("utf-8-sig").splitlines():
 if line.startswith("ID"):
  key,head=map(int,re.findall(r"\d+",line)); slots={};ends=[head];rows[key]=slots,ends
 elif line.startswith(" GROUP"):
  start,n=map(int,re.findall(r"\d+",line));ends.append(start+n)
 else:
  m=re.search(r"SLOT\s+(\d+)\s+(-?\d+)\s+([\w ]*?)\s*sync=(\w+) type=(\w+) min=(.*?) max=(.*?) prec=(\d+) def=",line)
  if m: slots[int(m[1])]=m.groups()[1:]
def read_value(e,type,lo,hi,precision):
 if type=="EffectAsset":return e.get(12)-1
 if type=="GameValueList":
  return [(e.get(10),e.get(8)) for _ in range(e.get(8)//2)]
 return wire.value(e,type,lo,hi,precision)
hero=1422481252
known={};seen=set()
def entries(data):
 for timestamp,world in wire.records(data):
  if not world.get(1):continue
  tick=world.get(17);world.get(22)
  try:
   for _ in range(world.get(6)):
    target=world.get(10); gen=world.get(8)
    if not world.get(1):continue
    if world.get(1):raise ValueError('typed')
    impact={}
    for _ in range(world.get(32)):
     k=world.get(32);ty=world.get(8)
     if ty in (1,2,6,8,19):impact[k]=world.get({1:1,2:32,6:18,8:14,19:32}[ty])
     elif ty in (4,5):world.align();impact[k]=world.get((ty-3)*32)
     else:raise ValueError('unknown')
    if target==200 and gen==1 and 2845<=tick<=2852:print("dire-stop",tick,target,gen,impact)
   count=world.get(10)
   for _ in range(count):
    e=world.cut(world.get(14));spawn=e.get(1);ent=e.get(10)
    gen=e.get(8) if spawn else None;typ=e.get(14) if spawn else 0
    yield timestamp,tick,ent,gen,typ,e
  except (ValueError,IndexError):continue

for _,tick,ent,gen,tp,e in entries((p/"Battlerite/ClientReplays"/(sys.argv[1] if len(sys.argv)>1 else "240724-045057.clientreplay")).read_bytes()):
 if tp:known[ent]=wire.keys[tp-1]
 obj=known.get(ent)
 if tp and ent in (788,591,756) and tick in range(3100,6200):print("referent",tick,ent,gen,obj)
 if obj not in rows or not e.get(1):continue
 local=e.get(1);slots,ends=rows[obj];start=0;fields={}
 for end in ends:
  group=start==0 or e.get(1)
  for i in range(start,end):
   if not group:break
   key,name,sync,typ,lo,hi,precision=slots[i]
   if sync=="Code" or (sync=="LocalUser" and not local) or (sync=="OtherUsers" and local):continue
   if e.get(1):
    try:fields[i]=read_value(e,typ,lo,hi,precision)
    except (IndexError,ValueError):break
  else:start=end;continue
  if group:break
  start=end
 if obj==1447505334 and (0 in fields or 1 in fields):print("guard-contact",tick,ent,fields,[(k,known.get(fields[k][0])) for k in (0,1) if k in fields])
 if obj==hero:
  if ent==20 and 2838<=tick<=2866:print("dire-phases",tick,{k:v for k,v in fields.items() if k in (2,5,31,39,40,42,37,29)})
  if any(v in (1445018825,1546404495) for v in fields.values()) and (tick<9000 or obj not in seen): print("cast",tick,ent,fields)
  if fields.get(89,0)==260 and obj not in seen:print("health",tick,ent,fields[89]);seen.add(obj)
 elif tp and (ent,gen) not in seen:
  print("object",tick,ent,gen,obj,fields);seen.add((ent,gen))

