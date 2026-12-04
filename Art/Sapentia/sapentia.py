# The Sapentia: a cross between a paper windmill and a distorted flower, floating. Six uneven folded petals (their own
# bones) turn round a glowing eye, over a pair of leaf ribbons (the arm bones) and a split, trailing stem (the leg bones).
# Run by Art/common/build_unit.py. Clips: the shared set (built here for a floating body), plus seek and discompose: the
# petals close up as it gathers itself and open wide as it attacks.
import math as _m

HUB = 0.85   # how high the wheel's middle is
SKELETON = {
    'hips': (V(-0.04, 0, 0.62), V(-0.04, 0, 0.72)), 'spine': (V(-0.04, 0, 0.72), V(-0.03, 0, 0.8)), 'head': (V(0, 0, HUB), V(0.12, 0, HUB)),
    'upper_arm.L': (V(-0.05, -0.04, 0.72), V(-0.12, -0.2, 0.62)), 'forearm.L': (V(-0.12, -0.2, 0.62), V(-0.18, -0.34, 0.5)), 'hand.L': (V(-0.18, -0.34, 0.5), V(-0.2, -0.4, 0.4)),
    'upper_arm.R': (V(-0.05, 0.04, 0.72), V(-0.12, 0.2, 0.62)), 'forearm.R': (V(-0.12, 0.2, 0.62), V(-0.18, 0.34, 0.5)), 'hand.R': (V(-0.18, 0.34, 0.5), V(-0.2, 0.4, 0.4)),
    'thigh.L': (V(-0.04, -0.02, 0.64), V(-0.1, -0.05, 0.46)), 'shin.L': (V(-0.1, -0.05, 0.46), V(-0.08, -0.07, 0.28)), 'foot.L': (V(-0.08, -0.07, 0.28), V(0.0, -0.08, 0.16)),
    'thigh.R': (V(-0.04, 0.02, 0.64), V(-0.1, 0.05, 0.46)), 'shin.R': (V(-0.1, 0.05, 0.46), V(-0.12, 0.06, 0.24)), 'foot.R': (V(-0.12, 0.06, 0.24), V(-0.06, 0.05, 0.1)),
}
PETALS = 6
LENGTHS = (0.58, 0.46, 0.54, 0.62, 0.42, 0.52)   # uneven: it was never folded quite right

def _out(k, spin=0.0):
    a = 2 * _m.pi * k / PETALS + _m.radians(spin)
    return V(0, _m.sin(a), _m.cos(a))

EXTRA_BONES = {'petal%d' % k: (V(0.05, 0, HUB), V(0.05, 0, HUB) + _out(k) * 0.4, 'head') for k in range(PETALS)}


def build_mesh():
    m = MeshBuilder()
    def b(f, r, u, hf, hr, hu, g, mat='Body'):
        c = V(f, r, u); m.cbox((c.x, c.y, c.z), (hr, hf, hu), g, mat)
    def slab(o, t, pts, half, g, mat):
        """A sheet through four points given as (out, along the wheel, forward) from the hub, 'half' thick each way."""
        hub = V(0.05, 0, HUB); n = V(1, 0, 0)
        p = [hub + o * a + t * s + n * f for a, s, f in pts]
        m.solid([p[i & 1 | (i >> 1 & 2)] + n * (half if i & 2 else -half) for i in range(8)], g, mat)
    for k in range(PETALS):
        o, t, L, g = _out(k), _out(k, 90), LENGTHS[k], 'petal%d' % k
        slab(o, t, [(0.05, -0.02, 0), (0.05, 0.05, 0), (L, -0.03, 0), (L * 0.75, 0.24, 0)], 0.008, g, 'Body')          # the sheet
        slab(o, t, [(0.05, 0.02, 0.03), (0.09, 0.06, 0.05), (L * 0.72, 0.2, 0.02), (L * 0.45, 0.26, 0.1)], 0.007, g, 'Bone')   # its corner, folded back over
        slab(o, t, [(0.12, -0.035, 0.004), (0.12, -0.015, 0.004), (L * 1.02, -0.05, 0.004), (L, -0.025, 0.004)], 0.012, g, 'Glow')   # a bright edge
    c = V(0.1, 0, HUB); m.diamond((c.x, c.y, c.z), 0.085, 0.085, 'head', 'Gold')
    c = V(0.16, 0, HUB); m.diamond((c.x, c.y, c.z), 0.05, 0.05, 'head', 'Glow')       # its eye
    b(-0.04, 0, 0.76, 0.03, 0.03, 0.1, 'spine', 'Dark'); b(-0.04, 0, 0.64, 0.035, 0.035, 0.05, 'hips', 'Dark')
    def side(s, k, X):
        r = -1 if s == 'L' else 1
        b(-0.085, 0.12 * r, 0.67, 0.012, 0.09, 0.05, 'upper_arm.' + s); b(-0.15, 0.27 * r, 0.56, 0.012, 0.08, 0.055, 'forearm.' + s)
        b(-0.19, 0.37 * r, 0.45, 0.01, 0.03, 0.06, 'hand.' + s, 'Glow')
        b(-0.07, 0.035 * r, 0.55, 0.02, 0.02, 0.1, 'thigh.' + s, 'Dark'); b(-0.1, 0.06 * r, 0.36, 0.017, 0.017, 0.1, 'shin.' + s, 'Dark')
        b(-0.07, 0.065 * r, 0.2, 0.03, 0.014, 0.05, 'foot.' + s, 'Dark')
    sym(side)
    return m.finish()


