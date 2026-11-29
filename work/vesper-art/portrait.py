from pathlib import Path
import sys
import bpy
from mathutils import Vector
base=Path(__file__).resolve().parent
sys.path.insert(0,str(base))
import showcase as s
arm=s.find_armature(bpy.context.scene)
with s.studio(arm) as (scene,anim,objects):
    s.set_pose(scene,anim,bpy.data.actions["Idle"],.26)
    low,high=s.limits(s.bounds(objects))
    s.stage_design(scene,arm.matrix_world.translation.copy(),low.z,high.z-low.z)
    head=arm.matrix_world @ arm.pose.bones["Head"].head
    # Frame mask, crown and pauldrons at icon size.
    center=head+Vector((0,0,.145))
    scene.render.resolution_x=scene.render.resolution_y=512
    camera=scene.camera
    camera.location=center+Vector((1.1,-4.9,.90))
    s.aim(camera,center)
    camera.data.ortho_scale=1.08
    scene.render.filepath=str(base/"deliver/portrait.png")
    bpy.ops.render.render(write_still=True,scene=scene.name)
