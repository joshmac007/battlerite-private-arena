"""Render a single exported runtime model at the matched study cameras (Blender 4.2)."""
from pathlib import Path
import struct
import sys

import bpy
from mathutils import Matrix, Quaternion, Vector

opts=sys.argv[sys.argv.index("--")+1:]
source, dest = [Path(arg).resolve() for arg in opts[:2]]
dest.mkdir(parents=True,exist_ok=True)
with source.open("rb") as f:
    def unpack(fmt):
        return struct.unpack("<"+fmt,f.read(struct.calcsize("<"+fmt)))
    def count():
        return unpack("i")[0]
    def name():
        return f.read(unpack("B")[0]).decode("utf8")
    def pose():
        x,y,z,qx,qy,qz,qw=unpack("7f")
        return Matrix.Translation(Vector((x,y,z))) @ Quaternion((qw,qx,qy,qz)).to_matrix().to_4x4()
    assert count()==0x31534156
    parents=[]
    names=[]
    for _ in range(count()):
        names.append(name());parents.append(count());pose()
    surfaces=[]
    for _ in range(count()):
        mat=name();rgb=unpack("3f")
        vs=[unpack("6fi") for _ in range(count())]
        indices=unpack(f"{count()}i")
        surfaces.append((mat,rgb,vs,indices))
    skin=None
    for _ in range(count()):
        clip=name();rate,length=unpack("fi")
        if clip=="Idle":
            skin=[]
            for parent in parents:
                matrix=pose()
                skin.append(skin[parent]@matrix if parent>=0 else matrix)
            break
        f.seek(length*len(parents)*28,1)
assert skin is not None

bpy.ops.object.select_all(action="SELECT");bpy.ops.object.delete(use_global=False)
scene=bpy.context.scene
def linear(s):return s/12.92 if s<=.04045 else ((s+.055)/1.055)**2.4
def xyz(p):return (p.x,-p.z,p.y)
idol_shapes=[]
for group,rgb,vs,indices in surfaces:
    mat=bpy.data.materials.new(group);mat.use_nodes=True
    shader=mat.node_tree.nodes.get("Principled BSDF")
    rgba=tuple(linear(c) for c in rgb)+(1,)
    shader.inputs["Base Color"].default_value=rgba
    metallic=group.startswith(("Brass","Gold"))
    shader.inputs["Roughness"].default_value=.41 if metallic else .68
    shader.inputs["Metallic"].default_value=.55 if metallic else 0
    if group.startswith("Lumen"):
        shader.inputs["Emission Color"].default_value=rgba
        shader.inputs["Emission Strength"].default_value=.50
    for idol in (False,True):
        verts=[];normals=[];remap={}
        for i,(x,y,z,nx,ny,nz,bone) in enumerate(vs):
            if (names[bone]=="Idol")!=idol:continue
            remap[i]=len(verts)
            verts.append(xyz(skin[bone]@Vector((x,y,z))))
            normals.append(xyz(skin[bone].to_3x3()@Vector((nx,ny,nz))))
        if not verts:continue
        faces=[tuple(remap[i] for i in indices[j:j+3]) for j in range(0,len(indices),3) if indices[j] in remap]
        mesh=bpy.data.meshes.new(group);mesh.from_pydata(verts,[],faces);mesh.update()
        obj=bpy.data.objects.new(group,mesh);bpy.context.collection.objects.link(obj)
        obj.data.materials.append(mat)
        for face in mesh.polygons:face.use_smooth=True
        mesh.normals_split_custom_set_from_vertices(normals)
        if idol:idol_shapes.append(obj)

def aim(obj,point):
    obj.rotation_euler=(Vector(point)-obj.location).to_track_quat("-Z","Y").to_euler()
scene.render.engine="CYCLES";scene.cycles.samples=16
scene.cycles.use_denoising=True
scene.render.threads_mode="FIXED";scene.render.threads=6
scene.render.film_transparent=True;scene.render.image_settings.color_mode="RGBA"
scene.world.use_nodes=True
bg=scene.world.node_tree.nodes["Background"];bg.inputs[0].default_value=(.38,.46,.47,1);bg.inputs[1].default_value=.42
for label,pos,power,size,rgb in [
    ("Main",(-3,-4.5,5),490,3.3,(1,.90,.80)),
    ("Front fill",(2.6,-3,2.9),235,3.1,(.87,.94,1)),
    ("Rear",(1.5,3.4,4.3),460,2.6,(.75,.95,.98))]:
    lamp=bpy.data.lights.new(label,"AREA");lamp.energy=power;lamp.shape="DISK";lamp.size=size;lamp.color=rgb
    obj=bpy.data.objects.new(label,lamp);bpy.context.collection.objects.link(obj);obj.location=pos;aim(obj,(0,0,1.1))
camera=bpy.data.cameras.new("Study");cam=bpy.data.objects.new("Study",camera)
bpy.context.collection.objects.link(cam);scene.camera=cam;camera.type="ORTHO"
idol_points=[v.co for obj in idol_shapes for v in obj.data.vertices]
idol_focus=Vector(tuple((min(p[i] for p in idol_points)+max(p[i] for p in idol_points))*.5 for i in range(3)))
views=[
    ("front",(.12,0,1.15),(2.25,-7.7,1.90),2.60,(700,850)),
    ("back",(.10,0,1.10),(-3.6,7.7,4.4),2.71,(500,540)),
    ("idol",idol_focus,(.3,-2,7),1.32,(510,405))]
if "comparison" in opts:
    idol_basis=skin[names.index("Idol")].to_3x3()
    idol_direction=Vector(xyz(idol_basis @ Vector((.14,.16,1)))).normalized()
    idol_up=Vector(xyz(idol_basis @ Vector((0,1,0)))).normalized()
    views=views[:2]+[
        ("face",(0,-.02,1.99),(.85,-7.5,1.1),.92,(530,350)),
        ("idol",idol_focus,idol_direction*6,1.26,(530,350))]
elif "angles" in opts:
    views=[("idol-"+str(i),idol_focus,direction,1.32,(425,340)) for i,direction in enumerate([(2.3,4.3,7),(.3,-2,7),(-4,2,6),(4,1,3)])]
elif "idol" in opts:views=views[-1:]
for label,focus,offset,scale,res in views:
    if label.startswith("idol"):
        for obj in scene.objects:
            if obj.type=="MESH":obj.hide_render=obj not in idol_shapes
    cam.location=Vector(focus)+Vector(offset);aim(cam,focus);camera.ortho_scale=scale
    if "comparison" in opts and label=="idol":
        right=idol_up.cross(idol_direction).normalized()
        up=idol_direction.cross(right).normalized()
        cam.rotation_euler=Matrix((right,up,idol_direction)).transposed().to_euler()
    scene.render.resolution_x,scene.render.resolution_y=res
    scene.render.resolution_percentage=100
    scene.render.filepath=str(dest/(label+".png"));bpy.ops.render.render(write_still=True)
