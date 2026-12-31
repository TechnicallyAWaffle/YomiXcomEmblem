# The Fighter's keyed poses (run after fighter_tools.py, inside Blender). Each action is rebuilt from scratch.
# Frames at 30 fps. Directions in the character's frame: V(forward, right, up).
# Ability clips are named <ability id>.<phase>: Windup, Dash (optional), Strike (the hit and its recovery).
import bpy
from mathutils import Vector

def fresh(name, start, end):
    old = bpy.data.actions.get(name)
    if old: bpy.data.actions.remove(old)
    act = bpy.data.actions.new(name)
    act.use_fake_user = True
    act.use_frame_range = True
    act.frame_start, act.frame_end = start, end
    rig = bpy.data.objects[RIG]
    rig.animation_data.action = None
    for pb in rig.pose.bones:
        pb.rotation_euler = (0, 0, 0); pb.location = (0, 0, 0); pb.scale = (1, 1, 1)
    return name

def mirror(spec):
    """The same pose, left for right."""
    def mv(v): return Vector((-v.x, v.y, v.z))
    out = {}
    for k, val in spec.items():
        k2 = k[:-1] + ('R' if k.endswith('L') else 'L') if k.endswith(('.L', '.R')) else k
        if isinstance(val, tuple): out[k2] = (mv(val[0]), mv(val[1]))
        else:
            d = dict(val)
            for a in ('yaw', 'tilt'):
                if a in d: d[a] = -d[a]
            for a in ('off', 'dir', 'fwd', 'blade'):
                if a in d: d[a] = mv(d[a])
            out[k2] = d
    return out

def merge(base, **over):
    s = dict(base)
    for k, v in over.items(): s[k.replace('_', '.')] = v
    return s

def guard(drop=0.0, lean=8, yaw=25, f=0.0):
    """The boxer stance: orthodox, left foot and fist forward, turned a little to the right, knees bent."""
    return {
        'hips': {'off': V(f, 0, -0.08 - drop), 'yaw': yaw, 'lean': 4},
        'spine': {'yaw': 5, 'lean': lean},
        'head': {'yaw': -yaw - 5, 'lean': -lean - 2},
        'leg.L': (stance_foot('L', 0.17 + f, -0.04), V(1, -0.2, 0)),
        'leg.R': (stance_foot('R', -0.2 + f, 0.06), V(1, 0.3, 0)),
        'arm.L': (V(0.24, -0.08, -0.06 - drop * 0.5), V(0.2, -0.25, -1)),
        'arm.R': (V(0.16, 0.06, -0.08 - drop * 0.5), V(0.2, 0.3, -1)),
    }

def idle():
    n = fresh('Idle', 0, 60)
    for fr, d in ((0, 0.0), (15, 0.025), (30, 0.0), (45, 0.025), (60, 0.0)):
        key(n, fr, guard(drop=d))

# ---- run: full tilt, leaning in, arms pumping close to the body
def run_contact():   # right foot reaching forward, left pushing off behind; left arm forward
    return {
        'hips': {'off': V(0.04, 0, -0.08), 'yaw': -8, 'lean': 18},
        'spine': {'yaw': 14, 'lean': 20},
        'head': {'yaw': -6, 'lean': -24},
        'leg.R': (stance_foot('R', 0.36, 0, 0.02), V(1, 0, 0)),
        'leg.L': (stance_foot('L', -0.42, 0, 0.24), V(1, 0, 0)),
        'arm.L': (V(0.26, -0.12, -0.2), V(-0.3, 0, -1)),
        'arm.R': (V(-0.2, 0.15, -0.34), V(-1, 0, 0.1)),
    }
def run_pass():      # right foot under the body, left knee driving high
    return {
        'hips': {'off': V(0.04, 0, -0.02), 'yaw': 0, 'lean': 18},
        'spine': {'yaw': 0, 'lean': 20},
        'head': {'yaw': 0, 'lean': -24},
        'leg.R': (stance_foot('R', -0.08, 0, 0.0), V(1, 0, 0)),
        'leg.L': (stance_foot('L', 0.12, 0, 0.44), V(1, 0, 0)),
        'arm.L': (V(0.06, -0.12, -0.3), V(-0.6, 0, -1)),
        'arm.R': (V(0.02, 0.14, -0.3), V(-0.6, 0, -1)),
    }
def run():
    n = fresh('Run', 0, 16)
    for fr, p in ((0, run_contact()), (4, run_pass()), (8, mirror(run_contact())), (12, mirror(run_pass())), (16, run_contact())):
        key(n, fr, p)

# ---- block: forearms crossed in an X in front of the face, braced
def block_pose(drop):
    return merge(guard(drop=drop, lean=14, yaw=10),
                 head={'yaw': -12, 'lean': -4},
                 arm_L=(V(0.27, 0.09, -0.02), V(0.3, -1, -0.7)),
                 arm_R=(V(0.24, -0.1, -0.06), V(0.3, 1, -0.7)))
def block():
    n = fresh('Block', 0, 6)
    key(n, 0, guard())
    key(n, 3, block_pose(0.1))
    key(n, 6, block_pose(0.07))

# ---- dashes (0.2 s: 6 frames). Forward: lean in and spring off the back foot.
def dash_fwd_pose(air, arms=None):
    p = {
        'hips': {'off': V(0.08, 0, -0.06 + 0.08 * air), 'yaw': 5, 'lean': 22},
        'spine': {'yaw': 5, 'lean': 16},
        'head': {'yaw': -8, 'lean': -30},
        'leg.R': (stance_foot('R', -0.5 + 0.06 * air, 0, 0.12 + 0.18 * air), V(1, 0, 0)),
        'leg.L': (stance_foot('L', 0.26, 0, 0.3 + 0.12 * air), V(1, 0, 0)),
        'arm.L': (V(0.28, -0.1, -0.18), V(-0.2, -0.2, -1)),
        'arm.R': (V(-0.26, 0.12, -0.36), V(-1, 0.2, 0)),
    }
    if arms: p.update(arms)
    return p
def dash_forward():
    n = fresh('DashForward', 0, 6)
    key(n, 0, guard(drop=0.06, lean=18))
    key(n, 2, dash_fwd_pose(0.0))
    key(n, 6, dash_fwd_pose(1.0))

def dash_back():   # kick off the front foot, guard up
    n = fresh('DashBack', 0, 6)
    key(n, 0, guard(drop=0.06))
    for fr, air in ((2, 0.0), (6, 1.0)):
        key(n, fr, merge(guard(lean=-2, yaw=15),
            hips={'off': V(-0.08, 0, -0.08 + 0.1 * air), 'yaw': 15, 'lean': -6},
            leg_L=(stance_foot('L', 0.46 - 0.1 * air, -0.02, 0.0 + 0.16 * air), V(1, 0, 0)),
            leg_R=(stance_foot('R', -0.22, 0.04, 0.3 - 0.05 * air), V(1, 0, 0))))

def dash_side():   # to the character's right: kick off the left foot, leaning into it
    n = fresh('DashSide', 0, 6)
    key(n, 0, guard(drop=0.06))
    for fr, air in ((2, 0.0), (6, 1.0)):
        key(n, fr, merge(guard(yaw=15),
            hips={'off': V(0, 0.1, -0.08 + 0.1 * air), 'yaw': 15, 'lean': 6, 'tilt': 16},
            spine={'yaw': 5, 'lean': 8, 'tilt': 6},
            head={'yaw': -20, 'lean': -8, 'tilt': -14},
            leg_L=(stance_foot('L', 0.05, -0.5 + 0.12 * air, 0.0 + 0.2 * air), V(1, -0.3, 0)),
            leg_R=(stance_foot('R', -0.05, 0.28, 0.26), V(1, 0.3, 0))))

# ---- the placeholder for abilities without clips of their own: cock the right fist, then a straight right
def windup():
    n = fresh('Windup', 0, 15)
    key(n, 0, guard())
    key(n, 15, merge(guard(drop=0.04, yaw=40),
        hips={'off': V(-0.05, 0, -0.12), 'yaw': 40, 'lean': 2},
        arm_R=(V(-0.04, 0.12, -0.06), V(-0.3, 1, -0.6))))
def strike():
    n = fresh('Strike', 0, 12)
    punch = merge(guard(yaw=-10),
        hips={'off': V(0.1, 0, -0.12), 'yaw': -10, 'lean': 8},
        spine={'yaw': -10, 'lean': 10},
        head={'yaw': 20, 'lean': -12},
        arm_R=(V(0.58, -0.04, -0.06), V(0, 1, -0.4)))
    key(n, 0, merge(guard(drop=0.04, yaw=40), hips={'off': V(-0.05, 0, -0.12), 'yaw': 40, 'lean': 2},
                    arm_R=(V(-0.04, 0.12, -0.06), V(-0.3, 1, -0.6))))
    key(n, 3, punch)
    key(n, 6, punch)
    key(n, 12, guard())

