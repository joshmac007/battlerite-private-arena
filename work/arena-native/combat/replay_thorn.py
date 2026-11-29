"""Compare the three first-slot release objects to the unmodified v410 Thorn match."""
from pathlib import Path
import re,sys,struct
import replay_bakko_signal as wire
from replay_world import Coverage, snapshots, stock_types
here=Path(__file__).parent
p=Path(r"D:/Steam/steamapps/common/Battlerite")
registry=p/"Battlerite/NetworkStructure.bin"
wire.keys=stock_types(registry)[1:]
rows={}
for line in (here/"thorn-rows.txt").read_text("utf-8-sig").splitlines():
 if line.startswith("ID"):
  key,head=map(int,re.findall(r"\d+",line)); slots={};ends=[head];rows[key]=slots,ends
 elif line.startswith(" GROUP"):
  start,n=map(int,re.findall(r"\d+",line));ends.append(start+n)
 else:
  m=re.search(r"SLOT\s+(\d+)\s+(-?\d+)\s+([\w ]*?)\s*sync=(\w+) type=(\w+) min=(.*?) max=(.*?) prec=(\d+) def=",line)
  if m: slots[int(m[1])]=m.groups()[1:]
def read_value(e,type,lo,hi,precision):
 if type=="GameValueList":
  return [(e.get(10),e.get(8)) for _ in range(e.get(8)//2)]
 return wire.value(e,type,lo,hi,precision)
hero=1463164578
known={};seen=set()
def entries(data):
 coverage=Coverage()
 for timestamp,tick,_,removed,changes in snapshots(data,coverage,registry):
  for target,gen,impact in removed:
   if known.get(target,(None,None))[0]==gen:known.pop(target)
   if target==200 and gen==1 and 2845<=tick<=2852:print("dire-stop",tick,target,gen,impact)
  for change in changes:
   yield timestamp,tick,*change
 print("world snapshots",coverage.snapshots,"unparsed",dict(coverage.failures))
 if coverage.failures:raise ValueError("Incomplete original recording")

for _,tick,ent,gen,tp,e in entries((p/"Battlerite/ClientReplays/261124-055058.clientreplay").read_bytes()):
 if tp:known[ent]=(gen,wire.keys[tp-1])
 obj=known.get(ent,(None,None))[1]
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
 if obj==hero:
  if ent==20 and 2838<=tick<=2866:print("dire-phases",tick,{k:v for k,v in fields.items() if k in (2,5,31,39,40,42,37,29)})
  if any(v in (924650616,2085496928,1861865761,503632860) for v in fields.values()) and (tick<4500 or obj not in seen): print("cast",tick,ent,fields)
  if fields.get(89,0)==260 and obj not in seen:print("health",tick,ent,fields[89]);seen.add(obj)
 elif tp and (ent,gen) not in seen:
  print("object",tick,ent,gen,obj,fields);seen.add((ent,gen))
