"""Render Vesper from an existing rig in Blender 4.2.

Call setup(armature, output_directory, mode="all") after exporting the model.
The temporary scene is discarded and the rig's original animation is restored.
Headless use: blender -b character.blend -P showcase.py -- --out directory
"""

import argparse
import math
import shutil
import subprocess
import sys
import tempfile
from contextlib import contextmanager
from pathlib import Path

import bpy
from mathutils import Vector


CLIPS = {
    "idle": ("ready", "battleidle", "combatidle", "idle"),
    "chime": ("chime", "primary"),
    "step": ("echostep", "backbeat", "dash"),
    "knell": ("deathknell", "knell", "ultimate"),
}
HERO = "Vesper - Hero.png"
POSES = "Vesper - Action poses.png"
MOTION = "Vesper - Motion.mp4"


def find_armature(scene):
    rigs = [obj for obj in scene.objects if obj.type == "ARMATURE"]
    if not rigs:
        raise ValueError("The source scene contains no armature.")
    return max(rigs, key=lambda arm: len(arm.data.bones))


def character_objects(arm):
    """Include rigid accessories, skinned meshes and their parenting chain."""
    visible = {arm, *arm.children_recursive}
    for obj in bpy.context.scene.objects:
        if obj.type == "MESH" and any(mod.type == "ARMATURE" and mod.object == arm for mod in obj.modifiers):
            visible.add(obj)
    for obj in list(visible):
        parent = obj.parent
        while parent:
            visible.add(parent)
            parent = parent.parent
    return sorted(visible, key=lambda obj: obj.name)


def choose_action(kind):
    def normalized(name):
        return "".join(c for c in name.casefold() if c.isalnum())

    for token in CLIPS[kind]:
        candidates = [a for a in bpy.data.actions if token in normalized(a.name) and a.fcurves]
        if candidates:
            return min(candidates, key=lambda a: len(a.name))
    return None


def set_pose(stage, anim, action, fraction):
    anim.action = action
    if action is None:
        stage.frame_set(1)
        return
    first, last = action.frame_range
    frame = round(first + fraction * (last - first))
    stage.frame_set(frame)
    print(f"Showcase pose | {action.name} | frame {frame}", flush=True)


def bounds(objects):
    deps = bpy.context.evaluated_depsgraph_get()
    corners = []
    for obj in objects:
        if obj.type != "MESH" or obj.hide_render:
            continue
        evaluated = obj.evaluated_get(deps)
        corners.extend(evaluated.matrix_world @ Vector(p) for p in evaluated.bound_box)
    if not corners:
        raise ValueError("No renderable character meshes are attached to the rig.")
    return corners


def limits(points):
    return (
        Vector([min(p[i] for p in points) for i in range(3)]),
        Vector([max(p[i] for p in points) for i in range(3)]),
    )


def material(name, color, metallic=0.0, roughness=0.5, emission=0.0):
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (*color, 1)
    mat.use_nodes = True
    shader = mat.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = (*color, 1)
    shader.inputs["Roughness"].default_value = roughness
    shader.inputs["Metallic"].default_value = metallic
    if emission:
        shader.inputs["Emission Color"].default_value = (*color, 1)
        shader.inputs["Emission Strength"].default_value = emission
    return mat


def mesh_object(scene, name, verts, faces, mat, smooth=False):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], faces)
    mesh.materials.append(mat)
    mesh.update()
    if smooth:
        for face in mesh.polygons:
            face.use_smooth = True
    obj = bpy.data.objects.new(name, mesh)
    scene.collection.objects.link(obj)
    return obj


def ring_surface(scene, name, cx, cy, z, profile, mat, segments=144):
    verts = []
    faces = []
    for radius, dz in profile:
        for i in range(segments):
            a = math.tau * i / segments
            verts.append((cx + radius * math.cos(a), cy + radius * math.sin(a), z + dz))
    for level in range(len(profile) - 1):
        for i in range(segments):
            a = level * segments + i
            b = level * segments + (i + 1) % segments
            faces.append((a, b, b + segments, a + segments))
    return mesh_object(scene, name, verts, faces, mat, True)