# ---- Rend The Flesh (slash): a curved sword appears in the right hand, raised over the shoulder, cut down diagonally
SWORD_UP = {'hand.R': {'dir': V(-0.1, 0.25, 1), 'blade': V(-0.6, 0.45, 0.65)}}
def slash_raised():
    p = merge(guard(drop=0.04, yaw=40),
        hips={'off': V(-0.06, 0, -0.12), 'yaw': 40, 'lean': -2},
        spine={'yaw': 10, 'lean': -4},
        head={'yaw': -45, 'lean': 0},
        arm_R=(V(-0.02, 0.18, 0.22), V(0, 1, 0.1)),
        arm_L=(V(0.32, -0.16, -0.14), V(0, -1, -0.6)))
    p.update(SWORD_UP)
    return p
def slash_low():
    return merge(guard(yaw=-28),
        hips={'off': V(0.12, 0, -0.2), 'yaw': -28, 'lean': 16},
        spine={'yaw': -16, 'lean': 16},
        head={'yaw': 40, 'lean': -20},
        leg_L=(stance_foot('L', 0.36, -0.12), V(1, -0.3, 0)),
        leg_R=(stance_foot('R', -0.34, 0.12, 0.04), V(1, 0.3, 0)),
        arm_R=(V(0.36, -0.32, -0.56), V(0, 1, 0)),
        arm_L=(V(-0.1, -0.3, -0.3), V(-1, -0.3, -0.2)),
        hand_R={'dir': V(0.45, -0.55, -0.7), 'blade': V(0.25, -1, -0.35)})
def slash_windup():
    n = fresh('slash.Windup', 0, 10)
    key(n, 0, guard(), {'sword': 0.0})
    key(n, 3, merge(slash_raised(), hips={'off': V(-0.03, 0, -0.1), 'yaw': 30, 'lean': 0}), {'sword': 1.15})
    key(n, 6, slash_raised(), {'sword': 1.0})
    key(n, 10, slash_raised(), {'sword': 1.0})
def slash_strike():
    n = fresh('slash.Strike', 0, 18)
    mid = merge(guard(yaw=5),
        hips={'off': V(0.06, 0, -0.16), 'yaw': 5, 'lean': 10},
        spine={'yaw': 0, 'lean': 10},
        head={'yaw': -5, 'lean': -14},
        arm_R=(V(0.42, 0.02, -0.12), V(0, 1, -0.2)),
        hand_R={'dir': V(1, -0.1, 0.1), 'blade': V(0.35, -0.75, -0.55)})
    key(n, 0, slash_raised(), {'sword': 1.0})
    key(n, 2, mid, {'sword': 1.0})
    key(n, 4, slash_low(), {'sword': 1.0})
    key(n, 11, slash_low(), {'sword': 1.0})
    key(n, 14, merge(guard(drop=0.04)), {'sword': 0.9})
    key(n, 17, guard(), {'sword': 0.0})
    key(n, 18, guard(), {'sword': 0.0})

# ---- Phantom Strike: two daggers, a low crouch with arms crossed; the dash; an X cut down and out
DAGGERS = {'dagger.L': 1.0, 'dagger.R': 1.0}
def ps_crouch():
    return merge(guard(drop=0.14, lean=18, yaw=5),
        hips={'off': V(0.02, 0, -0.24), 'yaw': 5, 'lean': 22},
        head={'yaw': -5, 'lean': -34},
        leg_L=(stance_foot('L', 0.2, -0.06), V(1, -0.2, 0)),
        leg_R=(stance_foot('R', -0.28, 0.06, 0.02), V(1, 0.2, 0)),
        arm_R=(V(0.1, -0.2, -0.06), V(1, 0.2, -1)),
        arm_L=(V(0.14, 0.2, -0.03), V(1, -0.2, -1)),
        hand_R={'dir': V(1, -0.2, 0), 'blade': V(-0.4, -0.3, 0.85)},
        hand_L={'dir': V(1, 0.2, 0), 'blade': V(-0.4, 0.3, 0.85)})
CROSSED = lambda: {k: v for k, v in ps_crouch().items() if k in ('arm.L', 'arm.R', 'hand.L', 'hand.R')}
def ps_windup():
    n = fresh('phantom_strike.Windup', 0, 8)
    key(n, 0, guard(), {})
    key(n, 3, ps_crouch(), {'dagger.L': 1.15, 'dagger.R': 1.15})
    key(n, 5, ps_crouch(), DAGGERS)
    key(n, 8, ps_crouch(), DAGGERS)
def ps_dash():
    n = fresh('phantom_strike.Dash', 0, 6)
    key(n, 0, ps_crouch(), DAGGERS)
    key(n, 2, dash_fwd_pose(0.0, CROSSED()), DAGGERS)
    key(n, 6, dash_fwd_pose(1.0, CROSSED()), DAGGERS)
def ps_strike():
    n = fresh('phantom_strike.Strike', 0, 16)
    out = merge(guard(drop=0.12, lean=16, yaw=0),
        hips={'off': V(0.06, 0, -0.22), 'yaw': 0, 'lean': 16},
        head={'yaw': 0, 'lean': -26},
        leg_L=(stance_foot('L', 0.24, -0.1), V(1, -0.3, 0)),
        leg_R=(stance_foot('R', -0.26, 0.1, 0.02), V(1, 0.3, 0)),
        arm_R=(V(0.22, 0.42, -0.56), V(-0.3, 1, 0)),
        arm_L=(V(0.22, -0.42, -0.56), V(-0.3, -1, 0)),
        hand_R={'dir': V(1, 0, 0), 'blade': V(0.35, 0.85, -0.4)},
        hand_L={'dir': V(1, 0, 0), 'blade': V(0.35, -0.85, -0.4)})
    key(n, 0, dash_fwd_pose(1.0, CROSSED()), DAGGERS)
    key(n, 3, out, DAGGERS)
    key(n, 10, out, DAGGERS)
    key(n, 13, guard(drop=0.04), {'dagger.L': 0.9, 'dagger.R': 0.9})
    key(n, 15, guard(), {})
    key(n, 16, guard(), {})

# ---- abilities, by id. Windups are stretched to the ability's windup; strikes play at 30 fps.
def legs(p): return {k: p[k] for k in ('leg.L', 'leg.R')}
def two_hands(grip, aim, gap, hand):
    """Both hands on one haft (chest frame): the right wrist at 'grip', the weapon along 'aim', the left hand 'gap' further
    along it (negative: toward the butt). hand: which way the hands point."""
    a = aim.normalized()
    return {'arm.R': (grip, V(-0.2, 1, -0.3)), 'arm.L': (grip + a * gap, V(-0.2, -1, -0.3)),
            'hand.R': {'cdir': hand, 'cblade': a}, 'hand.L': {'cdir': hand, 'cblade': a}}

def plant(name):
    """Between keys the bones turn, not the feet, so a foot can swing through the ground: key the hips up by as much as the
    lower foot sinks, on each frame it does."""
    rig, body = bpy.data.objects[RIG], bpy.data.objects[BODY]
    act = bpy.data.actions[name]
    rig.animation_data.action = act
    if rig.animation_data.action_slot is None: rig.animation_data.action_slot = rig.animation_data.action_suitable_slots[0]
    feet = [(b, [v.co.copy() for v in body.data.vertices if v.groups[0].group == body.vertex_groups[b].index]) for b in ('foot.L', 'foot.R')]
    hips = rig.pose.bones['hips']
    up = rig.data.bones['hips'].matrix_local.to_3x3().inverted() @ Vector((0, 0, 1))
    raised = []
    for fr in range(int(act.frame_range[0]), int(act.frame_range[1]) + 1):
        bpy.context.scene.frame_set(fr)
        low = min((rig.pose.bones[b].matrix @ rig.data.bones[b].matrix_local.inverted() @ co).z for b, cos in feet for co in cos)
        if low < -0.005: raised.append((fr, hips.location - up * low))
    for fr, loc in raised:
        hips.location = loc
        hips.keyframe_insert('location', frame=fr)

# Praa's Truth: coiled low with the fist at the hip, then a rising body blow driven off the back foot.
def praa_coil(drop=0.0):
    return merge(guard(),
        hips={'off': V(-0.08, 0, -0.2 - drop), 'yaw': 45, 'lean': 10},
        spine={'yaw': 20, 'lean': 16 + drop * 60},
        head={'yaw': -62, 'lean': -20},
        leg_L=(stance_foot('L', 0.28, -0.08), V(1, -0.3, 0)),
        leg_R=(stance_foot('R', -0.3, 0.12), V(1, 0.6, 0)),
        arm_R=(V(-0.16, 0.26, -0.4), V(-1, 0.5, 0)),
        arm_L=(V(0.26, -0.02, -0.16), V(0, -1, -0.8)))
