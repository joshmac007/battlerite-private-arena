from replay_bakko_signal import *
p=Path(sys.argv[1]).read_bytes()
ids=set()
for line in (here/'blood-spawns.txt').read_text('utf-8-sig').splitlines():
 t,i,g,_=line.split(maxsplit=3);ids.add((int(i),int(g)))
for t,world in records(p):
 if not world.get(1):continue
 tick=world.get(17);ms=world.get(22)
 try:
  for k in range(world.get(6)):
   id=(world.get(10),world.get(8)); vals={}
   if world.get(1):
    if world.get(1):break
    for i in range(world.get(32)):
     key=world.get(32);key=key if key<2**31 else key-2**32;ty=world.get(8)
     if ty==6:v=(world.get(10),world.get(8))
     elif ty==8:v=world.get(14)
     elif ty==2 or ty==19:v=world.get(32)
     elif ty==1:v=world.get(1)
     elif ty in (4,5):world.align();v=tuple(unpack('<f',world.get(32).to_bytes(4,'little'))[0] for _ in range(ty-3))
     else:raise ValueError(ty)
     vals[key]=(ty,v)
   if id in ids:print(tick,id,vals)
 except ValueError:pass
