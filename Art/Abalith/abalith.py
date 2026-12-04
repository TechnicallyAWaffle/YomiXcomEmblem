# The Abalith: a large quadruped, a cross between a wide crocodile and a scorpion: a broad, low, plated body on sprawled
# legs, a long flat jaw, and a tail (its own bones) arching over its back to a stinger. Run by Art/common/build_unit.py.
# Its own skeleton (SKELETON): the Fighter's 15 bones laid out on all fours (arms = front legs, legs = hind legs).
# Clips: the shared set (built here for four legs), plus rake, stratum (it sinks into the ground), integument (a screech),
# faultline (with a .Dash) and subduction (the tail driven down in front of it, then hauled up).

SKELETON = {
    'hips': (V(-0.5, 0, 0.46), V(-0.5, 0, 0.58)), 'spine': (V(-0.46, 0, 0.5), V(0.4, 0, 0.52)), 'head': (V(0.42, 0, 0.5), V(0.95, 0, 0.46)),
    'upper_arm.L': (V(0.3, -0.36, 0.46), V(0.32, -0.64, 0.44)), 'forearm.L': (V(0.32, -0.64, 0.44), V(0.36, -0.7, 0.1)), 'hand.L': (V(0.36, -0.7, 0.1), V(0.48, -0.72, 0.03)),
    'upper_arm.R': (V(0.3, 0.36, 0.46), V(0.32, 0.64, 0.44)), 'forearm.R': (V(0.32, 0.64, 0.44), V(0.36, 0.7, 0.1)), 'hand.R': (V(0.36, 0.7, 0.1), V(0.48, 0.72, 0.03)),
    'thigh.L': (V(-0.5, -0.34, 0.44), V(-0.54, -0.64, 0.42)), 'shin.L': (V(-0.54, -0.64, 0.42), V(-0.6, -0.7, 0.1)), 'foot.L': (V(-0.6, -0.7, 0.1), V(-0.48, -0.72, 0.03)),
    'thigh.R': (V(-0.5, 0.34, 0.44), V(-0.54, 0.64, 0.42)), 'shin.R': (V(-0.54, 0.64, 0.42), V(-0.6, 0.7, 0.1)), 'foot.R': (V(-0.6, 0.7, 0.1), V(-0.48, 0.72, 0.03)),
}
TAIL = [V(-0.66, 0, 0.52), V(-1.1, 0, 0.72), V(-1.2, 0, 1.12), V(-0.92, 0, 1.46), V(-0.48, 0, 1.5), V(-0.2, 0, 1.26)]
EXTRA_BONES = {'tail%d' % i: (TAIL[i], TAIL[i + 1], 'hips' if i == 0 else 'tail%d' % (i - 1)) for i in range(5)}
EXTRA_BONES['jaw'] = (V(0.5, 0, 0.42), V(0.95, 0, 0.38), 'head')