def praa_blow():
    return merge(guard(),
        hips={'off': V(0.18, 0, -0.12), 'yaw': -35, 'lean': -4},
        spine={'yaw': -22, 'lean': -6},
        head={'yaw': 52, 'lean': 4},
        leg_L=(stance_foot('L', 0.34, -0.08), V(1, -0.2, 0)),
        leg_R=(stance_foot('R', -0.24, 0.08, 0.1), V(1, 0.2, 0)),
        foot_R={'dir': V(0.5, 0, -0.87)},
        arm_R=(V(0.4, 0.2, 0.06), V(0.1, 0.5, -1)),
        hand_R={'dir': V(0.75, 0, 0.66)},
        arm_L=(V(-0.06, -0.26, -0.36), V(-1, -0.4, 0)))
def praas_truth():
    n = fresh('praas_truth.Windup', 0, 21)
    for fr, p in ((0, guard()), (11, praa_coil()), (18, praa_coil(0.05)), (21, praa_coil(0.06))): key(n, fr, p)
    n = fresh('praas_truth.Strike', 0, 18)
    for fr, p in ((0, praa_coil(0.06)), (3, praa_blow()), (9, praa_blow()), (18, guard())): key(n, fr, p)

# Swift Engagement: hand to the opposite hip, one flat cut; the sword is there only for the swing.
def draw_pose(turn, arm, blade, sweep=0.0):
    return merge(guard(),
        hips={'off': V(0.02 + 0.1 * sweep, 0, -0.18), 'yaw': turn, 'lean': 12},
        spine={'yaw': turn * 0.6, 'lean': 12},
        head={'yaw': -turn * 1.6, 'lean': -18},
        leg_L=(stance_foot('L', -0.26, -0.06), V(1, -0.3, 0)),
        leg_R=(stance_foot('R', 0.24 + 0.08 * sweep, 0.04), V(1, 0.2, 0)),
        arm_R=(arm, V(0.2, 1, -0.4)),
        arm_L=(V(0.02, -0.26, -0.42), V(-1, -0.6, 0)),
        hand_R={'dir': V(0.2, -0.2, -1) if sweep == 0 else V(0.6, 0.3, -0.7), 'blade': blade})
def sheathed(): return draw_pose(-28, V(0.2, -0.16, -0.4), V(-0.95, -0.3, -0.12))
def swift_engagement():
    n = fresh('swift_engagement.Windup', 0, 6)
    for fr, p in ((0, guard()), (4, sheathed()), (6, sheathed())): key(n, fr, p)
    n = fresh('swift_engagement.Strike', 0, 14)
    through = draw_pose(30, V(0.3, 0.42, -0.14), V(0.1, 1, 0.12), 1.0)
    key(n, 0, sheathed(), {'sword': 0.6})
    key(n, 1, draw_pose(-14, V(0.36, -0.06, -0.24), V(0.35, -1, 0), 0.4), {'sword': 1.0})
    key(n, 2, draw_pose(8, V(0.48, 0.16, -0.16), V(1, -0.1, 0), 0.8), {'sword': 1.0})
    key(n, 3, through, {'sword': 1.0})
    key(n, 7, through, {'sword': 1.0})
    key(n, 9, through, {'sword': 0.0})
    key(n, 14, guard(), {'sword': 0.0})

# A Thousand Cuts: one short cross-body cut; the second set of clips (used turn about in a run) is the other hand's.
def slice_back():
    return merge(guard(yaw=38),
        hips={'off': V(0, 0, -0.13), 'yaw': 38, 'lean': 8},
        head={'yaw': -42, 'lean': -12},
        arm_R=(V(0.06, 0.3, 0.02), V(-0.3, 1, -0.3)),
        arm_L=(V(0.24, -0.08, -0.14), V(0, -0.6, -1)),
        hand_R={'dir': V(0.1, 0.3, 1), 'blade': V(0.1, 0.75, 0.65)},
        hand_L={'dir': V(0.6, 0.3, 0.7), 'blade': V(0.5, 0.2, 0.8)})
def slice_through():
    return merge(guard(yaw=-14),
        hips={'off': V(0.1, 0, -0.15), 'yaw': -14, 'lean': 12},
        spine={'yaw': -18, 'lean': 12},
        head={'yaw': 28, 'lean': -20},
        arm_R=(V(0.34, -0.2, -0.3), V(0.1, 1, -0.2)),
        arm_L=(V(0.12, -0.24, -0.1), V(-0.3, -1, -0.5)),
        hand_R={'dir': V(0.7, -0.6, -0.4), 'blade': V(0.45, -0.85, -0.3)},
        hand_L={'dir': V(0.4, 0, 0.9), 'blade': V(-0.2, -0.5, 0.85)})
def rapid_slices():
    for suffix, side in (('', lambda p: p), ('2', lambda p: {**mirror(p), **legs(guard())})):
        n = fresh('rapid_slices.Windup' + suffix, 0, 3)
        if suffix: key(n, 0, slice_through(), DAGGERS)      # from the last cut
        else: key(n, 0, guard(), {})
        key(n, 2, side(slice_back()), {'dagger.L': 1.1, 'dagger.R': 1.1})
        key(n, 3, side(slice_back()), DAGGERS)
        n = fresh('rapid_slices.Strike' + suffix, 0, 14)
        key(n, 0, side(slice_back()), DAGGERS)
        key(n, 2, side(slice_through()), DAGGERS)
        key(n, 7, side(slice_through()), DAGGERS)
        key(n, 11, guard(), {'dagger.L': 0.8, 'dagger.R': 0.8})
        key(n, 13, guard(), {})
        key(n, 14, guard(), {})

# Axe: a deep crouch (it vanishes); hanging overhead with the axe behind its back; the slam, down on one knee.
def axe_crouch():
    return merge(guard(),
        hips={'off': V(-0.04, 0, -0.34), 'yaw': 10, 'lean': 26},
        spine={'yaw': 0, 'lean': 24},
        head={'yaw': -10, 'lean': -46},
        leg_L=(stance_foot('L', 0.12, -0.06), V(1, -0.4, 0)),
        leg_R=(stance_foot('R', -0.18, 0.06), V(1, 0.4, 0)),
        arm_R=(V(-0.3, 0.28, -0.36), V(-1, 0.4, 0.3)),
        arm_L=(V(-0.3, -0.28, -0.36), V(-1, -0.4, 0.3)))
def axe_hang(arch=0.0):
    p = merge(guard(),
        hips={'off': V(0, 0, 0.1), 'yaw': 0, 'lean': -4 - arch},
        spine={'yaw': 0, 'lean': -14 - arch},
        head={'yaw': 0, 'lean': 40 + arch},
        leg_L=(stance_foot('L', 0.02, -0.03, 0.42), V(1, -0.2, 0)),
        leg_R=(stance_foot('R', -0.34, 0.03, 0.36), V(1, 0.2, 0)),
        foot_L={'dir': V(0.5, 0, -0.87)}, foot_R={'dir': V(-0.3, 0, -0.95)})
    p.update(two_hands(V(0.02, 0.08, 0.36), V(-0.9, 0, 0.3), -0.22, V(-0.2, 0, 1)))
    return p
def axe_over():
    p = merge(axe_hang(), hips={'off': V(0.02, 0, 0.0), 'yaw': 0, 'lean': 14}, spine={'yaw': 0, 'lean': 14}, head={'yaw': 0, 'lean': -4},
              leg_L=(stance_foot('L', 0.2, -0.05, 0.16), V(1, -0.2, 0)), leg_R=(stance_foot('R', -0.3, 0.05, 0.16), V(1, 0.2, 0)))
    p.update(two_hands(V(0.28, 0.08, 0.26), V(0.45, 0, 0.9), -0.22, V(0.8, 0, 0.5)))
    return p
def axe_top():
    p = axe_over()
    p.update(hips={'off': V(0.01, 0, 0.06), 'yaw': 0, 'lean': 2}, spine={'yaw': 0, 'lean': -4}, head={'yaw': 0, 'lean': 18})
    p.update(two_hands(V(0.14, 0.08, 0.36), V(-0.35, 0, 0.95), -0.22, V(0.3, 0, 1)))
    return p
def axe_down():
    p = merge(axe_slam(), hips={'off': V(0.02, 0, -0.24), 'yaw': 0, 'lean': 20})
    p.update(two_hands(V(0.42, 0.07, 0.0), V(1, 0, 0.5), -0.2, V(0.9, 0, -0.4)))
    return p
