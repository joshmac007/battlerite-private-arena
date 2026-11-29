"""Original 30 fps, in-place character performances for Vesper's private rig."""
import json
import math

import bpy
from mathutils import Quaternion, Vector


BODY = ("Pelvis", "Spine", "Chest", "Head")
LEFT_ARM = ("UpperArm.L", "Forearm.L", "Hand.L")
RIGHT_ARM = ("UpperArm.R", "Forearm.R", "Hand.R")
LEFT_LEG = ("Thigh.L", "Shin.L", "Foot.L")
RIGHT_LEG = ("Thigh.R", "Shin.R", "Foot.R")
CAPE = ("Cape.L", "Cape.R")
JOINTS = BODY + LEFT_ARM + RIGHT_ARM + LEFT_LEG + RIGHT_LEG + CAPE + ("Bell",)


def r(pitch=0, spread=0, twist=0):
    """Anatomical degrees. Positive arm pitch reaches forward, positive spread opens."""
    return (pitch, spread, twist)


def arm(upper, elbow, wrist):
    return (upper, elbow, wrist)


def leg(thigh, knee, ankle):
    return (thigh, r(knee), r(ankle))


def torso(hips, spine, chest, head):
    return (hips, spine, chest, head)


GUARD = dict(zip(BODY, torso(r(0, 0, -4), r(3), r(0, 0, 9), r(-2, 0, -5))))
GUARD.update(zip(LEFT_ARM, arm(r(9, 14, 4), r(31, 0, -6), r(-5, 3))))
GUARD.update(zip(RIGHT_ARM, arm(r(14, 17, -6), r(42, 0, 9), r(-4, 3))))
GUARD.update(zip(LEFT_LEG, leg(r(7, 5), 11, 3)))
GUARD.update(zip(RIGHT_LEG, leg(r(2, 5), 7, 4)))
GUARD.update(zip(CAPE, (r(6), r(9))))
GUARD.update(Bell=r(3, -2), shift=(0, 0, -0.008), grip=0.0)


def pose(base=None, *, body=None, left=None, right=None, l_leg=None, r_leg=None,
         cape=None, bell=None, shift=None, grip=None):
    result = (GUARD if base is None else base).copy()
    for names, values in ((BODY, body), (LEFT_ARM, left), (RIGHT_ARM, right),
                          (LEFT_LEG, l_leg), (RIGHT_LEG, r_leg), (CAPE, cape)):
        if values is not None:
            result.update(zip(names, values))
    for name, value in (("Bell", bell), ("shift", shift), ("grip", grip)):
        if value is not None:
            result[name] = value
    return result