def aim(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def stage_design(scene, center, foot, height):
    """A curved sweep reflects the rim lights. The low dais anchors contact shadows."""
    unit = height / 2.4
    x, y, _ = center
    base = material("Studio | charcoal enamel", (.014, .024, .035), .38, .36)
    brass = material("Studio | dark brass", (.20, .105, .042), .78, .30)
    line = material("Studio | teal inlay", (.022, .115, .105), .48, .4, .10)
    wall = material("Studio | indigo velvet", (.004, .009, .020), .0, .93)
    wall.node_tree.nodes.get("Principled BSDF").inputs["Specular IOR Level"].default_value = .12
    back = [(-23.0, -.13), (2.2, -.13)]
    for i in range(1, 19):
        a = math.pi * .5 * i / 18
        back.append((2.2 + 1.5 * math.sin(a), 1.37 - 1.5 * math.cos(a)))
    back.extend([(3.7, 6.0), (3.7, 15.0)])
    verts, faces = [], []
    for depth, z in back:
        verts.extend([(x - 20*unit, y + depth*unit, foot + z*unit),
                      (x + 20*unit, y + depth*unit, foot + z*unit)])
        if len(verts) >= 4:
            n = len(verts)
            faces.append((n-4, n-3, n-1, n-2))
    mesh_object(scene, "Studio | cyclorama", verts, faces, wall, True)
    profiles = (
        ("dais", [(1.43,-.122), (1.445,-.107), (1.445,-.032), (1.431,-.019), (1.40,-.006), (.001,-.006)], base),
        ("brass bevel", [(1.446,-.082), (1.446,-.065)], brass),
        ("inlaid circle", [(1.30,-.004), (1.292,-.004)], line),
    )
    for name, profile, mat in profiles:
        ring_surface(scene, "Studio | " + name, x, y, foot,
                     [(r*unit, z*unit) for r,z in profile], mat)

    def area(name, offset, target, energy, color, size, height_size=None):
        data = bpy.data.lights.new("Studio | " + name, "AREA")
        data.energy = energy * unit * unit
        data.color = color
        data.shape = "DISK" if height_size is None else "RECTANGLE"
        data.size = size * unit
        if height_size is not None:
            data.size_y = height_size * unit
        obj = bpy.data.objects.new(data.name, data)
        scene.collection.objects.link(obj)
        obj.location = (x + offset[0]*unit, y + offset[1]*unit, foot + offset[2]*unit)
        aim(obj, (x + target[0]*unit, y + target[1]*unit, foot + target[2]*unit))

    area("warm softbox", (-3.4,-4.0,4.8), (0,0,1.3), 500, (1.0,.82,.65), 3.0)
    area("cool fill", (3.1,-2.8,3.1), (0,0,1.2), 290, (.63,.82,1.0), 2.7)
    area("brass rim", (2.1,1.8,3.9), (0,0,1.5), 540, (1.0,.66,.34), 1.4, 3.0)
    area("blue rim", (-2.2,1.8,3.2), (0,0,1.3), 430, (.30,.83,.91), 1.3, 2.6)
    area("backdrop wash", (-1.0,.9,2.9), (.4,3.7,1.65), 105, (.18,.66,.78), 2.2)
    return (base, brass, line, wall)


def camera_for(scene, points, yaw=-17, padding=1.14):
    low, high = limits(points)
    center = (low + high) * .5
    height = high.z - low.z
    angle = math.radians(yaw)
    direction = Vector((math.sin(angle), -math.cos(angle), .125)).normalized()
    camera = scene.camera
    camera.location = center + direction * max(5.7, height * 3)
    aim(camera, center)
    rotation = camera.rotation_euler.to_quaternion()
    right, up = rotation @ Vector((1,0,0)), rotation @ Vector((0,1,0))
    xvals = [p.dot(right) for p in points]
    yvals = [p.dot(up) for p in points]
    aspect = scene.render.resolution_x / scene.render.resolution_y
    width = max((max(yvals) - min(yvals))*aspect, max(xvals)-min(xvals))
    # Orthographic scale is the width in landscape and height in portrait.
    camera.data.ortho_scale = width * padding / min(1.0, aspect)
    lateral = (max(xvals)+min(xvals))*.5 - center.dot(right)
    vertical = (max(yvals)+min(yvals))*.5 - center.dot(up)
    camera.location += right*lateral + up*vertical


def configure(scene):
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 24
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 5
    scene.cycles.transparent_max_bounces = 4
    # Prefer a real accelerator when the bundled build exposes one.
    prefs = bpy.context.preferences.addons.get("cycles")
    if prefs:
        for backend in ("OPTIX", "CUDA", "HIP", "METAL", "ONEAPI"):
            try:
                prefs.preferences.compute_device_type = backend
                prefs.preferences.refresh_devices()
                devices = [d for d in prefs.preferences.devices if d.type == backend]
                if devices:
                    for dev in prefs.preferences.devices:
                        dev.use = dev in devices
                    scene.cycles.device = "GPU"
                    break
            except (AttributeError, TypeError, RuntimeError):
                continue
    world = bpy.data.worlds.new("Studio | ambient")
    world.use_nodes = True
    shader = world.node_tree.nodes.get("Background")
    shader.inputs[0].default_value = (.22,.29,.38,1)
    shader.inputs[1].default_value = .26
    scene.world = world
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"
    scene.render.film_transparent = False
    scene.render.resolution_percentage = 100
    scene.render.fps = 24
    scene.view_settings.view_transform = "AgX"
    data = bpy.data.cameras.new("Studio | portrait lens")
    data.type = "ORTHO"
    cam = bpy.data.objects.new(data.name, data)
    scene.collection.objects.link(cam)
    scene.camera = cam


def render_image(scene, filename, width, height, points, yaw, padding):
    scene.render.resolution_x, scene.render.resolution_y = width, height
    camera_for(scene, points, yaw, padding)
    scene.render.filepath = str(filename)
    bpy.ops.render.render(write_still=True, scene=scene.name)


@contextmanager
def studio(arm):
    source = bpy.context.scene
    win = bpy.context.window
    if win is None:
        raise RuntimeError("No Blender window context is available for the render scene.")
    objects = character_objects(arm)
    anim = arm.animation_data_create()
    prior_action, prior_frame, prior_subframe = anim.action, source.frame_current, source.frame_subframe
    prior_tracks = [(track, track.mute) for track in anim.nla_tracks]
    prior_pose = [(bone, bone.matrix_basis.copy()) for bone in arm.pose.bones]
    scene = bpy.data.scenes.new("Vesper | Studio")
    for obj in objects:
        scene.collection.objects.link(obj)
    try:
        win.scene = scene
        for track, _ in prior_tracks:
            track.mute = True
        configure(scene)
        yield scene, anim, objects
    finally:
        anim.action = prior_action
        for track, mute in prior_tracks:
            track.mute = mute
        for bone, matrix in prior_pose:
            bone.matrix_basis = matrix
        win.scene = source
        source.frame_set(prior_frame, subframe=prior_subframe)
        asset_objects = set(objects)
        generated = [obj for obj in scene.objects if obj not in asset_objects]
        for obj in generated:
            bpy.data.objects.remove(obj, do_unlink=True)
        bpy.data.scenes.remove(scene)


def pose_sheet(scene, anim, objects, outdir):
    angles = [("chime", 12/21, -16), ("step", 6/18, 13), ("knell", 8/31, -12)]
    actions = [(choose_action(kind),f,yaw) for kind,f,yaw in angles]
    if any(action is None for action,_,_ in actions):
        raise ValueError("The pose sheet requires Chime, Echo Step and Death Knell actions.")
    ffmpeg = shutil.which("ffmpeg")
    if not ffmpeg:
        raise RuntimeError("ffmpeg is required to assemble the three pose panels.")
    with tempfile.TemporaryDirectory(dir=outdir) as scratch:
        cmd = [ffmpeg, "-hide_banner", "-loglevel", "error", "-y"]
        for idx,(action,f,yaw) in enumerate(actions):
            set_pose(scene, anim, action, f)
            file = Path(scratch)/f"pose-{idx}.png"
            render_image(scene, file, 640, 792, bounds(objects), yaw, 1.16)
            cmd.extend(["-i", str(file)])
        cmd.extend(["-filter_complex","hstack=inputs=3","-frames:v","1","-update","1",str(outdir/POSES)])
        subprocess.run(cmd, check=True)


def motion(scene, anim, objects, outdir):
    actions = [choose_action(k) for k in ("idle","chime","step","knell")]
    if any(a is None for a in actions):
        raise ValueError("The motion preview requires Idle, Chime, Echo Step and Death Knell actions.")
    sampled = []
    for action in actions:
        for fraction in (0,.25,.5,.75,1):
            set_pose(scene, anim, action, fraction)
            sampled.extend(bounds(objects))
    anim.action = None
    track = anim.nla_tracks.new()
    track.name = "Studio | preview sequence"
    try:
        start = 1
        for action in actions:
            count = max(1,round(action.frame_range[1] - action.frame_range[0]))
            strip = track.strips.new(action.name,start,action)
            strip.frame_end = start + count
            strip.extrapolation = "NOTHING"
            start += count
        scene.frame_start, scene.frame_end = 1, start-1
        scene.frame_set(1)
        scene.render.fps = int(actions[0].get("fps",30))
        scene.render.resolution_x, scene.render.resolution_y = 960, 640
        camera_for(scene, sampled, -15, 1.12)
        scene.render.engine = "CYCLES"
        scene.cycles.samples = 8
        scene.render.image_settings.file_format = "FFMPEG"
        scene.render.ffmpeg.format = "MPEG4"
        scene.render.ffmpeg.codec = "H264"
        scene.render.ffmpeg.constant_rate_factor = "HIGH"
        scene.render.filepath = str(outdir/MOTION)
        bpy.ops.render.render(animation=True, scene=scene.name)
    finally:
        anim.nla_tracks.remove(track)


def setup(arm, outdir, mode="all"):
    if mode not in {"hero","sheet","motion","all"}:
        raise ValueError("mode must be hero, sheet, motion or all")
    outdir = Path(outdir).resolve()
    outdir.mkdir(parents=True, exist_ok=True)
    with studio(arm) as (scene,anim,objects):
        set_pose(scene, anim, choose_action("idle"), .26)
        points = bounds(objects)
        low, high = limits(points)
        # Place the dais under the rig's centre, independent of bell overhang.
        center = arm.matrix_world.translation.copy()
        stage_design(scene,center,low.z,high.z-low.z)
        if mode in {"all","hero"}:
            plant = bpy.data.actions.get("Undertone")
            if plant:
                # Her raised bell and three-quarter mask both read at this key.
                set_pose(scene,anim,plant,4/21)
            render_image(scene, outdir/HERO, 1560, 1000, bounds(objects), 18, 1.12)
        if mode in {"all","sheet"}:
            pose_sheet(scene,anim,objects,outdir)
        if mode in {"all","motion"}:
            motion(scene,anim,objects,outdir)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--out", required=True)
    parser.add_argument("--mode", choices=("hero","sheet","motion","all"), default="all")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    setup(find_armature(bpy.context.scene), args.out, args.mode)
