from pathlib import Path
import bpy, math, struct, sys
from mathutils import Vector, Matrix, Quaternion
base=Path(__file__).resolve().parent
art=base.parent/"native-retail/qa-client/VesperArt/illaoi/IllaoiArt.bin"
options=sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else []
if options:art=Path(options[0]).resolve()
f=art.open("rb")
def r(fmt):return struct.unpack("<"+fmt,f.read(struct.calcsize("<"+fmt)))
def n():return r("i")[0]
def st():return f.read(r("B")[0]).decode()
def tr():
 x,y,z,qx,qy,qz,qw=r("7f")
 return Matrix.Translation(Vector((x,y,z)))@Quaternion((qw,qx,qy,qz)).to_matrix().to_4x4()
assert n()==0x31534156
nb=n();parents=[]
for j in range(nb):st();parents.append(n());tr()
mats=[]
for j in range(n()):
 name=st();colour=r("3f");vs=[r("6fi") for i in range(n())];indices=r(str(n())+"i");mats.append((name,colour,vs,indices))
clips={}
for j in range(n()):
 name=st();fps,frames=r("fi");samples=[]
 for k in range(frames):
  poses=[]
  for parent in parents:
   x=tr();poses.append(poses[parent]@x if parent>=0 else x)
  samples.append(poses)
 clips[name]=samples
bpy.ops.object.select_all(action="SELECT");bpy.ops.object.delete(use_global=False)
takes=[("Spirit Line",7),("Soul Claim",15),("Breaker Step",5),("Stone Brace",6),("Deep Brace",10),("Brace Counter",8),("Undertow",17),("Idol's Wake",12)]
if len(options)>2:
 takes=[(v.split(":")[0],int(v.split(":")[1])) for v in options[2:]]
colors={}
for name,colour,vs,indices in mats:
 m=bpy.data.materials.new(name);m.diffuse_color=tuple(x**2.2 for x in colour)+(1,);colors[name]=m
for j,(clip,frame) in enumerate(takes):
 matrices=clips[clip][frame]
 for name,colour,vs,indices in mats:
  # Bake weighted bone-local points directly from the runtime file.
  vertices=[]
  for x,y,z,nx,ny,nz,bone in vs:
   x,y,z=matrices[bone]@Vector((x,y,z))
   a=.30
   vertices.append((x*math.cos(a)-z*math.sin(a)+j%4*2.57, -(z*math.cos(a)+x*math.sin(a)),y-(j//4)*3.10))
  mesh=bpy.data.meshes.new(clip+name);mesh.from_pydata(vertices,[],[indices[i:i+3] for i in range(0,len(indices),3)])
  ob=bpy.data.objects.new(clip+name,mesh);bpy.context.collection.objects.link(ob);ob.data.materials.append(colors[name])
  for p in mesh.polygons:p.use_smooth=True
scene=bpy.context.scene;scene.render.engine="CYCLES";scene.cycles.samples=6
scene.world.use_nodes=True;scene.world.node_tree.nodes["Background"].inputs[0].default_value=(.13,.16,.19,1)
scene.world.node_tree.nodes["Background"].inputs[1].default_value=.8
for name,at,direction,color,power in [("sun",(0,-4,6),(0,0,0),(1,.90,.74),3.3),("fill",(3,3,6),(0,0,0),(.55,.81,1),1.8)]:
 light=bpy.data.lights.new(name,"SUN");light.energy=power;light.color=color
 obj=bpy.data.objects.new(name,light);bpy.context.collection.objects.link(obj);obj.location=at
 obj.rotation_euler=(Vector(direction)-obj.location).to_track_quat("-Z","Y").to_euler()
cam=bpy.data.cameras.new("pose review");obj=bpy.data.objects.new("pose review",cam);bpy.context.collection.objects.link(obj);scene.camera=obj
focus=Vector((3.85,0,-.25));obj.location=focus+Vector((0,-11,4));obj.rotation_euler=(focus-obj.location).to_track_quat("-Z","Y").to_euler()
cam.type="ORTHO";cam.ortho_scale=10.70
scene.render.resolution_x=1024;scene.render.resolution_y=630;scene.render.resolution_percentage=100
scene.render.filepath=str(Path(options[1]).resolve() if len(options)>1 else base/"kit-poses.png");bpy.ops.render.render(write_still=True)