def P(spin=0.0, fold=12.0, up=0.0, fwd=0.0, pitch=0.0, yaw=0.0, tilt=0.0, arms=0.0, stem=0.0, uneven=0.0):
    """A floating pose. spin: how far the wheel has turned; fold: how far the petals are closed forward (0: flat open, 80:
    shut, below 0: bent back); uneven: degrees every other petal folds further. arms: leaves raised; stem: trailing back."""
    R = char_rot(yaw, pitch, tilt)
    s = {'hips': {'off': V(fwd, 0, up), 'yaw': yaw, 'lean': pitch, 'tilt': tilt}}
    for k in range(PETALS):
        a = _m.radians(fold + (uneven if k % 2 else 0) + 5 * _m.sin(k * 2.1))
        o = _out(k, spin)
        s['petal%d' % k] = {'dir': R @ (o * _m.cos(a) + V(1, 0, 0) * _m.sin(a)), 'fwd': R @ (V(1, 0, 0) * _m.cos(a) - o * _m.sin(a))}
    s['upper_arm.L'] = {'tilt': arms}; s['upper_arm.R'] = {'tilt': -arms}
    s['forearm.L'] = {'tilt': arms * 0.6}; s['forearm.R'] = {'tilt': -arms * 0.6}
    s['thigh.L'] = {'lean': stem}; s['thigh.R'] = {'lean': stem * 0.8}; s['shin.L'] = {'lean': stem * 0.7}; s['shin.R'] = {'lean': stem}
    return s


def spun(name, frames, step, pose):
    """A loop of 'frames' in which the wheel turns once; pose(t in 0..1, spin) -> its pose."""
    fresh(name, 0, frames)
    for fr in range(0, frames + 1, step): key(name, fr, pose(fr / float(frames), 360.0 * fr / frames))


def build_clips():
    wave = lambda t, k=1: _m.sin(t * 2 * _m.pi * k)
    spun('Idle', 120, 10, lambda t, a: P(a, 12 + 5 * wave(t, 2), up=0.05 * wave(t), arms=8 * wave(t, 2), stem=6 * wave(t)))
    spun('Run', 30, 3, lambda t, a: P(a, 4, up=0.02 * wave(t), pitch=16, arms=-14 + 5 * wave(t), stem=34 + 5 * wave(t)))
    jerk = lambda d: P(-40 * d, 20 if d > 0 else -12, up=0.04, fwd=0.08 * d, pitch=20 * d, stem=40 * d, arms=-12)
    keys('DashForward', 0, 6, [(0, P()), (2, jerk(1)), (6, jerk(1))])
    keys('DashBack', 0, 6, [(0, P()), (2, jerk(-1)), (6, jerk(-1))])
    side = P(50, 8, up=0.04, tilt=26, arms=14)
    keys('DashSide', 0, 6, [(0, P()), (2, side), (6, side)])
    shut = P(30, 66, up=-0.03, pitch=6, arms=30)
    keys('Block', 0, 6, [(0, P()), (3, shut), (6, shut)])
    keys('HitLight', 0, 8, [(0, P()), (2, P(-20, 26, fwd=-0.05, pitch=-12, uneven=12, stem=-10)), (8, P())])
    keys('HitHeavy', 0, 14, [(0, P()), (3, P(-50, -20, up=0.05, fwd=-0.14, pitch=-26, yaw=16, uneven=26, stem=-24, arms=24)), (8, P(-20, 24, up=-0.05, fwd=-0.06)), (14, P())])
    keys('Interrupted', 0, 10, [(0, P()), (3, P(-30, 30, tilt=18, yaw=16, uneven=30)), (6, P(-12, 10, tilt=-10)), (10, P())])
    sag = lambda t: P(t * 1.5, 52, up=-0.1, pitch=24, tilt=t, uneven=16, arms=-14, stem=-10)
    keys('Stun', 0, 30, [(0, sag(8)), (15, sag(-8)), (30, sag(8))])
    keys('Death', 0, 30, [(0, P()), (8, P(-40, 40, up=-0.12, pitch=10, tilt=14, uneven=20)), (30, P(-90, -14, up=-0.58, pitch=-78, uneven=-12, stem=10, arms=20))])
    # Gathering itself the petals close to a bud; attacking they spring open, further than flat, baring the eye.
    bud = P(40, 72, up=0.02, pitch=-6, arms=26)
    bloom = lambda k: P(100 + 20 * k, -22, up=0.05, fwd=0.04, pitch=8, uneven=-8 * k, arms=-24, stem=10)
    for pre in ('', 'discompose.'):
        keys(pre + 'Windup', 0, 15, [(0, P()), (10, bud), (15, bud)])
        keys(pre + 'Strike', 0, 40, [(0, bud), (4, bloom(0)), (14, bloom(1)), (24, bloom(0)), (32, bloom(1)), (40, P(120))])
    keys('seek.Strike', 0, 45, [(0, P()), (5, bloom(0)), (16, bloom(1)), (27, bloom(0)), (36, bloom(1)), (45, P(120))])


PREVIEW_VIEW = {'ortho': 1.7, 'height': 0.85}
PREVIEW = [('Idle', 0), ('Idle', 40), ('Run', 0), ('Block', 6), ('discompose.Windup', 15), ('discompose.Strike', 4),
           ('seek.Strike', 16), ('DashForward', 6), ('DashSide', 6), ('HitHeavy', 3), ('Stun', 0), ('Death', 30)]