def axe_slam():
    p = merge(guard(),
        hips={'off': V(0.0, 0, -0.44), 'yaw': 0, 'lean': 22},
        spine={'yaw': 0, 'lean': 26},
        head={'yaw': 0, 'lean': -30},
        leg_L=(stance_foot('L', 0.32, -0.06), V(1, -0.2, 0)),
        leg_R=(stance_foot('R', -0.42, 0.05, 0.06), V(1, 0.2, -0.3)),
        foot_R={'dir': V(-0.25, 0, -1)})
    p.update(two_hands(V(0.4, 0.06, -0.28), V(1, 0, 0.3), -0.2, V(0.3, 0, -1)))
    return p
AXE = {'axe': 1.0}
def axe():
    n = fresh('axe.Windup', 0, 12)
    for fr, p in ((0, guard()), (7, axe_crouch()), (12, axe_crouch())): key(n, fr, p)
    n = fresh('axe.Channel', 0, 6)
    key(n, 0, axe_hang(), {'axe': 0.3})
    key(n, 2, axe_hang(), {'axe': 1.15})
    key(n, 6, axe_hang(8), AXE)
    n = fresh('axe.Strike', 0, 26)
    key(n, 0, axe_hang(8), AXE)
    key(n, 1, axe_top(), AXE)
    key(n, 3, axe_over(), AXE)
    key(n, 4, axe_down(), AXE)
    key(n, 5, axe_slam(), AXE)      # it lands (fall_seconds, 0.15)
    key(n, 15, axe_slam(), AXE)
    key(n, 18, merge(axe_slam(), hips={'off': V(0, 0, -0.38), 'yaw': 5, 'lean': 18}), {'axe': 0.0})
    key(n, 26, guard(), {})

# Wrath: curled over and shaking, then flung open in a roar.
def wrath_curl(tilt=0.0, deep=0.0):
    return merge(guard(),
        hips={'off': V(-0.02, 0, -0.18 - 0.08 * deep), 'yaw': 0, 'lean': 16, 'tilt': tilt},
        spine={'yaw': tilt, 'lean': 30 + 8 * deep, 'tilt': tilt},
        head={'yaw': 0, 'lean': 22, 'tilt': -tilt},
        leg_L=(stance_foot('L', 0.06, -0.12), V(1, -0.4, 0)),
        leg_R=(stance_foot('R', -0.1, 0.12), V(1, 0.4, 0)),
        arm_L=(V(0.2, -0.1, -0.26), V(-0.2, -1, -0.5)),
        arm_R=(V(0.2, 0.1, -0.26), V(-0.2, 1, -0.5)))
def wrath_roar(tilt=0.0):
    return merge(guard(),
        hips={'off': V(0.04, 0, -0.12), 'yaw': 0, 'lean': -8},
        spine={'yaw': tilt, 'lean': -20, 'tilt': tilt},
        head={'yaw': 0, 'lean': -22, 'tilt': tilt},
        leg_L=(stance_foot('L', 0.1, -0.18), V(1, -0.4, 0)),
        leg_R=(stance_foot('R', -0.12, 0.18), V(1, 0.4, 0)),
        arm_L=(V(-0.1, -0.64, -0.26), V(-0.6, -0.2, -1)),
        arm_R=(V(-0.1, 0.64, -0.26), V(-0.6, 0.2, -1)))
def wrath():
    n = fresh('wrath.Windup', 0, 30)
    key(n, 0, guard())
    key(n, 9, wrath_curl())
    for i, fr in enumerate(range(12, 28, 2)): key(n, fr, wrath_curl((1.5 + 0.35 * i) * (1 if i % 2 else -1), i / 8.0))   # the shaking grows
    key(n, 30, wrath_curl(0, 1.2))
    n = fresh('wrath.Strike', 0, 26)
    key(n, 0, wrath_curl(0, 1.2))
    key(n, 4, wrath_roar())
    for i, fr in enumerate(range(6, 17, 2)): key(n, fr, wrath_roar(2 if i % 2 else -2))
    key(n, 26, guard())

# ---- poses in motion: a pose turned on the spot, and the poses between two poses
SWORD = {'sword': 1.0}

# Fatebreak: a hand held out as if around the target's fate, drawn back into a fist; a step in and one huge straight blow.
def fate_grip():
    return reaching(merge(guard(),
        hips={'off': V(0.02, 0, -0.08), 'yaw': -22, 'lean': 6},
        spine={'yaw': -14, 'lean': 4},
        head={'yaw': 34, 'lean': -6},
        arm_L=(V(0.06, -0.14, -0.36), V(-1, -0.4, -0.2)),
        hand_R={'dir': V(0.7, 0, 0.7)}), 'R', V(0.52, -0.04, 0.06), V(0, 1, -0.6))
def fate_drawn(more=0.0):
    return merge(guard(),
        hips={'off': V(-0.12 - 0.03 * more, 0, -0.17 - 0.03 * more), 'yaw': 52, 'lean': 2},
        spine={'yaw': 24, 'lean': 4},
        head={'yaw': -74, 'lean': -6},
        leg_L=(stance_foot('L', 0.24, -0.06), V(1, -0.3, 0)),
        leg_R=(stance_foot('R', -0.32, 0.12), V(1, 0.6, 0)),
        arm_R=(V(-0.2, 0.3, 0.0), V(-1, 0.6, 0.1)),
        arm_L=(V(0.34, 0.14, -0.06), V(0, -1, -0.5)))
def fate_blow():
    return reaching(merge(guard(),
        hips={'off': V(0.26, 0, -0.2), 'yaw': -38, 'lean': 14},
        spine={'yaw': -26, 'lean': 12},
        head={'yaw': 60, 'lean': -20},
        leg_L=(stance_foot('L', 0.52, -0.08), V(1, -0.2, 0)),
        leg_R=(stance_foot('R', -0.3, 0.1, 0.07), V(1, 0.2, 0)),
        foot_R={'dir': V(0.6, 0, -0.8)},
        arm_L=(V(-0.12, -0.3, -0.3), V(-1, -0.4, 0))), 'R', V(0.56, -0.12, -0.02), V(0.2, 1, -0.4))
def fatebreak():
    clip('fatebreak.Windup', 30, [(0, guard()), (7, fate_grip()), (14, fate_grip()), (23, fate_drawn()), (30, fate_drawn(1))])
    clip('fatebreak.Strike', 26, [(0, fate_drawn(1)), (1, tween(fate_drawn(1), fate_blow(), 0.3)), (2, tween(fate_drawn(1), fate_blow(), 0.7)), (3, fate_blow()), (15, fate_blow()), (26, guard())])

# Mindscorching Kinesion: clutching his head and jerked backward, then a wild overhead hammer blow; slumped after it.
def scorch_clutch(tilt=0.0):
    return merge(guard(),
        hips={'off': V(-0.08, 0, -0.1), 'yaw': 5, 'lean': -10, 'tilt': tilt},
        spine={'yaw': tilt, 'lean': -18, 'tilt': tilt},
        head={'yaw': 0, 'lean': -14, 'tilt': -2 * tilt},
        leg_L=(stance_foot('L', 0.14, -0.08), V(1, -0.3, 0)),
        leg_R=(stance_foot('R', -0.26, 0.1), V(1, 0.3, 0)),
        arm_L=(V(0.1, -0.2, 0.16), V(0.6, -1, 0.1)),
        arm_R=(V(0.1, 0.2, 0.16), V(0.6, 1, 0.1)),
        hand_L={'cdir': V(-0.2, 0.5, 0.8)}, hand_R={'cdir': V(-0.2, -0.5, 0.8)})
def scorch_over():
    return merge(guard(),
        hips={'off': V(0.06, 0, -0.08), 'yaw': 10, 'lean': 2},
        spine={'yaw': 12, 'lean': -8},
        head={'yaw': -20, 'lean': 0},
        arm_R=(V(0.08, 0.24, 0.42), V(0, 1, 0.3)),
        arm_L=(V(0.12, -0.34, -0.24), V(-0.4, -1, 0)),
        hand_R={'cdir': V(0.1, 0, 1)})
def scorch_smash():
    return merge(guard(),
        hips={'off': V(0.18, 0, -0.26), 'yaw': -20, 'lean': 30},
        spine={'yaw': -16, 'lean': 28},
        head={'yaw': 26, 'lean': -30},
        leg_L=(stance_foot('L', 0.4, -0.08), V(1, -0.3, 0)),
        leg_R=(stance_foot('R', -0.3, 0.1, 0.05), V(1, 0.3, 0)),
        arm_R=(V(0.42, 0.08, -0.24), V(0, 1, 0.2)),
        arm_L=(V(-0.24, -0.34, -0.2), V(-1, -0.6, 0.2)))
def scorch_slump():
    return merge(guard(),
        hips={'off': V(0.04, 0, -0.18), 'yaw': 0, 'lean': 22, 'tilt': 6},
        spine={'yaw': 0, 'lean': 26, 'tilt': 6},
        head={'yaw': 0, 'lean': 16, 'tilt': 8},
        arm_R=(V(0.16, 0.24, -0.54), V(-0.4, 0.4, -1)),
        arm_L=(V(0.16, -0.1, -0.34), V(-0.4, -1, -0.4)))
