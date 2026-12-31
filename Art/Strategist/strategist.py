# The Strategist: a tall figure in a long coat and shoulder mantle with an angular crown, carrying the artifact - a
# long scepter topped with a gem - and three Makina shards floating at its back. Run by Art/common/build_unit.py.
# Clips: the shared set (a measured walk for Run). The abilities' own are in strategist_abilities.py.
#
# The scepter runs along the right fist's front ('blade' aims its head); its butt reaches 0.9m back from the grip.

GX, GZ = -0.27, 0.825
CFG['held'] = {'R': [Vector((GX, 0.92, GZ)), Vector((GX, -1.03, GZ))]}      # the scepter's two ends: kept above the floor


def build_mesh():
    m = MeshBuilder()
    def side(s, k, X):
        ax, lx = 0.27 * k, 0.1 * k                                                          # the arm's and leg's lines
        m.loft((lx, 0), [(0.48, 0.05, 0.056), (0.72, 0.064, 0.072), (0.9, 0.068, 0.076)], 'thigh.' + s)
        m.joint((lx, 0, 0.48), 0.054, 'shin.' + s, width=0.049)
        m.loft((lx, 0), [(0.07, 0.044, 0.05), (0.32, 0.054, 0.06, 0.008), (0.48, 0.049, 0.054)], 'shin.' + s)
        m.solid([Vector((lx + (0.055 if i & 1 else -0.055), 0.07 if i & 2 else -0.17,
                         (0.12 if i & 2 else 0.05) if i & 4 else 0.0)) for i in range(8)], 'foot.' + s, 'Metal')   # lower at the toe
        # The long coat's skirt, from the waist: flared behind and at the side, cut away in front.
        m.loft((0.112 * k, 0.094), [(0.28, 0.1, 0.012, 0.042), (0.55, 0.092, 0.012, 0.018), (0.9, 0.074, 0.012)], 'thigh.' + s)
        m.loft((0.188 * k, 0.012), [(0.32, 0.012, 0.104, 0.022), (0.55, 0.011, 0.096, 0.008), (0.9, 0.01, 0.088)], 'thigh.' + s)
        m.solid([Vector((k * (((0.075 if i & 4 else 0.13) if i & 1 == 0 else (0.19 if i & 4 else 0.2))), (-0.088 if i & 4 else -0.112) + (0.02 if i & 2 else 0.0),
                         0.9 if i & 4 else 0.38)) for i in range(8)], 'thigh.' + s)
        m.loft((ax, 0), [(1.14, 0.043, 0.046), (1.43, 0.058, 0.061)], 'upper_arm.' + s)
        m.joint((ax, 0, 1.14), 0.045, 'forearm.' + s)                                       # elbow
        m.loft((ax, 0), [(0.98, 0.043, 0.046), (1.14, 0.043, 0.046)], 'forearm.' + s)
        m.loft((ax, 0), [(0.87, 0.064, 0.068), (1.03, 0.046, 0.049)], 'forearm.' + s)       # wide cuff
        m.loft((ax, 0), [(0.775, 0.038, 0.045), (0.89, 0.041, 0.046)], 'hand.' + s, 'Metal')
        # The mantle's shoulder: sloped down from the neck and out past the arm, with a trim along its edge.
        def shoulder(inner, outer, low, high, d0, d1):
            return [Vector((k * (outer if i & 1 else inner), (d0 if i & 4 else d1) * (1 if i & 2 else -1) + 0.006,
                            (high[1] if i & 4 else low[1]) if i & 1 else (high[0] if i & 4 else low[0]))) for i in range(8)]
        m.solid(shoulder(0.05, 0.345, (1.36, 1.325), (1.515, 1.415), 0.105, 0.135), 'spine')
        m.solid(shoulder(0.335, 0.365, (1.3, 1.29), (1.427, 1.41), 0.115, 0.145), 'spine', 'Metal')
        m.loft((0.036 * k, -0.103), [(1.0, 0.03, 0.01, 0.012), (1.3, 0.034, 0.01, -0.006), (1.4, 0.032, 0.01, -0.01)], 'spine')   # the coat's two fronts
    sym(side)
    m.loft((0, 0), [(0.85, 0.158, 0.094), (0.95, 0.14, 0.088), (1.03, 0.12, 0.08)], 'hips')
    m.loft((0, 0), [(0.945, 0.147, 0.095), (0.985, 0.139, 0.092)], 'hips', 'Metal')           # belt
    m.loft((0, 0), [(1.0, 0.118, 0.078), (1.09, 0.122, 0.082), (1.3, 0.162, 0.098), (1.43, 0.18, 0.096)], 'spine')   # waist, chest
    m.loft((0, 0.128), [(0.86, 0.2, 0.012, 0.045), (1.1, 0.215, 0.012, 0.012), (1.4, 0.25, 0.012)], 'spine')   # mantle, hanging at the back
    m.cbox((0, -0.132, 1.4), (0.03, 0.014, 0.03), 'spine', 'Metal')                          # its clasp
    m.loft((0, 0.085), [(1.45, 0.095, 0.014), (1.585, 0.13, 0.012, 0.03)], 'spine')           # stand-up collar, behind the neck
    m.loft((0, 0), [(1.45, 0.048, 0.05), (1.55, 0.046, 0.049)], 'head')                      # neck
    m.loft((0, -0.006), [(1.525, 0.064, 0.082), (1.585, 0.086, 0.094), (1.71, 0.084, 0.09)], 'head')   # jaw, skull
    # The crown: a band round the brow, its points narrowing, the front one tallest.
    m.loft((0, -0.006), [(1.68, 0.093, 0.1), (1.725, 0.097, 0.104)], 'head', 'Metal')
    for x, y, h in ((0.0, -0.1, 0.165), (0.072, -0.09, 0.11), (-0.072, -0.09, 0.11), (0.085, 0.0, 0.085), (-0.085, 0.0, 0.085), (0.06, 0.085, 0.07), (-0.06, 0.085, 0.07)):
        m.loft((x, y), [(1.715, 0.019, 0.013), (1.725 + h, 0.004, 0.004)], 'head', 'Metal')
    # Floating Makina shards behind the shoulders and over the head (they move with the chest).
    m.diamond((0.34, 0.22, 1.72), 0.05, 0.1, 'spine')
    m.diamond((-0.34, 0.22, 1.72), 0.05, 0.1, 'spine')
    m.diamond((0.0, 0.3, 1.98), 0.06, 0.12, 'spine')
    # Scepter: butt cap, long shaft, collar, a gem head in a cage.
    m.cbox((GX, 0.9, GZ), (0.025, 0.02, 0.025), 'hand.R', 'Metal')
    m.taper(0.9, -0.78, (GX, GZ), 0.016, 0.016, 0.016, 0.016, 'hand.R', 'Metal')
    m.cbox((GX, -0.8, GZ), (0.04, 0.025, 0.04), 'hand.R', 'Metal')
    for dx, dz in ((0.05, 0), (-0.05, 0), (0, 0.05), (0, -0.05)):
        m.cbox((GX + dx, -0.92, GZ + dz), (0.01, 0.12, 0.01), 'hand.R', 'Metal')
    m.solid([Vector(c) for c in _gem(GX, -0.93, GZ)], 'hand.R')
    return m.finish()