def build_mesh():
    m = MeshBuilder()
    def b(f, r, u, hf, hr, hu, g, mat='Body'):
        c = V(f, r, u); m.cbox((c.x, c.y, c.z), (hr, hf, hu), g, mat)
    b(0.06, 0, 0.48, 0.4, 0.38, 0.13, 'spine'); b(-0.5, 0, 0.47, 0.2, 0.32, 0.12, 'hips')                 # wide and low
    b(0.02, 0, 0.35, 0.4, 0.28, 0.03, 'spine', 'Bone')                                                    # belly
    for i, (f, w) in enumerate(((0.34, 0.3), (0.12, 0.35), (-0.1, 0.35), (-0.3, 0.31))):                  # overlapping back plates
        b(f, 0, 0.63 + 0.012 * (i % 2), 0.12, w, 0.028, 'spine', 'Dark')
        for r in (-1, 1): b(f - 0.04, r * (w - 0.06), 0.68, 0.035, 0.025, 0.04, 'spine', 'Bone')
    b(-0.54, 0, 0.61, 0.13, 0.27, 0.028, 'hips', 'Dark')
    b(0.5, 0, 0.5, 0.12, 0.27, 0.1, 'head')                                                               # skull
    m.taper(V(0.6).y, V(1.12).y, (0, 0.5), 0.22, 0.06, 0.13, 0.035, 'head', 'Body', up=-0.03)             # upper jaw
    m.taper(V(0.5).y, V(1.08).y, (0, 0.39), 0.2, 0.035, 0.12, 0.022, 'jaw', 'Dark')                       # lower jaw
    for i in range(5):
        f = 0.66 + i * 0.1; w = 0.2 - 0.02 * i
        for r in (-1, 1): b(f, r * w * 0.92, 0.435, 0.014, 0.012, 0.03, 'head', 'Bone')                   # teeth
    for r in (-1, 1):
        for f, u in ((0.56, 0.61), (0.48, 0.62)): b(f, r * 0.16, u, 0.02, 0.025, 0.02, 'head', 'Glow')    # two eyes a side
    def side(s, k, X):
        r = -1 if s == 'L' else 1
        b(0.31, 0.5 * r, 0.46, 0.09, 0.17, 0.07, 'upper_arm.' + s); b(0.34, 0.67 * r, 0.28, 0.07, 0.06, 0.18, 'forearm.' + s)
        b(0.42, 0.71 * r, 0.05, 0.1, 0.08, 0.045, 'hand.' + s)
        b(-0.52, 0.48 * r, 0.44, 0.1, 0.17, 0.075, 'thigh.' + s); b(-0.57, 0.67 * r, 0.27, 0.07, 0.06, 0.18, 'shin.' + s)
        b(-0.53, 0.71 * r, 0.05, 0.1, 0.08, 0.045, 'foot.' + s)
        for d in (-0.05, 0, 0.05):
            b(0.55, 0.71 * r + d, 0.035, 0.05, 0.014, 0.02, 'hand.' + s, 'Bone'); b(-0.4, 0.71 * r + d, 0.035, 0.04, 0.013, 0.02, 'foot.' + s, 'Bone')
    sym(side)
    # The tail: a plated joint to each bone, thinning, then the stinger.
    for i in range(5):
        a, z, g = TAIL[i], TAIL[i + 1], 'tail%d' % i
        d = (z - a).normalized(); across = V(0, 1, 0); n = d.cross(across).normalized()
        w0, w1 = 0.15 - 0.022 * i, 0.13 - 0.022 * i
        def seg(p, q, h0, h1, mat):
            m.solid([(q if j & 4 else p) + across * ((h1 if j & 4 else h0) * (1 if j & 1 else -1)) + n * ((h1 if j & 4 else h0) * 0.75 * (1 if j & 2 else -1)) for j in range(8)], g, mat)
        if i < 4:
            seg(a, a + (z - a) * 0.92, w0, w1, 'Body')
            seg(a + (z - a) * 0.3, a + (z - a) * 0.7, w0 * 1.14, w1 * 1.14, 'Dark')
        else:
            seg(a, a + (z - a) * 0.4, 0.08, 0.1, 'Dark'); seg(a + (z - a) * 0.4, z + d * 0.12, 0.06, 0.008, 'Glow')
    return m.finish()


def FP(side, f=0.0, r=0.0, u=0.0):
    """A front paw's wrist on the ground (world): where it stands at rest, moved by f / r / u."""
    return V(0.36 + f, (-0.7 if side == 'L' else 0.7) + r, 0.1 + u)


def Q(up=0.0, fwd=0.0, pitch=0.0, yaw=0.0, tilt=0.0, spine=0.0, sy=0.0, head=0.0, hy=0.0, jaw=0.0, tail=0.0, tip=0.0, ty=0.0,
      fl=(0, 0, 0), fr=(0, 0, 0), hl=(0, 0, 0), hr=(0, 0, 0)):
    """A pose on all fours. fl / fr / hl / hr: paws moved from rest (world). tail: its root swung forward over the back, tip:
    the rest of it curled forward (+) or straightened (-), each a joint; jaw: opened (degrees)."""
    s = {'hips': {'off': V(fwd, 0, up), 'yaw': yaw, 'lean': pitch, 'tilt': tilt}, 'spine': {'lean': spine, 'yaw': sy},
         'head': {'lean': head, 'yaw': hy}, 'jaw': {'lean': jaw},
         'tail0': {'lean': tail * 0.5, 'yaw': ty}, 'tail1': {'lean': tail * 0.5, 'yaw': ty * 0.6}, 'tail2': {'lean': tip}, 'tail3': {'lean': tip}, 'tail4': {'lean': tip},
         'leg.L': (stance_foot('L', *hl), V(0, -1, 1)), 'leg.R': (stance_foot('R', *hr), V(0, 1, 1)),
         'foot.L': {'dir': V(1, -0.1, -0.5)}, 'foot.R': {'dir': V(1, 0.1, -0.5)},
         'hand.L': {'dir': V(1, -0.1, -0.5)}, 'hand.R': {'dir': V(1, 0.1, -0.5)}}
    s = planted(s, 'L', FP('L', *fl), V(0, -1, 1))
    return planted(s, 'R', FP('R', *fr), V(0, 1, 1))