def mindscorch():
    clip('mindscorching_kinesion.Windup', 9, [(0, guard()), (3, scorch_clutch()), (6, scorch_clutch(2)), (9, scorch_clutch(-1))])
    clip('mindscorching_kinesion.Strike', 26, [(0, scorch_clutch(-1)), (1, scorch_over()), (3, scorch_smash()), (8, scorch_smash()),
                                              (13, scorch_slump()), (18, scorch_slump()), (26, guard())])

# Unleashed Impact (a charge): wide and low, the fist drawn far behind him, shaking harder as it builds; a long lunge.
def impact_charge(k=0.0, shake=0.0):
    return merge(guard(),
        hips={'off': V(-0.1, 0, -0.24 - 0.06 * k), 'yaw': 58 + 6 * k, 'lean': 8, 'tilt': shake},
        spine={'yaw': 26 + 6 * k, 'lean': 8 + 6 * k, 'tilt': shake},
        head={'yaw': -82 - 10 * k, 'lean': -10},
        leg_L=(stance_foot('L', 0.4, -0.1), V(1, -0.4, 0)),
        leg_R=(stance_foot('R', -0.4, 0.14), V(1, 0.8, 0)),
        arm_R=(V(-0.34, 0.32, -0.12), V(-0.6, 1, 0.3)),
        arm_L=(V(0.42, 0.02, -0.02), V(0, -1, -0.6)))
def impact_blow():
    return reaching(merge(guard(),
        hips={'off': V(0.3, 0, -0.32), 'yaw': -46, 'lean': 20},
        spine={'yaw': -26, 'lean': 14},
        head={'yaw': 66, 'lean': -26},
        leg_L=(stance_foot('L', 0.6, -0.08), V(1, -0.2, 0)),
        leg_R=(stance_foot('R', -0.42, 0.08, 0.07), V(1, 0.2, 0)),
        foot_R={'dir': V(0.6, 0, -0.8)},
        arm_L=(V(-0.26, -0.32, -0.12), V(-1, -0.4, 0.2))), 'R', V(0.56, -0.12, 0.02), V(0.2, 1, 0))
def unleashed_impact():
    n = 'unleashed_impact.Windup'
    clip(n, 45, [(0, guard()), (9, impact_charge())])
    for i, fr in enumerate(range(12, 45, 3)): key(n, fr, impact_charge(i / 10.0, (0.5 + 0.35 * i) * (1 if i % 2 else -1)))
    key(n, 45, impact_charge(1))
    clip('unleashed_impact.Strike', 24, [(0, impact_charge(1)), (1, tween(impact_charge(1), impact_blow(), 0.5)), (2, impact_blow()), (13, impact_blow()), (24, guard())])

# Ruin: short, ugly body shots; the second set (every other hit) is the other hand's.
def ruin_cocked():
    return merge(guard(),
        hips={'off': V(0.04, 0, -0.18), 'yaw': 36, 'lean': 16, 'tilt': 6},
        spine={'yaw': 14, 'lean': 16, 'tilt': 6},
        head={'yaw': -46, 'lean': -22},
        arm_R=(V(0.02, 0.26, -0.36), V(-1, 0.5, 0)),
        arm_L=(V(0.22, -0.08, -0.02), V(0.2, -0.6, -1)))
def ruin_shot():
    return merge(guard(),
        hips={'off': V(0.14, 0, -0.2), 'yaw': -18, 'lean': 18, 'tilt': -6},
        spine={'yaw': -18, 'lean': 16, 'tilt': -6},
        head={'yaw': 34, 'lean': -24},
        arm_R=(V(0.36, 0.04, -0.3), V(-0.2, 1, -0.2)),
        arm_L=(V(0.16, -0.12, -0.02), V(0.1, -0.8, -1)),
        hand_R={'cdir': V(0.9, -0.3, 0.3)})
def ruin():
    clip('ruin.Windup', 3, [(0, guard()), (3, ruin_cocked())])
    for suffix, side in (('', lambda p: p), ('2', lambda p: {**mirror(p), **legs(guard())})):
        clip('ruin.Strike' + suffix, 15, [(0, side(ruin_cocked())), (1, side(ruin_shot())), (4, side(ruin_shot())),
                                          (7, side(tween(ruin_shot(), guard(), 0.4))), (15, guard())])

# Lethal Prescience: the blade raised level beside his eye, dead still, then one straight thrust.
def prescience_aim():
    return merge(guard(),
        hips={'off': V(-0.1, 0, -0.14), 'yaw': 48, 'lean': 0},
        spine={'yaw': 14, 'lean': 0},
        head={'yaw': -60, 'lean': 0},
        leg_L=(stance_foot('L', 0.26, -0.02), V(1, -0.2, 0)),
        leg_R=(stance_foot('R', -0.28, 0.08), V(1, 0.6, 0)),
        arm_R=(V(-0.02, 0.2, 0.1), V(-0.6, 1, 0.1)),
        arm_L=(V(0.28, -0.3, 0.02), V(0, -1, -0.8)),
        hand_R={'dir': V(0.3, -0.4, 0.8), 'blade': V(1, -0.02, -0.04)})
def prescience_thrust():
    return reaching(merge(guard(),
        hips={'off': V(0.24, 0, -0.26), 'yaw': -40, 'lean': 14},
        spine={'yaw': -24, 'lean': 8},
        head={'yaw': 60, 'lean': -16},
        leg_L=(stance_foot('L', 0.52, -0.04), V(1, -0.2, 0)),
        leg_R=(stance_foot('R', -0.38, 0.06, 0.05), V(1, 0.2, 0)),
        foot_R={'dir': V(0.7, 0, -0.7)},
        arm_L=(V(-0.3, -0.36, -0.14), V(-0.6, -1, 0)),
        hand_R={'dir': V(0.4, 0, -0.9), 'blade': V(1, 0, 0)}), 'R', V(0.55, -0.12, 0.0), V(0.1, 1, -0.4))
def lethal_prescience():
    clip('lethal_prescience.Windup', 27, [(0, guard()), (5, tween(guard(), prescience_aim(), 0.6)), (8, prescience_aim(), {'sword': 1.15}),
                                         (11, prescience_aim(), SWORD), (27, prescience_aim(), SWORD)])
    clip('lethal_prescience.Strike', 18, [(0, prescience_aim(), SWORD), (1, tween(prescience_aim(), prescience_thrust(), 0.5), SWORD), (2, prescience_thrust(), SWORD), (9, prescience_thrust(), SWORD),
                                         (11, tween(prescience_thrust(), guard(), 0.3)), (18, guard())])

# Dance of Death: a sway back out of reach, a low spin to his left, and the cut as he comes around.
def dance_sway():
    return merge(guard(),
        hips={'off': V(-0.14, 0, -0.1), 'yaw': 30, 'lean': -14},
        spine={'yaw': 6, 'lean': -16},
        head={'yaw': -34, 'lean': 22},
        leg_L=(stance_foot('L', 0.16, -0.04), V(1, -0.2, 0)),
        leg_R=(stance_foot('R', -0.28, 0.1), V(1, 0.4, 0)),
        arm_L=(V(0.12, -0.3, -0.24), V(-0.2, -1, -0.4)),
        arm_R=(V(0.06, 0.3, -0.26), V(-0.2, 1, -0.4)))
def dance_low(reach):
    """Low, the sword trailing at arm's length out to his right (reach 0), or coming across in front (1)."""
    return merge(guard(),
        hips={'off': V(0.02, 0, -0.3), 'yaw': 10 - 30 * reach, 'lean': 16},
        spine={'yaw': 16 - 44 * reach, 'lean': 14},
        head={'yaw': -30 + 80 * reach, 'lean': -20},
        leg_L=(stance_foot('L', 0.2, -0.12), V(1, -0.4, 0)),
        leg_R=(stance_foot('R', -0.22, 0.14), V(1, 0.4, 0)),
        arm_R=(V(0.16 + 0.24 * reach, 0.56 - 0.3 * reach, -0.12), V(-0.3, 0.6, -1)),
        arm_L=(V(0.04, -0.4, -0.16), V(-0.6, -1, -0.3)),
        hand_R={'cdir': V(0.1, 0.6, -0.8), 'cblade': V(0.5 + 0.4 * reach, 0.85 - 0.6 * reach, 0.0)})