def performances():
    """Keys are frames from clip start. Cue times stay available on the Actions."""
    clips = {}

    def add(name, keys, **cues):
        clips[name] = (keys, cues)

    breath = pose(body=torso(r(0, 1, -4), r(1), r(-2, 0, 11), r(0, -1, -7)),
                  left=arm(r(11, 15, 4), r(33, 0, -6), r(-4, 3)),
                  right=arm(r(16, 18, -6), r(45, 1, 9), r(-6, 4)),
                  cape=(r(3, 1), r(5, -2)), bell=r(-2, 1), shift=(0.009, 0, 0))
    listen = pose(body=torso(r(1, -1, -3), r(4, -1), r(1, 0, 7), r(-4, 2, -13)),
                  right=arm(r(15, 15, -3), r(39, 0, 12), r(-2, 5)),
                  cape=(r(8, 2), r(11, -2)), bell=r(6), shift=(-0.007, 0, -0.01))
    add("Idle", [(0, GUARD), (20, breath), (38, listen), (54, breath), (72, GUARD)])

    def stride(left_contact, passing):
        ahead = leg(r(31, 3), 24, -9) if not passing else leg(r(-4, 3), 18, 16)
        behind = leg(r(-25, 5), 57, 6) if not passing else leg(r(38, 5), 83, -22)
        reach = arm(r(28, 9), r(53), r(-6))
        trail = arm(r(-26, 12), r(68), r(1))
        s = 1 if left_contact else -1
        return pose(body=torso(r(7, 2*s, 6*s), r(5), r(2, -2*s, -12*s), r(-8, 0, 6*s)),
                    left=trail if left_contact else reach, right=reach if left_contact else trail,
                    l_leg=ahead if left_contact else behind, r_leg=behind if left_contact else ahead,
                    cape=(r(20+7*s, 5), r(20-7*s, 5)), bell=r(-9*s, 5),
                    shift=(0.018*s, 0, 0.018 if passing else -0.035))
    run_start = stride(True, False)
    add("Run", [(0, run_start), (5.5, stride(True, True)), (11, stride(False, False)),
                (16.5, stride(False, True)), (22, run_start)], left_contact=0, right_contact=11)

    draw = pose(body=torso(r(-2, 0, -6), r(-2), r(-3, 1, -9), r(3, 0, 15)),
                left=arm(r(15, 18), r(38), r(5)), right=arm(r(25, 11), r(92, -8), r(14, -8)),
                bell=r(-19, -5), shift=(-0.017, 0.006, -0.023))
    strike = pose(body=torso(r(3, 0, -4), r(6), r(5, -2, 15), r(-5, 1, -11)),
                  left=arm(r(-9, 26), r(43), r(4)), right=arm(r(62, 10), r(14), r(-23, 8)),
                  cape=(r(4), r(17)), bell=r(34, 9), shift=(-0.009, -0.022, -0.021))
    add("Chime", [(0, GUARD), (5, draw), (10, pose(draw, bell=r(-28, -5))), (12, strike),
                  (15, pose(strike, bell=r(-12, 6))), (21, GUARD)], bolt_release=12)

    plant_up = pose(body=torso(r(-3), r(-9), r(-5, 0, -14), r(5, 0, 7)),
                    left=arm(r(-8, 44), r(24), r(-7)), right=arm(r(92, 9), r(62), r(7)),
                    bell=r(-16), cape=(r(7, 4), r(14, 3)), shift=(0, 0.014, 0.01))
    plant_down = pose(body=torso(r(12), r(19), r(10, 0, 17), r(-11, 0, -9)),
                      left=arm(r(-35, 53), r(20), r(3)), right=arm(r(14, 7), r(12), r(-16)),
                      l_leg=leg(r(31, 8), 47, 13), r_leg=leg(r(-4, 8), 19, 12),
                      cape=(r(34, 5), r(29, 3)), bell=r(17), shift=(0.021, -0.04, -0.072))
    add("Undertone", [(0, GUARD), (4, plant_up), (7.5, plant_down), (11, pose(plant_down, bell=r(-8))),
                      (21, GUARD)], plant=7.5)

    crouch = pose(body=torso(r(9), r(9), r(6, 0, -9), r(-12, 0, 7)),
                  left=arm(r(-20, 13), r(43), r(2)), right=arm(r(-27, 15), r(60), r(4)),
                  l_leg=leg(r(31, 6), 62, 23), r_leg=leg(r(19, 6), 45, 18),
                  cape=(r(10), r(13)), shift=(0, 0.022, -0.085))
    dash = pose(body=torso(r(14), r(12), r(10, 0, -8), r(-22, 0, 6)),
                left=arm(r(65, 7), r(16), r(-5)), right=arm(r(-38, 18), r(45), r(3)),
                l_leg=leg(r(46, 6), 72, -14), r_leg=leg(r(-32, 8), 28, 4),
                cape=(r(54, 6), r(67, 8)), bell=r(-31, 8), shift=(0, -0.04, 0.012))
    land = pose(crouch, left=arm(r(27, 42), r(23), r(4)), right=arm(r(27, 29), r(39), r(-8)),
                cape=(r(42, 6), r(33, 5)), shift=(0, -0.017, -0.07))
    add("Echo Step", [(0, GUARD), (2, crouch), (4, dash), (9, pose(dash, bell=r(-17))),
                      (12, land), (18, GUARD)], leave_echo=2, travel_end=12)

    reach_back = pose(body=torso(r(1, 3, 7), r(-6, 4, 7), r(-5, 2, 24), r(2, -4, 15)),
                      left=arm(r(-28, 47, -12), r(23), r(5)), right=arm(r(20, 11), r(73, -12), r(18)),
                      cape=(r(9, 12), r(17, -4)), shift=(0.021, 0.008, -0.02), bell=r(-14))
    pull = pose(body=torso(r(-2, -2, -3), r(-6), r(0, -4, -12), r(-5, 2, 9)),
                left=arm(r(28, 12), r(88, -13), r(-8)), right=arm(r(54, 7), r(39), r(-20)),
                bell=r(24, 9), cape=(r(15, -8), r(2, 8)), shift=(-0.018, 0.016, -0.018))
    add("Ring the Echo", [(0, GUARD), (5, reach_back), (10, pose(reach_back, bell=r(-25))),
                          (12, pull), (17, pose(pull, bell=r(-5))), (26, GUARD)], relay_release=12)

    heel = pose(body=torso(r(-8, -4, 6), r(-8), r(-6, 0, 16), r(12, 3, 11)),
                left=arm(r(-41, 39), r(22), r(7)), right=arm(r(74, 12), r(64), r(5)),
                l_leg=leg(r(-22, 4), 47, 8), r_leg=leg(r(39, 5), 59, -14),
                cape=(r(-21, 10), r(-29, 3)), bell=r(27, -10), shift=(0.019, 0.035, 0.02))
    add("Backbeat", [(0, GUARD), (3, pull), (5, heel), (10, pose(heel, bell=r(11))),
                     (13, pose(land, cape=(r(-16, 12), r(-11, 6)))), (20, GUARD)],
        return_begin=3, return_end=13)

    cross = pose(body=torso(r(2), r(5), r(0), r(-3)), left=arm(r(41,-4),r(71,-9),r(3)),
                 right=arm(r(36,-8),r(64,-14),r(8)), bell=r(-11))
    posts = pose(body=torso(r(0), r(-2), r(-5), r(0)),
                 left=arm(r(31, 60), r(10, 5), r(-13)), right=arm(r(29, 62), r(9, 4), r(-10)),
                 cape=(r(13, 13), r(15, 13)), bell=r(23, -22), shift=(0, -0.012, -0.029))
    add("Tollgate", [(0, GUARD), (4, cross), (8, posts), (12, pose(posts, bell=r(-5, 15))),
                     (22, GUARD)], place_posts=8)

    hush = pose(body=torso(r(-2, -2), r(-4, -2), r(-4, 0, 8), r(4, -3, -5)),
                left=arm(r(77, 10), r(13), r(-37)), right=arm(r(36, -7), r(84,-15), r(11)),
                cape=(r(6, 1), r(17, 6)), bell=r(-12), shift=(-0.015, 0.017, -0.014))
    add("Hush", [(0, GUARD), (2, cross), (4.5, hush), (13, pose(hush, bell=r(-2))),
                 (21, GUARD)], guard_opens=4.5)

    canticle_send = pose(body=torso(r(2, 0, -6), r(4), r(3, 0, 15), r(-6, 0, -8)),
                         left=arm(r(24, 31), r(33), r(0)), right=arm(r(68, 7), r(12), r(18, 9)),
                         bell=r(26), cape=(r(8, 1),r(14, 1)), shift=(-0.02,-0.025,-0.02))
    canticle_receive = pose(body=torso(r(-3, 0, -3), r(-3), r(-4, 0, -6), r(1, 0, 8)),
                            left=arm(r(56, 5), r(43), r(21)), right=arm(r(24, 13), r(71), r(8)),
                            bell=r(-12), shift=(0.018,0.013,-0.013))
    add("Canticle", [(0, GUARD), (2, draw), (6, canticle_send), (13, pose(canticle_send, bell=r(5))),
                     (22, canticle_receive), (32, GUARD)], send=6, catch_gesture=22)

    lash = pose(body=torso(r(4, 3, 8), r(7, 3, 11), r(4, 0, 17), r(-6, -1, -19)),
                left=arm(r(4, 35), r(43), r(8)), right=arm(r(49, -12, 13), r(29, -8), r(-31, 7)),
                l_leg=leg(r(15, 7), 24, 7), r_leg=leg(r(-7, 8), 13, 9),
                cape=(r(27, 11), r(14, -4)), bell=r(31, 20), shift=(0.032, -0.023, -0.033))
    coil = pose(draw, body=torso(r(-4, -3, -13),r(-3, -2, -8),r(0,0,-17),r(3,0,22)),
                right=arm(r(9, 46),r(90),r(13, 10)), bell=r(-28,-16))
    add("Discord", [(0, GUARD), (6, coil), (9, lash), (13, pose(lash, bell=r(-9,-13))),
                    (23, GUARD)], bolt_release=9)

    canopy = pose(body=torso(r(-1), r(-3), r(-6), r(3)),
                  left=arm(r(68, 47), r(33, -4), r(-25)),
                  right=arm(r(62, 53), r(35, -5), r(-20)),
                  cape=(r(8, 9),r(10, 10)), bell=r(-9,21), shift=(0, 0.005, -0.018))
    add("Sanctuary", [(0, GUARD), (2, cross), (4.5, canopy), (11, pose(canopy, bell=r(13, -5))),
                      (22, GUARD)], linked_guard=4.5)

    gather = pose(draw, body=torso(r(5), r(3), r(2), r(4)), grip=0.72,
                  right=arm(r(45, -17),r(75),r(1)), bell=r(-10), shift=(0,0.014,-0.042))
    raised = pose(body=torso(r(-3), r(-4), r(-5), r(-7)),
                  right=arm(r(124, -17),r(43),r(-2)), left=arm(r(110, -9),r(44),r(6)),
                  l_leg=leg(r(8, 8),12,3), r_leg=leg(r(6,8),10,3),
                  cape=(r(5, 6),r(7,5)), shift=(0,0.015,0.011), grip=1.0)
    knell = pose(body=torso(r(8),r(12),r(7),r(-12)),
                 right=arm(r(68,-12),r(18),r(-24)),left=arm(r(65,-7),r(21),r(-13)),
                 l_leg=leg(r(23,8),37,11),r_leg=leg(r(18,8),31,9),
                 cape=(r(32,7),r(36,6)),bell=r(37),shift=(0,-0.022,-0.056),grip=1.0)
    gather["grip_target"] = (-0.04, -0.20, -0.05)
    raised["grip_target"] = (-0.015, -0.20, 0.29)
    knell["grip_target"] = (-0.015, -0.34, -0.16)
    add("Death Knell", [(0, GUARD),(2,gather),(4,pose(raised,bell=r(19))),
                        (6,pose(raised,bell=r(-15))),(8,pose(raised,bell=r(24))),
                        (10,pose(raised,bell=r(-21))),(12,knell),
                        (18,pose(knell,bell=r(-11),grip=0.8)),(31,GUARD)],
        first_ring=4, second_ring=8, detonation=12)
    return clips


