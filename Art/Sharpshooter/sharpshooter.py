# The Sharpshooter: a hooded marksman in a short cape with a long scoped rifle. Run by Art/common/build_unit.py.
# Clips: the shared set (shared Windup / Strike: shoulder the rifle and fire), plus rifle_shot (Fire Rifle) and
# snipe (Precision Shot: drop to one knee, aim, a heavy recoil).
#
# The rifle runs along the right fist's front ('blade'); the left hand holds it further along. rifle() poses both
# arms from where the right hand grips and the way the barrel points, in the chest's frame.

GX, GZ = -0.27, 0.825      # right fist centre (Blender x, z) at rest
FORE = 0.36                 # right grip -> left grip, along the rifle


def build_mesh():
    m = MeshBuilder()
    def side(s, k, X):
        ax, lx = 0.27 * k, 0.1 * k                                                          # the arm's and leg's lines
        m.loft((lx, 0), [(0.48, 0.05, 0.056), (0.72, 0.066, 0.074), (0.9, 0.07, 0.078)], 'thigh.' + s)
        m.joint((lx, 0, 0.48), 0.054, 'shin.' + s, width=0.049)
        m.loft((lx, 0), [(0.07, 0.044, 0.05), (0.32, 0.055, 0.062, 0.008), (0.48, 0.049, 0.054)], 'shin.' + s)
        m.loft((lx, 0), [(0.09, 0.055, 0.062), (0.24, 0.063, 0.07, 0.004)], 'shin.' + s, 'Metal')         # boot top
        m.solid([Vector((lx + (0.055 if i & 1 else -0.055), 0.07 if i & 2 else -0.17,
                         (0.12 if i & 2 else 0.055) if i & 4 else 0.0)) for i in range(8)], 'foot.' + s)   # lower at the toe
        m.loft((ax, 0), [(1.14, 0.044, 0.047), (1.43, 0.06, 0.063)], 'upper_arm.' + s)
        m.joint((ax, 0, 1.14), 0.046, 'forearm.' + s)                                       # elbow
        m.loft((ax, 0), [(0.88, 0.037, 0.04), (1.06, 0.047, 0.05), (1.14, 0.044, 0.047)], 'forearm.' + s)
        m.loft((ax, 0), [(0.775, 0.042, 0.047), (0.87, 0.043, 0.047), (0.94, 0.05, 0.054)], 'hand.' + s, 'Metal')   # cuffed gloves
        m.box(X(0.045, 0.145), (-0.125, -0.08), (0.875, 0.96), 'hips', 'Metal')             # pouches
        # The cape's shoulder, sloped down over the arm.
        m.solid([Vector((k * ((0.225 if i & 4 else 0.29) if i & 1 else 0.06), (0.095 if i & 4 else 0.12) * (1 if i & 2 else -1) + 0.004,
                         ((1.465 if i & 4 else 1.375) if i & 1 else (1.5 if i & 4 else 1.375)))) for i in range(8)], 'spine')
    sym(side)
    m.box((-0.148, -0.052), (-0.09, -0.05), (0.42, 0.54), 'shin.R', 'Metal')             # knee pad (the kneeling knee)
    m.loft((0, 0), [(0.85, 0.155, 0.095), (0.95, 0.142, 0.09), (1.03, 0.122, 0.082)], 'hips')
    m.loft((0, 0), [(0.945, 0.147, 0.097), (0.985, 0.14, 0.094)], 'hips', 'Metal')       # belt
    m.loft((0, 0), [(1.0, 0.12, 0.08), (1.09, 0.124, 0.084), (1.3, 0.165, 0.1), (1.43, 0.18, 0.098)], 'spine')   # waist, chest
    m.loft((0, 0.108), [(0.8, 0.185, 0.013, 0.05), (1.05, 0.165, 0.013, 0.014), (1.42, 0.195, 0.013)], 'spine')   # cape, hanging clear of the back
    m.loft((0, 0.005), [(1.43, 0.12, 0.105), (1.52, 0.082, 0.088)], 'spine')                # its collar, round the neck
    m.loft((0, 0), [(1.45, 0.048, 0.05), (1.55, 0.047, 0.05)], 'head')                       # neck
    m.loft((0, -0.002), [(1.525, 0.064, 0.082), (1.585, 0.084, 0.092), (1.7, 0.082, 0.086)], 'head')   # jaw, skull
    m.box((-0.08, 0.08), (-0.112, -0.09), (1.598, 1.646), 'head', 'Metal')                   # goggles
    # The hood: a shell behind the head up to a ridge, and a rim round the face, just proud of it and out past the face.
    m.loft((0, 0.035), [(1.455, 0.098, 0.08, 0.005), (1.57, 0.118, 0.095), (1.69, 0.108, 0.092), (1.785, 0.012, 0.06, 0.02)], 'head')
    for k in (1, -1):
        m.solid([Vector((k * ((0.123 if i & 4 else 0.105) if i & 1 else (0.09 if i & 4 else 0.07)), 0.0 if i & 2 else (-0.128 if i & 4 else -0.095),
                         1.6 if i & 4 else 1.47)) for i in range(8)], 'head')                 # cheek, drawn back to the throat
        m.solid([Vector((k * ((0.113 if i & 4 else 0.123) if i & 1 else (0.082 if i & 4 else 0.09)), 0.0 if i & 2 else (-0.142 if i & 4 else -0.128),
                         1.69 if i & 4 else 1.6)) for i in range(8)], 'head')                 # temple
        m.solid([Vector((k * (0.113 if i & 1 else 0.0), 0.045 if i & 2 else (-0.142 if i & 1 else -0.155),
                         (1.692 if i & 1 else 1.795) - (0.0 if i & 4 else 0.034))) for i in range(8)], 'head')   # up to the ridge
    # Rifle along the right fist's front (-Y): stock behind the grip, receiver, long barrel, scope on top.
    m.box((GX - 0.025, GX + 0.025), (0.06, 0.3), (GZ - 0.06, GZ + 0.03), 'hand.R')           # stock
    m.box((GX - 0.03, GX + 0.03), (-0.32, 0.06), (GZ - 0.02, GZ + 0.06), 'hand.R', 'Metal')  # receiver
    m.box((GX - 0.015, GX + 0.015), (-0.06, 0.02), (GZ - 0.08, GZ - 0.02), 'hand.R', 'Metal') # trigger guard
    m.taper(-0.32, -0.98, (GX, GZ + 0.025), 0.013, 0.013, 0.011, 0.011, 'hand.R', 'Metal')     # barrel
    m.box((GX - 0.02, GX + 0.02), (-0.2, 0.02), (GZ + 0.08, GZ + 0.12), 'hand.R', 'Metal')    # scope
    m.box((GX - 0.01, GX + 0.01), (-0.12, -0.06), (GZ + 0.06, GZ + 0.08), 'hand.R', 'Metal')
    return m.finish()