def _gem(x, y, z):
    """A box gem turned 45 degrees about its long axis (the scepter's)."""
    r, l = 0.05, 0.1
    pts = []
    for i in range(8):
        a = (i & 1) * 2 - 1; b = ((i >> 2) & 1) * 2 - 1; far = (i >> 1) & 1
        u, w = a * r, b * r
        pts.append((x + (u - w) * 0.707, y - l if far else y + l, z + (u + w) * 0.707))
    return pts


STAFF = {'arm.R': (V(0.17, 0.14, -0.46), V(-0.3, 1, 0)), 'hand.R': {'dir': V(1, 0, -0.3), 'blade': V(0.04, 0, 1)}}
BEHIND = {'arm.L': (V(-0.16, -0.1, -0.5), V(0, -1, 0.3)), 'hand.L': {'dir': V(-0.2, 0.6, -1)}}

def S(drop=0.0, lean=2, yaw=10, f=0.0):
    return plus({
        'hips': {'off': V(f, 0, -0.03 - drop), 'yaw': yaw, 'lean': 1},
        'spine': {'yaw': -5, 'lean': lean},
        'head': {'yaw': -yaw + 5, 'lean': -lean - 3},
        'leg.L': (stance_foot('L', 0.08 + f, -0.03), V(1, -0.1, 0)),
        'leg.R': (stance_foot('R', -0.08 + f, 0.03), V(1, 0.1, 0)),
    }, plus(STAFF, BEHIND))