def build_clips():
    keys('Idle', 0, 60, [(0, Q()), (15, Q(up=-0.02, hy=6, tail=4, ty=8, tip=3)), (30, Q(head=-3, jaw=8, tail=-3)), (45, Q(up=-0.02, hy=-6, tail=4, ty=-8, tip=3)), (60, Q())])
    # A fast crawl: diagonal pairs, the spine swinging side to side.
    def stride(ph):
        a, c, lift = 0.22, -0.2, 0.14
        if ph == 0: return Q(up=-0.02, sy=8, hy=-8, ty=-12, fl=(a, 0, 0), hr=(a, 0, 0), fr=(c, 0, 0), hl=(c, 0, 0), tail=-8)
        if ph == 1: return Q(up=0.02, ty=0, fl=(0, 0, 0), hr=(0, 0, 0), fr=(0, 0, lift), hl=(0, 0, lift), tail=-4)
        if ph == 2: return Q(up=-0.02, sy=-8, hy=8, ty=12, fr=(a, 0, 0), hl=(a, 0, 0), fl=(c, 0, 0), hr=(c, 0, 0), tail=-8)
        return Q(up=0.02, ty=0, fr=(0, 0, 0), hl=(0, 0, 0), fl=(0, 0, lift), hr=(0, 0, lift), tail=-4)
    fresh('Run', 0, 16)
    for i, fr in enumerate((0, 4, 8, 12, 16)): key('Run', fr, stride(i % 4))

    lunge = lambda air: Q(up=0.05 * air - 0.04, pitch=-4, head=4, jaw=20, fl=(0.26, 0.08, 0.14 * air), fr=(0.26, -0.08, 0.14 * air), hl=(-0.24, 0, 0.06 * air), hr=(-0.24, 0, 0.06 * air), tail=-34, tip=-12)
    back = lambda air: Q(up=0.04 * air - 0.05, pitch=-6, head=-8, fl=(-0.14, 0, 0.1 * air), fr=(-0.14, 0, 0.1 * air), hl=(0.12, 0, 0), hr=(0.12, 0, 0), tail=16)
    hop = lambda air: Q(up=0.05 * air - 0.04, tilt=10, fl=(0, 0.1, 0.12 * air), fr=(0, 0.14, 0.06 * air), hl=(0, 0.1, 0.12 * air), hr=(0, 0.14, 0.06 * air), ty=-20)
    for n, p in (('DashForward', lunge), ('DashBack', back), ('DashSide', hop)): keys(n, 0, 6, [(0, Q(up=-0.05)), (2, p(0.0)), (6, p(1.0))])
    low = Q(up=-0.14, head=10, tail=26, tip=8, fl=(0.06, 0.1, 0), fr=(0.06, -0.1, 0))
    keys('Block', 0, 6, [(0, Q()), (3, low), (6, low)])
    keys('HitLight', 0, 8, [(0, Q()), (2, Q(up=-0.03, fwd=-0.04, yaw=8, head=-10, hy=-12, tail=-12)), (8, Q())])
    keys('HitHeavy', 0, 14, [(0, Q()), (3, Q(up=0.0, fwd=-0.12, pitch=-9, yaw=12, head=-16, hy=-16, jaw=24, tail=-30, tip=-10)), (8, Q(up=-0.08, fwd=-0.06)), (14, Q())])
    keys('Interrupted', 0, 10, [(0, Q()), (3, Q(up=-0.03, tilt=8, yaw=10, hy=16, jaw=12, tail=-20)), (6, Q(tilt=-5, hy=-10)), (10, Q())])
    stun = lambda t: Q(up=-0.2, tilt=t * 0.5, head=10, hy=t, jaw=14, tail=-50, tip=-16, ty=t)
    keys('Stun', 0, 30, [(0, stun(8)), (15, stun(-8)), (30, stun(8))])
    limp = {'tail%d' % i: {'lean': a, 'yaw': 8} for i, a in enumerate((-16, -62, -48, -32, -40))}   # the tail laid out flat behind it
    keys('Death', 0, 30, [(0, Q()), (8, Q(up=-0.1, pitch=-6, head=-18, jaw=30, tail=20)),
                          (30, dict(Q(up=-0.33, tilt=6, head=8, hy=18, jaw=16, fl=(0.1, -0.16, 0), fr=(-0.04, 0.16, 0), hl=(-0.1, -0.1, 0), hr=(-0.12, 0.12, 0)), **limp))])

    # Rake (and the shared strike): a foreleg drawn up and out, then swept across.
    cock = Q(up=0.02, pitch=-4, yaw=10, hy=-12, fr=(0.1, 0.1, 0.5), tail=10)
    swipe = Q(up=-0.02, fwd=0.08, yaw=-14, hy=10, jaw=18, fr=(0.5, -0.5, 0.14), tail=-8)
    for pre in ('', 'rake.'):
        keys(pre + 'Windup', 0, 9, [(0, Q()), (6, cock), (9, cock)])
        keys(pre + 'Strike', 0, 12, [(0, cock), (2, swipe), (5, swipe), (12, Q())])
    # Stratum: flat to the ground, as if into it.
    sink = Q(up=-0.26, head=6, tail=-40, tip=-10, fl=(0.1, -0.1, 0), fr=(0.1, 0.1, 0), hl=(-0.08, -0.08, 0), hr=(-0.08, 0.08, 0))
    keys('stratum.Windup', 0, 9, [(0, Q()), (6, sink), (9, sink)]); keys('stratum.Strike', 0, 8, [(0, sink), (8, Q())])
    # Integument: the chest heaved up, then the jaws thrown wide in a screech.
    heave = Q(up=0.02, pitch=-12, head=-14, jaw=6, tail=18, tip=6)
    scream = lambda k: Q(up=0.0, fwd=0.06, pitch=-7, head=-8, hy=4 * k, jaw=42, tail=-12, tip=4 * k)
    keys('integument.Windup', 0, 21, [(0, Q()), (14, heave), (21, heave)])
    keys('integument.Strike', 0, 16, [(0, heave), (2, scream(1)), (5, scream(-1)), (8, scream(1)), (16, Q())])
    # Faultline: coiled low, then driven through on its belly, jaws first.
    coil = Q(up=-0.14, fwd=-0.12, head=4, jaw=10, tail=20, tip=8)
    keys('faultline.Windup', 0, 15, [(0, Q()), (10, coil), (15, coil)])
    keys('faultline.Dash', 0, 8, [(0, coil), (2, lunge(0.4)), (8, lunge(0.4))]); keys('faultline.Strike', 0, 10, [(0, lunge(0.3)), (10, Q())])
    # Subduction: the stinger reared far back, driven down in front of it, and held there as it drags.
    rear = Q(up=-0.06, pitch=4, head=10, tail=-46, tip=-8)
    stab = dict(Q(up=0.02, fwd=0.06, pitch=6, head=12), **{'tail%d' % i: {'lean': a} for i, a in enumerate((98, -32, -32, -24, 0))})   # right over its head
    haul = Q(up=0.02, fwd=-0.04, pitch=-6, head=2, tail=14, tip=0)
    keys('subduction.Windup', 0, 24, [(0, Q()), (16, rear), (24, rear)])
    keys('subduction.Strike', 0, 60, [(0, rear), (3, stab), (42, stab), (47, haul), (60, Q())])


PREVIEW_VIEW = {'ortho': 2.9, 'height': 0.9}
PREVIEW = [('Idle', 0), ('Run', 0), ('Run', 4), ('rake.Windup', 9), ('rake.Strike', 2), ('integument.Strike', 2),
           ('faultline.Dash', 6), ('subduction.Windup', 24), ('subduction.Strike', 6), ('stratum.Windup', 9), ('Stun', 0), ('Death', 30)]