def evasive_strike():
    def spin(f):       # f: frames since the windup began; it lands at 14
        if f <= 5: return tween(guard(), dance_sway(), ease(f / 5.0))
        p = tween(dance_sway(), dance_low(0), min(1, (f - 5) / 4.0)) if f < 14 else dance_low(min(1, (f - 14) / 3.0))
        return turned(p, -360 * ease(min(1, (f - 5) / 12.0)))
    blade = lambda f: {'sword': max(0.0, min(1.0, (f - 7) / 3.0))}
    fresh('evasive_strike.Windup', 0, 14)
    motion('evasive_strike.Windup', 0, 14, spin, blade)
    n = fresh('evasive_strike.Strike', 0, 22)
    motion(n, 0, 3, lambda f: spin(f + 14), lambda f: SWORD)
    motion(n, 4, 22, lambda f: turned(tween(dance_low(1), guard(), ease(max(0, f - 9) / 13.0)), -360), lambda f: {'sword': max(0.0, min(1.0, (13 - f) / 3.0))})

# Measured Extension: a fencer's jab at full reach, each one the same as the last (both turns of a run are this clip).
def fence_guard():
    return merge(guard(),
        hips={'off': V(-0.02, 0, -0.16), 'yaw': -52, 'lean': 2},
        spine={'yaw': -14, 'lean': 0},
        head={'yaw': 64, 'lean': -2},
        leg_L=(stance_foot('L', -0.24, -0.06), V(0.6, -1, 0)),
        leg_R=(stance_foot('R', 0.2, 0.0), V(1, 0.1, 0)),
        arm_R=(V(0.14, 0.32, -0.14), V(-0.2, 0.5, -1)),
        arm_L=(V(-0.12, -0.36, 0.1), V(-0.6, -0.6, -0.5)),
        hand_R={'dir': V(0.6, 0, -0.6), 'blade': V(1, 0, 0.1)})
def fence_jab():
    return reaching(merge(guard(),
        hips={'off': V(0.2, 0, -0.26), 'yaw': -58, 'lean': 6},
        spine={'yaw': -18, 'lean': 4},
        head={'yaw': 74, 'lean': -8},
        leg_L=(stance_foot('L', -0.26, -0.06), V(0.6, -1, 0)),
        leg_R=(stance_foot('R', 0.48, 0.0), V(1, 0.1, 0)),
        arm_L=(V(-0.2, -0.42, -0.16), V(-0.6, -0.8, -0.2)),
        hand_R={'dir': V(0.6, 0, -0.7), 'blade': V(1, 0, 0)}), 'R', V(0.55, -0.02, 0.0), V(0, 0.3, -1))
def measured_extension():
    clip('measured_extension.Windup', 3, [(0, guard()), (2, fence_guard(), {'sword': 1.1}), (3, fence_guard(), SWORD)])
    for n in ('Strike', 'Strike2'):
        clip('measured_extension.' + n, 22, [(0, fence_guard(), SWORD), (2, fence_jab(), SWORD), (6, fence_jab(), SWORD),
                                             (11, fence_guard(), SWORD), (14, fence_guard(), SWORD), (16, tween(fence_guard(), guard(), 0.3)), (22, guard())])

# Certainty: an executioner's sword, half again its size, held high in both hands; it drops straight down and he kneels over it.
GREATSWORD = {'sword': 1.55}
def certainty_high(sway=0.0):
    p = merge(guard(),
        hips={'off': V(-0.02, 0, -0.04), 'yaw': 0, 'lean': -4 - sway},
        spine={'yaw': 0, 'lean': -8 - sway},
        head={'yaw': 0, 'lean': 10 + sway},
        leg_L=(stance_foot('L', 0.16, -0.06), V(1, -0.2, 0)),
        leg_R=(stance_foot('R', -0.2, 0.06), V(1, 0.3, 0)))
    p.update(two_hands(V(0.14, 0.06, 0.4), V(-0.25, 0, 1), -0.13, V(0.5, 0, 0.8)))
    return p
def certainty_mid():
    p = merge(axe_down())
    p.update(two_hands(V(0.44, 0.06, 0.04), V(1, 0, 0.3), -0.13, V(0.7, 0, -0.6)))
    return p
def certainty_down(rest=0.0):
    p = merge(axe_slam(), spine={'yaw': 0, 'lean': 20 + 8 * rest}, head={'yaw': 0, 'lean': -20 + 34 * rest})
    p.update(two_hands(V(0.36, 0.06, -0.3), V(1, 0, 0.62), -0.13, V(0.4, 0, -1)))
    return p
def final_cut():
    clip('final_cut.Windup', 15, [(0, guard()), (5, certainty_high(), {'sword': 0.4}), (8, certainty_high(), {'sword': 1.7}),
                                 (10, certainty_high(), GREATSWORD), (15, certainty_high(5), GREATSWORD)])
    clip('final_cut.Strike', 32, [(0, certainty_high(5), GREATSWORD), (2, certainty_mid(), GREATSWORD), (3, certainty_down(), GREATSWORD),
                                 (10, certainty_down(), GREATSWORD), (15, certainty_down(1), GREATSWORD), (21, certainty_down(1), GREATSWORD),
                                 (24, certainty_down(0.6)), (32, guard())])

# A Million Cuts: a dash with the daggers trailing, cuts from either side as he blinks about, and it ends with his back turned.
def million_low():
    return merge(guard(),
        hips={'off': V(0.04, 0, -0.26), 'yaw': 0, 'lean': 28},
        spine={'yaw': 0, 'lean': 20},
        head={'yaw': 0, 'lean': -44},
        leg_L=(stance_foot('L', 0.22, -0.06), V(1, -0.2, 0)),
        leg_R=(stance_foot('R', -0.32, 0.06, 0.02), V(1, 0.2, 0)),
        **million_trail())
def million_trail():
    return dict(arm_L=(V(-0.36, -0.3, -0.22), V(-0.6, -1, 0.3)), arm_R=(V(-0.36, 0.3, -0.22), V(-0.6, 1, 0.3)),
                hand_L={'dir': V(-1, -0.2, 0), 'blade': V(-0.5, -0.8, 0.2)}, hand_R={'dir': V(-1, 0.2, 0), 'blade': V(-0.5, 0.8, 0.2)})
def million_rise():       # the left hand's: from low on his left, up across
    return merge(guard(),
        hips={'off': V(0.1, 0, -0.1), 'yaw': 20, 'lean': 4},
        spine={'yaw': 18, 'lean': -4},
        head={'yaw': -36, 'lean': -4},
        arm_L=(V(0.38, 0.1, 0.18), V(0.2, -1, 0)),
        arm_R=(V(0.0, 0.28, -0.32), V(-0.8, 0.6, 0)),
        hand_L={'dir': V(0.4, 0.4, 0.8), 'blade': V(0.4, 0.8, 0.5)},
        hand_R={'dir': V(0.2, 0.2, -1), 'blade': V(0.5, 0.8, 0)})
def million_under():
    return merge(guard(),
        hips={'off': V(0.02, 0, -0.18), 'yaw': -26, 'lean': 14},
        spine={'yaw': -14, 'lean': 12},
        head={'yaw': 38, 'lean': -20},
        arm_L=(V(0.12, -0.36, -0.4), V(-0.8, -0.8, 0)),
        arm_R=(V(0.2, 0.06, -0.06), V(0, 1, -0.5)),
        hand_L={'dir': V(0.4, -0.4, -0.8), 'blade': V(0.7, -0.6, -0.3)},
        hand_R={'dir': V(0.5, 0, 0.8), 'blade': V(0.4, -0.2, 0.8)})
def million_done():
    return merge(guard(),
        hips={'off': V(0, 0, -0.16), 'yaw': 0, 'lean': 14},
        spine={'yaw': 0, 'lean': 10},
        head={'yaw': 0, 'lean': 4},
        leg_L=(stance_foot('L', 0.18, -0.08), V(1, -0.3, 0)),
        leg_R=(stance_foot('R', -0.2, 0.08), V(1, 0.3, 0)),
        arm_L=(V(0.04, -0.52, -0.3), V(-0.4, -0.4, -1)), arm_R=(V(0.04, 0.52, -0.3), V(-0.4, 0.4, -1)),
        hand_L={'dir': V(0.2, -0.7, -0.7), 'blade': V(0.5, -0.8, -0.1)}, hand_R={'dir': V(0.2, 0.7, -0.7), 'blade': V(0.5, 0.8, -0.1)})
def a_million_cuts():
    trail = {k.replace('_', '.'): v for k, v in million_trail().items()}
    clip('a_million_cuts.Windup', 6, [(0, guard()), (3, million_low(), {'dagger.L': 1.15, 'dagger.R': 1.15}), (6, million_low(), DAGGERS)])
    clip('a_million_cuts.Dash', 6, [(0, million_low(), DAGGERS), (2, dash_fwd_pose(0.0, trail), DAGGERS), (6, dash_fwd_pose(1.0, trail), DAGGERS)])
    for suffix, back, through, way in (('', slice_back(), slice_through(), -1), ('2', million_under(), million_rise(), 1)):
        # a cut every 3.6 frames: only the last one's clip gets as far as the turn away
        n = fresh('a_million_cuts.Strike' + suffix, 0, 40)
        for fr, p in ((0, back), (1, tween(back, through, 0.6)), (2, through), (5, through)): key(n, fr, p, DAGGERS)
        motion(n, 6, 40, lambda f: turned(tween(through, million_done(), ease((f - 5) / 7.0)) if f <= 12 else tween(million_done(), guard(), ease(max(0, f - 29) / 11.0)),
                                          way * 165 * (ease(min(1, (f - 5) / 7.0)) - ease(max(0, f - 28) / 12.0))),
               lambda f: DAGGERS if f <= 28 else {k: max(0.0, (32 - f) / 4.0) for k in DAGGERS})

