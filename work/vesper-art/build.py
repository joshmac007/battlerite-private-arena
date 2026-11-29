"""Build Vesper's editable rig, portable skinned model and private-client asset."""
from pathlib import Path
import json
import shutil
import struct
import sys

import bpy
from mathutils import Matrix, Vector

base = Path(__file__).resolve().parent
sys.path.insert(0, str(base))
from model import create, palette
from animate import animate

out = base / "deliver"
out.mkdir(exist_ok=True)
scene = bpy.context.scene
scene.render.fps = 30
bpy.context.preferences.filepaths.save_version = 0
arm, mesh = create()
actions = animate(arm)
bones = list(arm.data.bones)
index = {b.name: i for i, b in enumerate(bones)}
unity = Matrix(((1,0,0,0), (0,0,1,0), (0,-1,0,0), (0,0,0,1)))
inverse = unity.inverted()
axis = unity.to_3x3()

def write_string(file, s):
    data = s.encode("utf8")
    length = len(data)
    while length >= 128:
        file.write(bytes([(length & 127) | 128]))
        length >>= 7
    file.write(bytes([length]))
    file.write(data)

def transform(file, matrix, prev=None):
    relative = unity @ matrix @ inverse
    q = relative.to_quaternion().normalized()
    if prev is not None and prev.dot(q) < 0:
        q.negate()
    file.write(struct.pack("<7f", *relative.translation, q.x, q.y, q.z, q.w))
    return q

def geometry(file):
    data = mesh.data
    data.calc_loop_triangles()
    mats = list(data.materials)
    file.write(struct.pack("<i", len(mats)))
    bind = [b.matrix_local.inverted() for b in bones]
    rot = [m.to_quaternion() for m in bind]
    for mi, mat in enumerate(mats):
        write_string(file, mat.name)
        hx = palette[mat.name][0]
        file.write(struct.pack("<3f", *(int(hx[i:i+2],16)/255 for i in (0,2,4))))
        vertices, triangles, lookup = [], [], {}
        for tri in data.loop_triangles:
            if tri.material_index != mi:
                continue
            group = data.vertices[tri.vertices[0]].groups[0].group
            # The cut silk panels have two visible faces; Unity's materials cull
            # the reverse face, unlike the two-sided materials in the GLB.
            fabric = mesh.vertex_groups[group].name.startswith("Cape.") and not data.polygons[tri.polygon_index].use_smooth
            for sign in ((1,-1) if fabric else (1,)):
                indices = []
                for li in tri.loops:
                    vi = data.loops[li].vertex_index
                    v = data.vertices[vi]
                    normal = sign * data.corner_normals[li].vector
                    key = (vi, *(round(n,5) for n in normal))
                    if key not in lookup:
                        bi = index[mesh.vertex_groups[v.groups[0].group].name]
                        pos = axis @ (bind[bi] @ v.co)
                        norm = axis @ (rot[bi] @ normal)
                        lookup[key] = len(vertices)
                        vertices.append(struct.pack("<6fi", *pos, *norm, bi))
                    indices.append(lookup[key])
                # The retail Cube mesh winds Cross(v1-v0,v2-v0) along its normal.
                triangles.extend(indices if sign==1 else reversed(indices))
        assert 0 < len(vertices) < 65536, mat.name
        file.write(struct.pack("<i", len(vertices)))
        file.writelines(vertices)
        file.write(struct.pack("<i", len(triangles)))
        file.write(struct.pack("<%di" % len(triangles), *triangles))

def runtime_file(path):
    anim = arm.animation_data
    anim.use_nla = False
    with path.open("wb") as file:
        file.write(struct.pack("<2i", 0x31534156, len(bones)))
        for b in bones:
            write_string(file, b.name)
            parent = index[b.parent.name] if b.parent else -1
            assert parent < index[b.name]
            file.write(struct.pack("<i", parent))
            transform(file,b.parent.matrix_local.inverted() @ b.matrix_local if b.parent else b.matrix_local)
        geometry(file)
        file.write(struct.pack("<i", len(actions)))
        for name, action in actions.items():
            anim.action = action
            start, end = (round(x) for x in action.frame_range)
            write_string(file, name)
            file.write(struct.pack("<fi", 30., end-start+1))
            previous = [None]*len(bones)
            for frame in range(start, end+1):
                scene.frame_set(frame)
                for i,b in enumerate(bones):
                    pb = arm.pose.bones[b.name]
                    local = pb.parent.matrix.inverted() @ pb.matrix if pb.parent else pb.matrix
                    previous[i] = transform(file, local, previous[i])
    anim.action = None
    anim.use_nla = True
    scene.frame_set(0)

runtime_file(out / "VesperArt.bin")
native = base.parent / "native-retail/qa-client/VesperArt"
if native.is_dir():
    shutil.copyfile(out / "VesperArt.bin", native / "VesperArt.bin")
if "--runtime-only" in sys.argv:
    print("Private Training model updated", flush=True)
    sys.exit(0)

bpy.ops.object.select_all(action="DESELECT")
bpy.context.view_layer.objects.active = mesh
mesh.select_set(True)
arm.hide_render = False
for screen in bpy.data.screens:
    for area in screen.areas:
        if area.type == "VIEW_3D":
            space = area.spaces.active
            space.region_3d.view_location = (0,0,1.19)
            space.region_3d.view_distance = 4.6
            space.region_3d.view_rotation = (Vector((-.9,-4.,2.2)) - Vector((0,0,1.19))).to_track_quat('Z','Y')
            space.shading.color_type = 'MATERIAL'
            space.overlay.show_overlays = False
bpy.ops.wm.save_as_mainfile(filepath=str(out / "Vesper.blend"))
bpy.ops.export_scene.gltf(filepath=str(out / "Vesper.glb"),export_format='GLB',export_yup=True,
                          export_animations=True,export_animation_mode='ACTIONS',export_frame_range=False,
                          export_skins=True,export_extras=True)
catalog = {n: {"fps":30, "frames":list(map(round,a.frame_range)), "loop":bool(a["loop"]),
               "cues": json.loads(a["cue_frames"])} for n,a in actions.items()}
(out / "motion.json").write_text(json.dumps(catalog, indent=2) + "\n", encoding="utf8")
print("EXPORTED",len(bones),"bones", len(actions),"clips",len(mesh.data.loop_triangles),"triangles")