def anatomical_rotation(name, angles):
    pitch, spread, twist = map(math.radians, angles)
    side = -1 if name.endswith(".R") else 1
    if name.startswith(("UpperArm", "Forearm", "Hand", "Thigh", "Foot")):
        pitch = -pitch
    if name.endswith((".L", ".R")):
        spread = -side*spread
    return (Quaternion((0, 0, 1), twist) @ Quaternion((0, 1, 0), spread)
            @ Quaternion((1, 0, 0), pitch))


def arm_space_rotations(armature, rotations):
    world = {}
    for bone in armature.data.bones:
        chain = []
        parent = bone
        while parent is not None and parent.name not in world:
            chain.append(parent)
            parent = parent.parent
        for item in reversed(chain):
            rest = item.matrix_local
            if item.parent:
                rest = world[item.parent.name] @ item.parent.matrix_local.inverted() @ rest
            world[item.name] = rest @ rotations.get(item.name, Quaternion()).to_matrix().to_4x4()
    return world


def place_wrist(armature, rotations, side, handle, grip):
    """Two-link arm solve with an outward elbow pole in armature space."""
    matrices = arm_space_rotations(armature, rotations)
    upper_arm, forearm, hand = LEFT_ARM if side == "L" else RIGHT_ARM
    shoulder = matrices[upper_arm].translation
    elbow = matrices[forearm].translation
    wrist = matrices[hand].translation
    direction = handle-shoulder
    length = direction.length
    if length < 1e-6:
        return
    direction.normalize()
    upper = (elbow-shoulder).length
    lower = (wrist-elbow).length
    maximum = upper + lower - 1e-5
    minimum = abs(upper-lower) + 1e-5
    distance = min(maximum, max(minimum, length))
    target = shoulder + direction*distance
    pole = Vector((1 if side == "L" else -1, 0.1, -0.2))
    sideways = (pole - direction*pole.dot(direction)).normalized()
    along = (distance*distance + upper*upper - lower*lower)/(2*distance)
    height = math.sqrt(max(0, upper*upper - along*along))
    bent_elbow = shoulder + direction*along + sideways*height
    for name, end_bone, to in ((upper_arm,forearm,bent_elbow),(forearm,hand,target)):
        matrices = arm_space_rotations(armature, rotations)
        here = matrices[name]
        a = matrices[end_bone].translation - here.translation
        b = to - here.translation
        if a.length < 1e-6 or b.length < 1e-6:
            continue
        swing = a.rotation_difference(b)
        current_world = here.to_quaternion()
        relative = current_world.inverted() @ swing @ current_world
        rotations[name] = rotations[name] @ Quaternion().slerp(relative, grip)