def build_clips():
    keys('Idle', 0, 80, [(0, S()), (20, S(drop=0.012)), (40, S()), (60, S(drop=0.012)), (80, S())])
    def arms(ph):
        sw = (0.07, 0.0, -0.07, 0.0)[ph]
        return plus(BEHIND, {'arm.R': (V(0.26 + sw, 0.2, -0.42), V(-0.3, 1, 0)),
                             'hand.R': {'dir': V(1, 0, -0.3), 'blade': V(0.25 + sw * 2, 0, 1)}})
    run_cycle(S, arms, stride=0.6, lean=6, lift=0.5, frames=20)
    # Dashing: the scepter clear of the legs; forward, levelled at the side. Stunned: they lean on it.
    # Dead: it lies beside them.
    aside = plus(BEHIND, {'arm.R': (V(0.27, 0.22, -0.36), V(-0.3, 1, 0)), 'hand.R': STAFF['hand.R']})
    levelled = plus(BEHIND, {'arm.R': (V(0.02, 0.32, -0.46), V(-1, 0.6, 0)), 'hand.R': {'dir': V(0.2, 0, -1), 'blade': V(1, 0.05, 0.3)}})
    dashes(S, hold=aside, forward_arms=levelled)
    reactions(S, limp={'arm.R': (V(0.42, 0.12, -0.2), V(-0.2, 1, -0.4)), 'hand.R': {'dir': V(1, 0, -0.3), 'blade': V(0.12, 0.04, 1)},
                       'arm.L': (V(0.12, -0.2, -0.48), V(-0.2, -0.6, -1)), 'hand.L': {'dir': V(0.1, -0.1, -1)}},
              fallen={'hand.R': {'dir': V(0, 1, -0.1), 'blade': V(-1, 0.12, 0.02)}})
    ward = lambda d: merge(S(drop=0.08 + d, lean=8), head={'yaw': 0, 'lean': -4},
                           arm_R=(V(0.26, 0.2, -0.16), V(-0.2, 1, -0.6)), hand_R={'cdir': V(0.2, 0, -1), 'cblade': V(0.05, -1, 0.15)},
                           arm_L=(V(0.27, -0.22, -0.12), V(-0.2, -1, -0.6)), hand_L={'cdir': V(0.2, 0, -1)})
    keys('Block', 0, 6, [(0, S()), (3, ward(0.02)), (6, ward(0.0))])

    # Shared windup / strike: the head lowered to point at the target, then thrust forward.
    aim = merge(S(drop=0.03, yaw=20, lean=4), hips={'off': V(-0.03, 0, -0.06), 'yaw': 20, 'lean': 2},
                arm_R=(V(0.3, 0.16, -0.08), V(0, 1, -0.5)), hand_R={'dir': V(0.3, 0, -1), 'blade': V(1, 0, 0.45)},
                arm_L=(V(0.1, -0.32, -0.32), V(0, -1, -0.2)), hand_L={'dir': V(0.4, -0.6, -1)})
    thrust = merge(S(drop=0.06, yaw=-10, lean=10), hips={'off': V(0.12, 0, -0.09), 'yaw': -10, 'lean': 6},
                   leg_L=(stance_foot('L', 0.28, -0.04), V(1, -0.1, 0)),
                   arm_R=(V(0.55, 0.1, 0.0), V(0, 1, -0.4)), hand_R={'dir': V(0.3, 0, -1), 'blade': V(1, -0.05, 0.15)},
                   arm_L=(V(-0.1, -0.36, -0.3), V(-1, -0.4, 0)))
    keys('Windup', 0, 10, [(0, S()), (10, aim)])
    keys('Strike', 0, 16, [(0, aim), (3, thrust), (8, thrust), (16, S())])


PREVIEW = [('Idle', 0), ('Run', 0), ('Run', 5), ('Block', 6), ('Windup', 10), ('Strike', 4),
           ('termouls_monolith.Windup', 22), ('termouls_monolith.Strike', 6), ('DashForward', 6), ('DashSide', 6),
           ('HitHeavy', 3), ('Stun', 0), ('Death', 8), ('Death', 24)]
