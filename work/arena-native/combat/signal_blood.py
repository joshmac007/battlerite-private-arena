from replay_bakko_signal import *
states={}
for l in (here/'blood-409-row.txt').read_text('utf-8-sig').splitlines():
 m=re.search(r'SLOT\s+(\d+)\s+(-?\d+)\s+([\w ]*?)\s*sync=(\w+) type=(\w+) min=(.*?) max=(.*?) prec=(\d+) def=',l)
 if m:states[int(m[1])]=m.groups()[1:]
blood=keys.index(143096614)+1
for t,tick,ent,gen,tp,e in entries(Path(sys.argv[1]).read_bytes()):
 if tp!=blood or not e.get(1):continue
 local=e.get(1);start=0;d={}
 for end in [9,10,14,15]:
  inc=start==0 or e.get(1)
  for i in range(start,end):
   if not inc:break
   key,name,sync,typ,mi,ma,pre=states[i]
   if e.get(1): d[i]=value(e,typ,mi,ma,pre)
  start=end
 if d:print(tick,ent,gen,d)