def support_bell(armature, rotations, positions, scale):
    """Bring the instrument into reach and put the left wrist beside its handle."""
    grip = positions["grip"]
    if grip <= 0:
        return
    matrices = arm_space_rotations(armature, rotations)
    shoulders = (matrices["UpperArm.R"].translation + matrices["UpperArm.L"].translation)*0.5
    goal = shoulders + Vector(positions["grip_target"])*scale
    place_wrist(armature, rotations, "R", goal, grip)
    bell = arm_space_rotations(armature, rotations)["Bell"].translation
    place_wrist(armature, rotations, "L", bell + Vector((0.045*scale, 0, -0.025*scale)), grip)


def animate(armature):
    """Create named Actions and matching NLA tracks, returning {clip_name: Action}."""
    missing = [n for n in ("Root",)+JOINTS if n not in armature.pose.bones]
    if missing:
        raise ValueError("Missing animation bones: "+", ".join(missing))
    clips = performances()
    rest = {n: armature.data.bones[n].matrix_local.to_quaternion() for n in JOINTS}
    bones = armature.pose.bones
    height = (armature.data.bones["Head"].tail_local.z -
              min(armature.data.bones[n].tail_local.z for n in ("Foot.L","Foot.R")))
    scale = height / 1.75
    animation = armature.animation_data_create()
    scene = bpy.context.scene
    scene.render.fps = 30
    scene.render.fps_base = 1.0
    for track in list(animation.nla_tracks):
        if track.name in clips:
            animation.nla_tracks.remove(track)
    animation.action = None
    animation.use_nla = False
    actions = {}
    for clip, (keys, cues) in clips.items():
        action = bpy.data.actions.get(clip)
        if action is not None and action.get("vesper_motion") and action.users <= 1:
            bpy.data.actions.remove(action)
        elif action is not None:
            raise ValueError("An unrelated or shared action already uses the name "+clip)
        action = bpy.data.actions.new(clip)
        action.use_fake_user = True
        action["vesper_motion"] = True
        action["loop"] = clip in ("Idle","Run")
        action["fps"] = 30
        action["cue_frames"] = json.dumps(cues, sort_keys=True)
        for cue, frame in cues.items():
            marker = action.pose_markers.new(cue)
            marker.frame = math.floor(frame+0.5)
        animation.action = action
        prev = {}
        for frame, positions in keys:
            rotations = {n: rest[n].inverted() @ anatomical_rotation(n, positions[n]) @ rest[n]
                         for n in JOINTS}
            support_bell(armature, rotations, positions, scale)
            for n, q in rotations.items():
                if n in prev and prev[n].dot(q) < 0:
                    q.negate()
                prev[n] = q.copy()
                b = bones[n]
                b.rotation_mode = "QUATERNION"
                b.rotation_quaternion = q
                b.keyframe_insert("rotation_quaternion",frame=frame,group=n)
            hips = bones["Pelvis"]
            hips.location = rest["Pelvis"].inverted() @ (Vector(positions["shift"])*scale)
            hips.keyframe_insert("location",frame=frame,group="Pelvis")
        for curve in action.fcurves:
            for point in curve.keyframe_points:
                point.interpolation = "BEZIER"
                point.handle_left_type = point.handle_right_type = "AUTO_CLAMPED"
        actions[clip] = action
        animation.action = None
    for name, action in actions.items():
        track = animation.nla_tracks.new()
        track.name = name
        track.mute = name != "Idle"
        strip = track.strips.new(name, 0, action)
        strip.extrapolation = "NOTHING"
        strip.blend_type = "REPLACE"
    animation.use_nla = True
    scene.frame_start = 0
    scene.frame_end = int(actions["Idle"].frame_range[1])
    scene.frame_set(0)
    return actions