# Mesmerize: his guard dropped, arms loose, head tilted: come on, then. Held swaying as long as the stance lasts.
def mesmer_open(sway=0.0):
    return merge(guard(),
        hips={'off': V(0, 0.02 * sway, -0.03), 'yaw': 12, 'lean': -4, 'tilt': 2 * sway},
        spine={'yaw': 0, 'lean': -4, 'tilt': 3 * sway},
        head={'yaw': -10, 'lean': -8, 'tilt': 18 + 4 * sway},
        leg_L=(stance_foot('L', 0.1, -0.05), V(1, -0.2, 0)),
        leg_R=(stance_foot('R', -0.12, 0.08), V(1, 0.4, 0)),
        arm_L=(V(0.12, -0.46, -0.44), V(-0.6, -0.5, -0.4)),
        arm_R=(V(0.12, 0.46, -0.44), V(-0.6, 0.5, -0.4)),
        hand_L={'dir': V(0.5, -0.7, -0.4)}, hand_R={'dir': V(0.5, 0.7, -0.4)})
def mesmerize():
    clip('mesmerize.Windup', 3, [(0, guard()), (3, tween(guard(), mesmer_open(), 0.7))])
    clip('mesmerize.Strike', 45, [(0, tween(guard(), mesmer_open(), 0.7)), (4, mesmer_open()), (16, mesmer_open(0.3)), (37, mesmer_open(-0.3)), (45, guard())])

# Mesmer Strike: its counter's cuts, flicked with the blades held reversed, the body barely moving.
def flick_ready():
    return merge(guard(yaw=12),
        arm_R=(V(0.18, -0.12, 0.04), V(0.3, 1, -0.4)),
        arm_L=(V(0.18, 0.02, -0.16), V(0.3, -1, -0.4)),
        hand_R={'cdir': V(0.5, -0.8, 0.2), 'cblade': V(-0.4, -0.3, -0.9)},
        hand_L={'cdir': V(0.5, 0.8, 0.2), 'cblade': V(-0.4, 0.3, -0.9)})
def flick_cut():
    return merge(flick_ready(),
        hips={'off': V(0.03, 0, -0.09), 'yaw': 18, 'lean': 6},
        arm_R=(V(0.42, 0.3, 0.02), V(0, 1, -0.5)),
        hand_R={'cdir': V(0.8, 0.6, 0.1), 'cblade': V(0.5, -0.7, -0.5)})
def mesmer_strike():
    for suffix, side in (('', lambda p: p), ('2', lambda p: {**mirror(p), **legs(guard())})):
        clip('mesmer_strike.Windup' + suffix, 3, [(0, mirror(side(flick_cut())) if suffix else guard(), DAGGERS if suffix else {}), (2, side(flick_ready()), DAGGERS), (3, side(flick_ready()), DAGGERS)])
        clip('mesmer_strike.Strike' + suffix, 13, [(0, side(flick_ready()), DAGGERS), (1, side(flick_cut()), DAGGERS), (6, side(flick_cut()), DAGGERS),
                                                   (9, tween(side(flick_cut()), guard(), 0.6), {'dagger.L': 0.8, 'dagger.R': 0.8}), (11, guard()), (13, guard())])

# Polystep: he drifts up off the floor, arms loose at his sides, then tips forward all at once; he arrives tipped and settles.
def poly_float(up=1.0):
    return merge(guard(),
        hips={'off': V(0, 0, -0.03 + 0.2 * up), 'yaw': 0, 'lean': -3},
        spine={'yaw': 0, 'lean': -5},
        head={'yaw': 0, 'lean': 6},
        leg_L=(stance_foot('L', 0.02, -0.02, 0.18 * up), V(1, -0.1, 0)),
        leg_R=(stance_foot('R', -0.08, 0.02, 0.21 * up), V(1, 0.1, 0)),
        foot_L={'dir': V(0.95 - 0.4 * up, 0, -0.32 - 0.5 * up)}, foot_R={'dir': V(0.95 - 0.5 * up, 0, -0.32 - 0.55 * up)},
        arm_L=(V(0.04, -0.38, -0.54), V(-1, -0.4, -0.2)),
        arm_R=(V(0.04, 0.38, -0.54), V(-1, 0.4, -0.2)))
def poly_tip():
    return merge(guard(),
        hips={'off': V(0.12, 0, 0.14), 'yaw': 0, 'lean': 42},
        spine={'yaw': 0, 'lean': 10},
        head={'yaw': 0, 'lean': -34},
        leg_L=(stance_foot('L', -0.4, -0.02, 0.24), V(1, -0.1, -0.4)),
        leg_R=(stance_foot('R', -0.5, 0.02, 0.32), V(1, 0.1, -0.4)),
        foot_L={'dir': V(0.2, 0, -1)}, foot_R={'dir': V(0.1, 0, -1)},
        arm_L=(V(-0.22, -0.36, -0.46), V(-1, -0.5, 0.2)),
        arm_R=(V(-0.22, 0.36, -0.46), V(-1, 0.5, 0.2)))
def polystep():
    clip('fighter_polystep.Windup', 15, [(0, guard()), (3, poly_float(0.1)), (9, poly_float()), (12, poly_float(1.1)), (15, poly_tip())])
    clip('fighter_polystep.Strike', 16, [(0, poly_tip()), (2, poly_tip()), (7, poly_float(0.35)), (10, poly_float(0)), (16, guard())])

# The Endless Hunt: sunk low with the shoulders drawn back, wound tighter and tighter; the moment it lands, a huge lunge.
def hunt_coil(k=0.0):
    return merge(guard(),
        hips={'off': V(-0.16 - 0.06 * k, 0, -0.36 - 0.06 * k), 'yaw': 0, 'lean': 34 + 4 * k},
        spine={'yaw': 0, 'lean': 2 - 8 * k},
        head={'yaw': 0, 'lean': -34},
        leg_L=(stance_foot('L', 0.16, -0.1), V(1, -0.5, 0)),
        leg_R=(stance_foot('R', -0.38, 0.1, 0.05), V(1, 0.5, 0)),
        foot_R={'dir': V(0.6, 0, -0.8)},
        arm_L=(V(-0.36 - 0.06 * k, -0.34, -0.26 + 0.04 * k), V(-0.6, -1, 0.5)),
        arm_R=(V(-0.36 - 0.06 * k, 0.34, -0.26 + 0.04 * k), V(-0.6, 1, 0.5)))
def hunt_lunge():
    p = merge(guard(),
        hips={'off': V(0.34, 0, -0.36), 'yaw': -20, 'lean': 34},
        spine={'yaw': -16, 'lean': 14},
        head={'yaw': 34, 'lean': -42},
        leg_L=(stance_foot('L', 0.68, -0.08), V(1, -0.2, 0)),
        leg_R=(stance_foot('R', -0.5, 0.08, 0.08), V(1, 0.2, 0)),
        foot_R={'dir': V(0.5, 0, -0.87)},
        arm_L=(V(-0.3, -0.36, -0.14), V(-0.8, -1, 0.2)))
    return reaching(p, 'R', V(0.54, -0.06, 0.0), V(0, 1, -0.2))
def the_endless_hunt():
    clip('the_endless_hunt.Windup', 38, [(0, guard()), (12, hunt_coil()), (30, hunt_coil(0.8)), (38, hunt_coil(1))])
    clip('the_endless_hunt.Strike', 22, [(0, hunt_coil(1)), (1, tween(hunt_coil(1), hunt_lunge(), 0.55)), (3, hunt_lunge()), (11, hunt_lunge()), (22, guard())])

# You.: an arm straight out at the target, held; then the fist clenched and yanked back to his chest.
def you_point():
    return reaching(merge(guard(),
        hips={'off': V(0.02, 0, -0.03), 'yaw': -34, 'lean': 0},
        spine={'yaw': -16, 'lean': 0},
        head={'yaw': 50, 'lean': 6},
        leg_L=(stance_foot('L', -0.12, -0.06), V(1, -0.5, 0)),
        leg_R=(stance_foot('R', 0.14, 0.02), V(1, 0.1, 0)),
        arm_L=(V(0.02, -0.12, -0.52), V(-1, -0.3, 0))), 'R', V(0.56, -0.06, 0.05), V(0, 0.6, -1))