def rifle(grip, aim, hand=V(0.2, 0, -1), lift=0.0):
    """Both arms on the rifle: right wrist at 'grip' (chest frame), barrel along 'aim' (chest frame)."""
    a = aim.normalized()
    return {'arm.R': (grip, V(-0.2, 1, -0.7)), 'arm.L': (grip + a * FORE + V(0, 0, lift), V(-0.2, -1, -0.7)),
            'hand.R': {'cdir': hand, 'cblade': a}, 'hand.L': {'cdir': hand, 'cblade': a}}

LOW_READY = rifle(V(0.12, 0.12, -0.34), V(0.75, -0.55, 0.2))

def S(drop=0.0, lean=6, yaw=20, f=0.0):
    return plus({
        'hips': {'off': V(f, 0, -0.06 - drop), 'yaw': yaw, 'lean': 3},
        'spine': {'yaw': 5, 'lean': lean},
        'head': {'yaw': -yaw - 5, 'lean': -lean},
        'leg.L': (stance_foot('L', 0.14 + f, -0.04), V(1, -0.2, 0)),
        'leg.R': (stance_foot('R', -0.14 + f, 0.04), V(1, 0.3, 0)),
    }, LOW_READY)


def aim_pose(drop=0.0):
    # Chest square-ish to the target (hips turned right, chest back), rifle at the shoulder, cheek down to the scope.
    return plus(merge(S(drop=drop + 0.04, yaw=35), hips={'off': V(0, 0, -0.1 - drop), 'yaw': 35, 'lean': 4},
                      spine={'yaw': -30, 'lean': 4}, head={'yaw': -2, 'lean': 6, 'tilt': 8}),
                rifle(V(0.14, 0.1, -0.1), V(1, 0, 0)))

def recoil_pose(drop=0.0, kick=1.0):
    p = aim_pose(drop)
    p.update(rifle(V(0.08, 0.12, -0.06), V(1, 0, 0.3 * kick)))
    p['hips'] = {'off': V(-0.04 * kick, 0, -0.1 - drop), 'yaw': 35, 'lean': 0}
    p['spine'] = {'yaw': -32, 'lean': -4 * kick}
    return p

def kneel(p):
    """The same upper body, down on the right knee with the left foot planted forward."""
    return merge(p, hips={'off': V(-0.02, 0, -0.42), 'yaw': 30, 'lean': 6},
                 leg_L=(stance_foot('L', 0.34, -0.06), V(1, -0.2, 0)),
                 leg_R=(stance_foot('R', -0.42, 0.06, 0.06), V(1, 0.2, -0.3)),
                 foot_R={'dir': V(-0.25, 0, -1)})


def build_clips():
    keys('Idle', 0, 60, [(fr, S(drop=d)) for fr, d in ((0, 0), (15, 0.02), (30, 0), (45, 0.02), (60, 0))])
    run_cycle(S, lambda ph: rifle(V(0.12, 0.1, -0.3), V(0.7, -0.6, 0.3)), stride=1.0, lean=18)
    dashes(S)
    reactions(S)
    guard = lambda d: plus(merge(S(drop=0.1 + d, lean=16, yaw=10), head={'yaw': -10, 'lean': -2}),
                           rifle(V(0.2, 0.2, -0.06), V(0, -1, 0.15), hand=V(0.3, 0, 1)))
    keys('Block', 0, 6, [(0, S()), (3, guard(0.03)), (6, guard(0.0))])

    for name in ('Windup', 'rifle_shot.Windup'):
        keys(name, 0, 12, [(0, S()), (7, aim_pose(0.02)), (12, aim_pose())])
    for name in ('Strike', 'rifle_shot.Strike'):
        keys(name, 0, 16, [(0, aim_pose()), (2, recoil_pose()), (8, aim_pose()), (16, S())])

    keys('snipe.Windup', 0, 30, [(0, S()), (10, kneel(aim_pose())), (30, kneel(aim_pose()))])
    keys('snipe.Strike', 0, 24, [(0, kneel(aim_pose())), (2, kneel(recoil_pose(kick=1.4))), (12, kneel(aim_pose())), (24, S())])


PREVIEW = [('Idle', 0), ('Run', 0), ('Run', 4), ('Block', 6), ('Windup', 12), ('Strike', 2),
           ('snipe.Windup', 30), ('snipe.Strike', 2), ('DashForward', 6), ('DashBack', 6), ('HitHeavy', 3), ('Stun', 0),
           ('Death', 8), ('Death', 24)]
