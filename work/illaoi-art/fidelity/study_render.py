from pathlib import Path
import bpy,sys,math
from mathutils import Vector
# Run immediately after build_illaoi.py, which leaves the posed mesh and studio lights.
base=Path(__file__).resolve().parent
scene=bpy.context.scene; cam=scene.camera
scene.cycles.samples=32
scene.render.film_transparent=True
for light in [o for o in scene.objects if o.type=="LIGHT"]:
    if light.name=="sea rim": light.data.energy=360
    if light.name=="softbox": light.data.energy=650
    if light.name=="eye fill": light.data.energy=175
for name,focus,offset,scale,res in [
 ("three-quarter",(.12,0,1.14),(2.8,-7.9,2.9),2.85,(960,1160)),
 ("rear",(.03,0,1.13),(-4.2,7.7,2.9),2.81,(600,850)),
 ("relic",(1.0,-.36,.74),(1.95,-6.9,2.0),1.36,(630,575))]:
 cam.location=Vector(focus)+Vector(offset)
 cam.rotation_euler=(Vector(focus)-cam.location).to_track_quat("-Z","Y").to_euler()
 cam.data.ortho_scale=scale;scene.render.resolution_x,scene.render.resolution_y=res
 if name=="relic":
    for o in scene.objects:
      if o.type=="MESH":o.hide_render=not o.name.startswith("Idol ")
    # Center the closeup on the actual occupied bounds of the posed idol.
    verts=[o.matrix_world@v.co for o in scene.objects if o.type=="MESH" and not o.hide_render for v in o.data.vertices]
    low=Vector(tuple(min(v[k] for v in verts) for k in range(3)));high=Vector(tuple(max(v[k] for v in verts) for k in range(3)))
    focus=(low+high)*.5;cam.location=focus+Vector((1.82,-7.2,2.65))
    cam.rotation_euler=(focus-cam.location).to_track_quat("-Z","Y").to_euler()
    cam.data.ortho_scale=max(high.x-low.x,high.z-low.z)*1.25
 scene.render.filepath=str(base/(name+".png"));bpy.ops.render.render(write_still=True)