def you_yank():
    return merge(guard(),
        hips={'off': V(-0.16, 0, -0.18), 'yaw': 34, 'lean': -8},
        spine={'yaw': 22, 'lean': -4},
        head={'yaw': -54, 'lean': 4},
        leg_L=(stance_foot('L', 0.2, -0.08), V(1, -0.3, 0)),
        leg_R=(stance_foot('R', -0.3, 0.1), V(1, 0.6, 0)),
        arm_R=(V(0.16, 0.12, -0.18), V(-0.8, 1, -0.2)),
        arm_L=(V(0.28, -0.2, -0.2), V(0, -1, -0.5)),
        hand_R={'cdir': V(0.2, -0.6, 0.8)})
def you():
    clip('you.Windup', 21, [(0, guard()), (6, you_point()), (21, you_point())])
    clip('you.Strike', 20, [(0, you_point()), (2, tween(you_point(), you_yank(), 0.4)), (4, you_yank()), (10, you_yank()), (20, guard())])

# Trance: he straightens, his arms sink, his head tips back; utterly still.
def trance_still(k=1.0):
    return merge(guard(),
        hips={'off': V(0, 0, -0.01), 'yaw': 0, 'lean': -2},
        spine={'yaw': 0, 'lean': -4 * k},
        head={'yaw': 0, 'lean': -24 * k},
        leg_L=(stance_foot('L', 0.0, -0.02), V(1, -0.1, 0)),
        leg_R=(stance_foot('R', 0.0, 0.02), V(1, 0.1, 0)),
        arm_L=(V(0.03, -0.33, -0.56), V(-1, -0.3, -0.2)),
        arm_R=(V(0.03, 0.33, -0.56), V(-1, 0.3, -0.2)))
def battle_trance():
    clip('battle_trance.Windup', 30, [(0, guard()), (14, trance_still(0.3)), (24, trance_still()), (30, trance_still())])
    clip('battle_trance.Strike', 24, [(0, trance_still()), (6, trance_still()), (12, trance_still(0)), (24, guard())])

# Etching of Voracity: doubled over his stomach, two convulsions, then he forces himself upright.
def voracity_grip(k=0.0, tilt=0.0):
    return merge(guard(),
        hips={'off': V(-0.06, 0, -0.14 - 0.1 * k), 'yaw': 0, 'lean': 20 + 6 * k, 'tilt': tilt},
        spine={'yaw': tilt, 'lean': 30 + 14 * k, 'tilt': tilt},
        head={'yaw': 0, 'lean': 10 + 10 * k},
        leg_L=(stance_foot('L', 0.1, 0.0), V(1, 0.2, 0)),
        leg_R=(stance_foot('R', -0.14, 0.02), V(1, -0.1, 0)),
        arm_L=(V(0.17, 0.06, -0.4), V(-0.4, -1, -0.1)),
        arm_R=(V(0.18, -0.06, -0.34), V(-0.4, 1, -0.1)))
def voracity_upright():
    return merge(guard(),
        hips={'off': V(0.02, 0, -0.06), 'yaw': 0, 'lean': -6},
        spine={'yaw': 0, 'lean': -12},
        head={'yaw': 0, 'lean': -4},
        arm_L=(V(0.0, -0.4, -0.44), V(-0.6, -0.6, -0.4)),
        arm_R=(V(0.0, 0.4, -0.44), V(-0.6, 0.6, -0.4)))
def etching_of_voracity():
    clip('etching_of_voracity.Windup', 9, [(0, guard()), (6, voracity_grip()), (9, voracity_grip(0.2))])
    clip('etching_of_voracity.Strike', 24, [(0, voracity_grip(0.2)), (3, voracity_grip(0.5, 1.5)), (6, voracity_grip(0.25)), (8, voracity_grip(0.5, -1.5)),
                                           (11, voracity_grip(0.25)), (15, voracity_upright()), (18, voracity_upright()), (24, guard())])

def grounded(clips, *phases, of=None):
    """An ability's clips, then plant() for each of its 'phases'. of: the ability's id, where the function isn't named for it."""
    def make():
        clips()
        for p in phases: plant((of or clips.__name__) + '.' + p)
    return make

BOTH = ('Windup', 'Strike')
ABILITIES = [
    grounded(praas_truth, *BOTH), grounded(swift_engagement, *BOTH), grounded(wrath, *BOTH), grounded(axe, *BOTH),
    grounded(rapid_slices, 'Windup', 'Strike', 'Windup2', 'Strike2'),
    grounded(fatebreak, *BOTH), grounded(mindscorch, *BOTH, of='mindscorching_kinesion'), grounded(unleashed_impact, *BOTH),
    grounded(ruin, 'Windup', 'Strike', 'Strike2'),
    grounded(lethal_prescience, *BOTH), grounded(evasive_strike, *BOTH), grounded(final_cut, *BOTH),
    grounded(measured_extension, 'Windup', 'Strike', 'Strike2'),
    grounded(a_million_cuts, 'Windup', 'Strike', 'Strike2'),
    grounded(mesmerize, *BOTH), grounded(mesmer_strike, 'Windup', 'Strike', 'Windup2', 'Strike2'),
    grounded(polystep, *BOTH, of='fighter_polystep'), grounded(the_endless_hunt, *BOTH), grounded(you, *BOTH),
    grounded(battle_trance, *BOTH), grounded(etching_of_voracity, *BOTH),
]

# ---- reactions
def hit_light():
    n = fresh('HitLight', 0, 8)
    key(n, 0, guard())
    key(n, 2, merge(guard(lean=-6, yaw=30), hips={'off': V(-0.06, 0, -0.08), 'yaw': 30, 'lean': -6}, head={'yaw': -30, 'lean': -18}))
    key(n, 8, guard())
def hit_heavy():
    n = fresh('HitHeavy', 0, 14)
    key(n, 0, guard())
    recoil = merge(guard(lean=-16, yaw=35),
        hips={'off': V(-0.14, 0, -0.06), 'yaw': 35, 'lean': -12},
        head={'yaw': -20, 'lean': -22},
        arm_L=(V(0.0, -0.36, -0.28), V(-0.3, -1, -0.3)),
        arm_R=(V(-0.06, 0.36, -0.3), V(-0.3, 1, -0.3)))
    key(n, 3, recoil)
    key(n, 8, merge(guard(drop=0.06, lean=10), hips={'off': V(-0.08, 0, -0.14), 'yaw': 25, 'lean': 8}))
    key(n, 14, guard())
def interrupted():
    n = fresh('Interrupted', 0, 10)
    key(n, 0, guard())
    key(n, 3, merge(guard(lean=-4), hips={'off': V(-0.04, 0.05, -0.08), 'yaw': 25, 'lean': -4, 'tilt': 12},
                    arm_L=(V(0.12, -0.3, -0.35), V(0, -1, -0.5)), arm_R=(V(0.06, 0.3, -0.36), V(0, 1, -0.5))))
    key(n, 6, merge(guard(), hips={'off': V(0, -0.04, -0.08), 'yaw': 25, 'lean': 2, 'tilt': -8}))
    key(n, 10, guard())
def stun_pose(tilt):
    return merge(guard(drop=0.08, lean=24, yaw=15),
        hips={'off': V(0, 0, -0.16), 'yaw': 15, 'lean': 14, 'tilt': tilt},
        head={'yaw': -10, 'lean': 24},
        arm_L=(V(0.06, -0.08, -0.5), V(-0.2, -0.3, -1)),
        arm_R=(V(0.02, 0.08, -0.52), V(-0.2, 0.3, -1)))
def stun():
    n = fresh('Stun', 0, 30)
    for fr, t in ((0, 5), (15, -5), (30, 5)):
        key(n, fr, stun_pose(t))

def death_hide_weapons():
    """Death keeps its earlier keys; the weapons just stay hidden in it."""
    rig = bpy.data.objects[RIG]
    act = bpy.data.actions['Death']
    rig.animation_data.action = act
    for fr in (int(act.frame_range[0]), int(act.frame_range[1])):
        for w in WEAPONS:
            rig.pose.bones[w].scale = (0, 0, 0)
            rig.pose.bones[w].keyframe_insert('scale', frame=fr)

POSES = [idle, run, block, dash_forward, dash_back, dash_side, windup, strike, slash_windup, slash_strike,
         ps_windup, ps_dash, ps_strike, hit_light, hit_heavy, interrupted, stun, death_hide_weapons] + ABILITIES

def build_all():
    for old in ('Walk', 'Dash'):
        a = bpy.data.actions.get(old)
        if a: bpy.data.actions.remove(a)
    for p in POSES: p()
    bpy.data.objects[RIG].animation_data.action = bpy.data.actions['Idle']
