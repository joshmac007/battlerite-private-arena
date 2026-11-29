from pathlib import Path
base=Path(__file__).resolve().parent
src=base.parent/'build_illaoi.py'
ns={'__file__':str(src)}
exec(src.read_text().split('def text(f,s):')[0],ns)
pose=ns['pose'];keys=ns['cast_keys'];bones=ns['bones'];vec=ns['vec'];Mat=ns['Matrix']
for name,frame,target in [('Idol Strike',8,(.05,.83,1.03)),('Call and Response',12,(.15,.42,.76)),('Brace Counter',6,(.15,.83,1.00)),("Idol's Wake",15,(.08,.42,.70)),("Idol's Wake",33,(.08,.42,.7))]:
 li=keys[name];index=next(i for i,row in enumerate(li) if row[0]==frame);old=li[index]
 best=10;win=None
 for twist in (-55,-42,-33,-25,-18,-10):
  for arm in (-70,-55,-40,-30,-20,-10):
   for sweep in (-5,10,25,45,65,80):
    for elbow in (-5,-18,-30):
     row=list(old);row[3:7]=twist,arm,sweep,elbow;li[index]=row
     worlds={}
     for (nm,p,_),(v,q) in zip(bones,pose(name,frame)):
      m=Mat.Translation(v)@q.to_matrix().to_4x4();worlds[nm]=worlds[p]@m if p else m
     tip=worlds['Idol']@vec((.11,-.20,.08))
     score=sum((a-b)**2 for a,b in zip(tip,target))
     if score<best:best=score;win=(twist,arm,sweep,elbow,tuple(round(x,3) for x in tip))
 li[index]=old;print(name,frame,win)
