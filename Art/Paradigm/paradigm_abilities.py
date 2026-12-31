# The Paradigm Caster's ability clips, <ability id>.<phase> (run by common/build_unit.py after paradigm.py, in the same
# namespace). They barely use their body: upright and still, small exact gestures with huge results. The body-wide moves
# are for what costs them most. spark (Jolt) and cataclysm are in paradigm.py. Spark (spark_orb) has none: it flies itself.
# A channel that lands before it runs (Glimpse, Withering End, Temporal Misalignment, True Inversion) is played by its
# Strike, as long as the channel and a way back out of it.

AHEAD, UP = (1, 0, 0.1), (0.2, 0, 1)      # ways the fingers point


def Q(f=0.0, u=-0.05, r=0.0, yaw=0, lean=2, tilt=0, cy=0, cl=4, look=0, nod=0, cock=0,
      LF=(0.06, -0.02, 0), RF=(-0.06, 0.02, 0), kL=(1, -0.1, 0), kR=(1, 0.1, 0), tL=None, tR=None,
      B=None, Bc=None, e=(-0.2, 1, -0.4), h=(0.3, 0.45, -1),
      R=None, Rc=None, eR=None, hR=None, L=None, Lc=None, eL=None, hL=None):
    """A pose from their stance. Hips: f / r / u, yaw, lean, tilt; chest on them: cy, cl; the head faces ahead, but for
    look (right), nod (down) and cock (to the side). LF / RF: the feet, tL / tR: where the toes point. R / L: a wrist from
    its own shoulder, in the world (1 = 1 m); Rc / Lc: from the top of the chest, in its frame. e: an elbow's pole, h: where
    the fingers point. B / Bc / e / h are for both arms alike, their r counted outward."""
    p = {'hips': {'off': V(f, r, u), 'yaw': yaw, 'lean': lean, 'tilt': tilt},
         'spine': {'yaw': cy, 'lean': cl},
         'head': {'yaw': -yaw - cy + look, 'lean': -lean - cl + nod + 4, 'tilt': -tilt + cock},
         'leg.L': (stance_foot('L', *LF), V(*kL)), 'leg.R': (stance_foot('R', *RF), V(*kR))}
    if tL: p['foot.L'] = {'dir': V(*tL)}
    if tR: p['foot.R'] = {'dir': V(*tR)}
    for side, out, world, chest, pole, aim in (('L', -1, L, Lc, eL, hL), ('R', 1, R, Rc, eR, hR)):
        both = lambda v: (v[0], out * v[1], v[2])
        pole, aim = pole or both(e), aim or both(h)
        if not world and not chest: world, chest = B and both(B), Bc and both(Bc)
        p['arm.' + side] = (V(*(chest or (0.12, out * 0.26, -0.4))), V(*pole))
        p['hand.' + side] = {'dir': V(*aim)}
        if world: p = reaching(p, side, V(*world), V(*pole))
    return p


def striding(k=1.0, **o):
    """Weight thrown forward over the left foot, the right leg trailing (k: how far)."""
    return Q(**{**dict(f=0.16 * k, u=-0.05 - 0.13 * k, lean=2 + 8 * k, LF=(0.06 + 0.32 * k, -0.03, 0), RF=(-0.06 - 0.26 * k, 0.04, 0),
                       tR=(0.8, 0.1, -0.32 - 0.25 * k)), **o})


def aloft(k=1.0, **o):
    """Off the ground (the battle lifts the model itself): feet together, toes down."""
    down = (1 - 0.7 * k, 0, -0.32 - 0.68 * k)
    return Q(**{**dict(u=-0.05 + 0.19 * k, LF=(0.06 - 0.04 * k, 0.03 * k, 0.1 * k), RF=(-0.06 + 0.0 * k, -0.03 * k, 0.1 * k), tL=down, tR=down), **o})


# ---------------------------------------------------------------- blasts

def mindshatter():      # an unseen skull closed between the hands, and wrenched apart
    hold = lambda k, s=0.0: Q(f=0.02, u=-0.07 - 0.03 * k, lean=4, cl=6 + 4 * k, nod=4 * k, B=(0.4, 0.06 - 0.2 * k + s, 0.14), e=(-0.1, 1, -0.7), h=(0.7, -0.35, 0.6))
    apart = lambda k=0.0: Q(f=-0.02, u=-0.08, lean=-2, cl=-6 - 3 * k, nod=-4, LF=(0.12, -0.03, 0), RF=(-0.12, 0.03, 0), B=(0.16, 0.44, 0.17), e=(-0.4, 0.6, -1), h=(0.4, 1, 0.5))
    flow('mindshatter.Windup', [(0, S()), (7, hold(0)), (20, hold(0.9))] + [(f, hold(1, 0.012 * (-1) ** f), 'even') for f in range(21, 28)])
    flow('mindshatter.Strike', [(0, hold(1)), (2, apart(), 'out'), (13, apart(1)), (28, S())])


def rift_line():      # fingertips find the seam before the chest; one hand cuts straight through it
    seam = Q(u=-0.06, nod=6, B=(0.3, -0.14, -0.16), e=(-0.1, 1, -0.2), h=(0.35, -1, 0.05))
    split = lambda k=0.0: Q(f=-0.03, u=-0.09, yaw=18 + 4 * k, cy=8, R=(-0.02 - 0.03 * k, 0.12, -0.12), eR=(-1, 0.6, -0.2), hR=(1, -0.1, 0.05), L=(0.38, 0.12, -0.14), hL=(0.6, 0.8, 0.1))
    cut = striding(yaw=-24, cy=-12, R=(0.53, -0.1, 0.0), hR=AHEAD, L=(-0.2, -0.3, -0.34), LF=(-0.24, -0.04, 0), RF=(0.36, 0.03, 0), tR=(0.95, 0, -0.32), tL=(0.8, -0.1, -0.5))
    flow('rift_line.Windup', [(0, S()), (7, seam), (12, seam), (18, split()), (21, split(1))])
    flow('rift_line.Strike', [(0, split(1)), (2, cut, 'in'), (10, cut), (20, S())])


def lance_of_destiny():      # a javelin drawn back further the longer it is charged, and the whole body thrown after it
    draw = lambda k: Q(f=-0.06 - 0.06 * k, u=-0.08 - 0.08 * k, yaw=30 + 14 * k, lean=-3 - 5 * k, cy=10 + 6 * k, cl=-2 - 8 * k, nod=-3,
                       LF=(0.24, -0.02, 0), RF=(-0.26, 0.05, 0), tR=(0.8, 0.5, -0.3), R=(-0.26 - 0.08 * k, 0.16, 0.2 + 0.06 * k), eR=(-0.3, 1, 0), hR=(0.2, -0.1, 1),
                       L=(0.48, 0.08, 0.06 + 0.1 * k), hL=(1, 0, 0.3 + 0.2 * k))
    over = striding(0.7, yaw=0, cl=6, R=(0.16, 0.06, 0.46), eR=(-0.4, 1, 0.2), hR=(0.7, 0, 0.7), L=(0.2, -0.24, -0.2))
    thrown = striding(1.15, yaw=-30, cy=-14, cl=14, R=(0.5, -0.1, 0.0), hR=(1, -0.1, -0.1), L=(-0.3, -0.24, -0.25))
    after = striding(1.2, yaw=-38, cy=-16, cl=20, R=(0.32, -0.2, -0.34), hR=(0.6, -0.4, -0.7), L=(-0.34, -0.22, -0.2))
    flow('lance_of_destiny.Windup', [(0, S()), (12, draw(0)), (60, draw(1), 'even')])
    flow('lance_of_destiny.Strike', [(0, draw(1)), (2, over, 'in'), (4, thrown, 'even'), (8, after, 'out'), (16, after), (30, S())])


def vipers():      # hunched over crossed arms, then flung open
    shut = lambda k: Q(u=-0.1 - 0.06 * k, lean=6 + 4 * k, cl=12 + 8 * k, nod=8 + 8 * k, Lc=(0.21, 0.09, -0.1), Rc=(0.27, -0.09, -0.15), e=(0.3, 1, -0.8), h=(-0.2, -0.6, 1))
    fling = lambda k=0.0: Q(u=-0.04, lean=-3, cl=-12 - 3 * k, nod=-6, LF=(0.1, -0.05, 0), RF=(-0.12, 0.05, 0), B=(0.05, 0.5, 0.1), e=(-0.6, 0.3, -1), h=(0.2, 1, 0.45))
    flow('vipers.Windup', [(0, S()), (4, Q(u=-0.08, cl=8, nod=5, L=(0.28, 0.06, -0.05), R=(0.36, 0.0, -0.2), h=(0.4, -0.4, 1))), (9, shut(0)), (21, shut(1))])
    flow('vipers.Strike', [(0, shut(1)), (2, fling(), 'out'), (11, fling(1)), (20, S())])


def spatial_ordinance():      # a hand to the sky, and dropped flat: there
    call = lambda k: Q(u=-0.03, lean=-1, cl=-3 - 2 * k, nod=-14 - 4 * k, R=(0.08, 0.04, 0.5), eR=(0, 1, 0.2), hR=(0.05, 0, 1))
    drop = Q(f=0.03, u=-0.1, yaw=-10, cl=10, nod=4, R=(0.48, -0.02, -0.14), eR=(-0.2, 1, 0.1), hR=(1, 0, 0))
    flow('spatial_ordinance.Windup', [(0, S()), (8, call(0), 'out'), (15, call(1))])
    flow('spatial_ordinance.Strike', [(0, call(1)), (3, drop, 'in'), (9, drop), (18, S())])


def splinters():      # two fingers flicked, like a dart
    cocked = Q(yaw=8, cy=4, R=(0.12, 0.1, 0.06), eR=(-0.4, 1, -0.7), hR=(-0.2, 0, 1))
    flick = Q(yaw=-8, cy=-6, R=(0.47, -0.04, 0.03), hR=(1, 0, -0.1))
    flow('splinters.Windup', [(0, S()), (6, cocked)])
    flow('splinters.Strike', [(0, cocked), (2, flick, 'in'), (6, flick), (13, S())])


def stutter():      # a snap of the hand at head height, a tilt of the head
    up = Q(R=(0.28, 0.02, 0.16), eR=(-0.2, 1, -0.7), hR=(-0.3, 0, 1))
    snap = Q(cock=14, nod=3, R=(0.4, -0.08, 0.2), eR=(-0.2, 1, -0.7), hR=(0.9, -0.3, -0.35))
    flow('stutter.Windup', [(0, S()), (3, up)])
    flow('stutter.Strike', [(0, up), (1, snap, 'even'), (7, snap), (14, S())])


# ---------------------------------------------------------------- channels

def glimpse_of_infinity():      # the face framed, the hands opened ahead; leaning into the beam as it pushes them back
    frame = Q(u=-0.07, nod=4, B=(0.27, -0.1, 0.18), e=(0, 1, -0.8), h=(-0.1, -0.15, 1))
    def beam(k, s=0.0):      # k: 0..1 of the channel; s: its shudder
        back = 0.12 - 0.2 * k
        return Q(f=0.1 + back, u=-0.16 - 0.03 * k + s, lean=12 + 3 * k, cl=8 + 3 * k, LF=(0.14 + back, -0.04, 0), RF=(-0.42 + back, 0.05, 0), tR=(0.8, 0.1, -0.5),
                 B=(0.44 - 0.04 * k, -0.1, 0.1 + s), e=(-0.1, 1, -0.5), h=(0.35, 0.45, 1))
    flow('glimpse_of_infinity.Windup', [(0, S()), (6, frame)])
    flow('glimpse_of_infinity.Strike', [(0, frame), (4, beam(0), 'out')] + [(f, beam((f - 4) / 71, 0.007 * (-1) ** (f // 3)), 'even') for f in range(6, 76, 3)]
         + [(76, beam(1)), (92, S())])


def withering_end():      # no windup: an arm held out, the hand curling shut on them, clenched for the last burst
    def curl(k, s=0.0):
        return Q(f=0.02 * k, u=-0.06 - 0.03 * k, yaw=-16, cy=-10, lean=3, cl=5 + 4 * k, nod=4 * k, LF=(-0.1, -0.03, 0), RF=(0.14, 0.02, 0),
                 R=(0.51 - 0.07 * k, -0.02 + s, 0.05), eR=(-0.1, 1, -0.3), hR=(0.35 + 0.5 * k, 0, 1 - 1.5 * k), Lc=(0.02, -0.3, -0.38), hL=(-0.1, -0.2, -1))
    clench = Q(f=-0.02, u=-0.12, yaw=2, lean=4, cl=8, nod=6, LF=(-0.1, -0.03, 0), RF=(0.14, 0.02, 0), R=(0.3, 0.02, -0.12), eR=(-0.6, 1, -0.4), hR=(0.7, -0.3, 0.5), Lc=(0.02, -0.3, -0.38))
    flow('withering_end.Strike', [(0, S()), (5, curl(0), 'out')] + [(f, curl((f - 5) / 68, 0.006 * (f / 73) * (-1) ** (f // 2)), 'even') for f in range(9, 74, 4)]
         + [(77, clench, 'in'), (84, clench), (96, S())])


def chronosphere():      # the arms go round against each other, slowly, like the hands of a clock
    def dial(a):
        t = math.radians(a)
        arm = lambda t: (0.24, 0.16 + 0.3 * math.sin(t), 0.02 + 0.36 * math.cos(t))
        aim = lambda t: (0.35, math.sin(t), math.cos(t))
        rf, rr, ru = arm(t); lf, lr, lu = arm(t + math.pi)
        (af, ar, au), (bf, br, bu) = aim(t), aim(t + math.pi)
        return Q(u=-0.05 + 0.012 * math.sin(t), lean=1, cl=1, nod=-3, LF=(0.05, -0.04, 0), RF=(-0.05, 0.04, 0), e=(-0.4, 1, -0.4), R=(rf, rr, ru), hR=(af, ar, au), L=(lf, -lr, lu), hL=(bf, -br, bu))
    flow('chronosphere.Windup', [(0, S()), (9, dial(0))])
    flow('chronosphere.Strike', [(0, dial(0))] + [(f, dial(540 * f / 75), 'even') for f in range(3, 76, 3)] + [(93, S())])


def true_inversion():      # palm over palm, turned until they have changed places
    def turn(a, s=1.0):
        t = math.radians(a); c, d = 0.11 * math.cos(t), 0.1 * math.sin(t)
        return Q(u=-0.06, cl=5, nod=8, e=(-0.2, 1, -0.3), Rc=(0.33 + d, 0.09, -0.2 + c), hR=(0.35, -1, 0), Lc=(0.33 - d, -0.09, -0.2 - c), hL=(0.35, 1, 0))
    flow('true_inversion.Windup', [(0, S()), (9, turn(0))])
    flow('true_inversion.Strike', [(0, turn(0))] + [(f, turn(180 * ease(f / 60)), 'even') for f in range(3, 61, 3)] + [(74, S())])


# ---------------------------------------------------------------- areas and control

def baneful_domain():      # a palm pressed to the ground, and the zone drawn up after it
    down = Q(f=-0.02, u=-0.4, yaw=-10, lean=44, cy=-6, cl=38, nod=30, LF=(0.26, -0.06, 0), RF=(-0.36, 0.05, 0.11), tR=(0.4, 0, -1), kR=(1, 0.1, -0.8),
             R=(0.1, 0.0, -0.52), eR=(-0.4, 1, 0.2), hR=(0.75, 0, -0.65), Lc=(0.22, -0.24, -0.22), hL=(0.5, 0.3, -0.8))
    halfway = Q(f=0.04, u=-0.2, yaw=-8, lean=14, cl=12, nod=6, LF=(0.22, -0.05, 0), RF=(-0.28, 0.05, 0), tR=(0.8, 0, -0.5), R=(0.4, 0.02, -0.32), eR=(-0.2, 1, 0), hR=(0.8, 0, -0.6))
    raised = Q(u=-0.05, yaw=-10, cl=0, nod=-4, LF=(0.1, -0.03, 0), RF=(-0.1, 0.03, 0), R=(0.42, 0.02, 0.14), eR=(-0.2, 1, -0.2), hR=(0.8, 0, -0.5))
    flow('baneful_domain.Windup', [(0, S()), (13, down), (21, down)])
    flow('baneful_domain.Strike', [(0, down), (4, down), (11, halfway, 'in'), (17, raised, 'out'), (22, raised), (32, S())])


def trammels():      # a net cast out low, and pulled tight
    cast = Q(f=0.05, u=-0.1, lean=6, cl=8, LF=(0.16, -0.03, 0), RF=(-0.14, 0.03, 0), B=(0.44, 0.08, -0.2), h=(1, 0.25, -0.1))
    pull = Q(f=-0.06, u=-0.2, lean=8, cl=12, LF=(0.16, -0.05, 0), RF=(-0.2, 0.05, 0), B=(0.2, -0.13, -0.4), e=(-0.8, 1, 0), h=(0.7, -0.4, -0.6))
    flow('trammels.Windup', [(0, S()), (8, cast, 'out'), (12, cast)])
    flow('trammels.Strike', [(0, cast), (3, pull, 'in'), (11, pull), (20, S())])


def scry():      # one hand over the eyes, the other passed slowly across the distance
    seek = lambda k: Q(u=-0.05, cl=2, look=-14 + 28 * k, Lc=(0.24, -0.09, 0.13), eL=(0.2, -1, -0.5), hL=(0.05, 1, 0.35), R=(0.44, -0.24 + 0.5 * k, 0.0), eR=(-0.2, 1, -0.5), hR=(1, -0.5 + k, 0.1))
    found = Q(u=-0.06, cl=5, look=6, Lc=(0.28, -0.2, -0.1), hL=(0.5, 0.3, 0.8), R=(0.5, 0.1, -0.08), hR=(1, 0.1, -0.1))
    flow('scry.Windup', [(0, S()), (6, seek(0)), (22, seek(0.85))])
    flow('scry.Strike', [(0, seek(0.85)), (5, found, 'out'), (12, found), (24, S())])


def amblivate():      # an open palm lifted, and let fall
    lift = lambda k: Q(u=-0.08 + 0.05 * k, yaw=-8, cl=6 - 6 * k, nod=4 - 10 * k, R=(0.42 - 0.03 * k, 0.0, -0.28 + 0.52 * k), eR=(-0.2, 1, -0.6), hR=(1, 0, -0.15 + 0.5 * k))
    fall = Q(u=-0.1, yaw=-8, cl=8, nod=6, R=(0.4, 0.0, -0.28), eR=(-0.2, 1, 0), hR=(0.7, 0, -0.8))
    flow('amblivate.Windup', [(0, S()), (6, lift(0)), (18, lift(0.55))])
    flow('amblivate.Strike', [(0, lift(0.55)), (4, lift(1), 'out'), (12, lift(1.03)), (15, fall, 'in'), (18, fall), (26, S())])


# ---------------------------------------------------------------- for allies

def reconstruct():      # pieces turned and fitted together between the hands, then pressed home
    def fit(d, t, close):
        return Q(u=-0.06, cl=6, nod=10, L=(0.33, 0.1 - 0.06 * close, -0.16 + d), R=(0.33, -0.1 + 0.06 * close, -0.16 - d), hL=(1, 0.5, t), hR=(1, -0.5, -t))
    press = Q(f=0.05, u=-0.08, lean=5, cl=6, LF=(0.14, -0.02, 0), RF=(-0.1, 0.02, 0), B=(0.5, -0.1, -0.06), h=(0.3, 0, 1))
    flow('reconstruct.Windup', [(0, S()), (5, fit(0.07, 0.7, 1.4)), (7, fit(0.07, 0.7, 1.4)), (10, fit(-0.06, -0.7, 1.0)), (12, fit(-0.06, -0.7, 1.0)), (15, fit(0.04, 0.5, 0.4)), (17, fit(0.04, 0.5, 0.4)), (21, fit(0, 0, 0))])
    flow('reconstruct.Strike', [(0, fit(0, 0, 0)), (4, press, 'out'), (11, press), (20, S())])


def regeneration_seal():      # a quick circle drawn with one finger, and a tap at its centre
    def ring(a, reach=0.42, r=0.11):
        t = math.radians(a)
        return Q(yaw=-8, cy=-4, R=(reach, r * math.sin(t), 0.02 + r * math.cos(t)), hR=AHEAD)
    flow('regeneration_seal.Windup', [(0, S()), (3, ring(0))] + [(f, ring((f - 3) * 60), 'even') for f in range(4, 10)])
    flow('regeneration_seal.Strike', [(0, ring(360)), (3, ring(0, 0.34, 0)), (5, ring(0, 0.52, 0), 'in'), (10, ring(0, 0.52, 0)), (18, S())])


def unmake_the_harm():      # a hand laid on it from afar, and the harm drawn out like a thread
    touch = Q(f=0.02, yaw=-14, cy=-8, R=(0.52, -0.02, 0.0), hR=AHEAD)
    drawn = lambda k: Q(f=0.02 - 0.05 * k, yaw=-14 + 26 * k, cy=-8 + 14 * k, nod=5 * k, R=(0.5 - 0.42 * k, 0.12 * k, 0.03 * k), eR=(-0.6 * k, 1, -0.2), hR=(1, -0.6 * k, 0.1 - 0.4 * k))
    away = Q(yaw=6, R=(0.12, 0.38, -0.3), hR=(0.3, 0.8, -0.6))
    flow('unmake_the_harm.Windup', [(0, S()), (6, touch)])
    flow('unmake_the_harm.Strike', [(0, touch), (3, touch), (20, drawn(1)), (24, away, 'out'), (27, away), (36, S())])


def minutes_turn_to_centuries():      # hands closing as slowly as they can, the head bowed over them
    close = lambda k: Q(u=-0.06 - 0.02 * k, cl=6 + 3 * k, nod=8 + 12 * k, B=(0.34, 0.08 - 0.27 * k, -0.12), e=(-0.1, 1, -0.4), h=(1, -0.12, 0.15))
    release = Q(u=-0.04, cl=1, nod=0, B=(0.4, 0.06, -0.08), h=(0.8, 0.5, 0.3))
    flow('minutes_turn_to_centuries.Windup', [(0, S()), (5, close(0)), (27, close(1), 'even')])
    flow('minutes_turn_to_centuries.Strike', [(0, close(1)), (4, release, 'out'), (8, release), (18, S())])


def scattersparks():      # a light underhand toss from an open palm
    low = Q(f=-0.02, u=-0.08, yaw=12, cy=6, R=(-0.1, 0.08, -0.46), eR=(-1, 0.6, 0), hR=(0.7, 0, -0.7))
    toss = Q(f=0.03, u=-0.04, yaw=-10, cy=-6, nod=-5, R=(0.44, 0.0, 0.1), hR=(0.7, 0, 0.75))
    flow('scattersparks.Windup', [(0, S()), (6, low), (9, low)])
    flow('scattersparks.Strike', [(0, low), (3, toss, 'out'), (8, toss), (16, S())])


def luminous_masses():      # cupped at the waist; the hands rise and part as the Sparks gather, then offer them
    hold = lambda k: Q(u=-0.1 + 0.06 * k, cl=8 - 6 * k, nod=14 - 14 * k, B=(0.3 + 0.06 * k, -0.18 + 0.24 * k, -0.34 + 0.34 * k), e=(-0.4, 1, -0.6), h=(0.9, -0.35 + 0.5 * k, 0.25 + 0.5 * k))
    offer = Q(f=0.05, u=-0.07, lean=5, cl=5, LF=(0.14, -0.02, 0), RF=(-0.1, 0.02, 0), B=(0.5, -0.06, -0.04), h=(1, 0.1, 0.25))
    flow('luminous_masses.Windup', [(0, S()), (8, hold(0)), (45, hold(1), 'even')])
    flow('luminous_masses.Strike', [(0, hold(1)), (4, offer, 'out'), (11, offer), (22, S())])


# ---------------------------------------------------------------- themselves

def flawed_divinity():      # lifted calmly off the ground, arms opening low, the chin up
    ready = Q(u=-0.09, cl=6, nod=6)
    rise = lambda k: aloft(k, lean=0, cl=4 - 8 * k, nod=-10 * k, B=(0.08, 0.14 + 0.18 * k, -0.46 + 0.1 * k), h=(0.35, 0.4 + 0.2 * k, -1 + 0.4 * k))
    flow('flawed_divinity.Windup', [(0, S()), (4, ready), (12, rise(0.6)), (30, rise(1))])
    flow('flawed_divinity.Strike', [(0, rise(1)), (8, rise(1.05)), (20, S())])


def rampant_divinity():      # the same taken by force: bent over a head that will not hold it, then broken open
    def clutch(k, s=0):
        return Q(u=-0.14 - 0.08 * k, r=0.004 * s, lean=10 + 5 * k, cl=14 + 10 * k, cy=3 * s, nod=16 + 6 * k, cock=3 * s, LF=(0.1, -0.05, 0), RF=(-0.12, 0.05, 0),
                 Bc=(0.14, 0.15, 0.08), e=(0.7, 1, -0.4), h=(-0.35, -0.12, 1))
    burst = lambda k=0.0: Q(f=0.05, u=-0.08, lean=-6, cl=-20 - 4 * k, nod=-20, LF=(0.12, -0.05, 0), RF=(-0.14, 0.05, 0), B=(-0.12, 0.47, 0.1), e=(-0.5, 0.3, -1), h=(-0.2, 1, 0.5))
    flow('rampant_divinity.Windup', [(0, S()), (7, clutch(0))] + [(f, clutch((f - 7) / 23, (-1) ** (f // 3)), 'even') for f in range(9, 31, 3)])
    flow('rampant_divinity.Strike', [(0, clutch(1, 1)), (3, burst(), 'out'), (15, burst(1)), (28, S())])


def lucidity():      # palms together, head bowed, lifted; opened, and set down gently
    pray = lambda k: aloft(k, lean=1, cl=4, nod=6 + 12 * k, B=(0.27, -0.215, -0.1), e=(-0.1, 1, -0.6), h=(0.25, 0, 1))
    open_ = aloft(0.6, lean=0, cl=-3, nod=-4, B=(0.22, 0.26, -0.28), h=(0.6, 0.7, 0.1))
    flow('lucidity.Windup', [(0, S()), (6, pray(0)), (14, pray(0.7)), (30, pray(1))])
    flow('lucidity.Strike', [(0, pray(1)), (6, open_, 'out'), (10, open_), (20, S())])


GAZE = dict(u=-0.03, lean=-2, cl=-5, eR=(0.1, 1, -0.2), hR=(0.15, -1, 0.15))

def peer_across_the_cosmos():      # the head tipped back, a hand to shade the eyes
    lift = Q(nod=4, Rc=(0.28, 0.2, 0.02), eR=(0.1, 1, -0.4), hR=(0.2, -0.7, 0.7))
    gaze = lambda k=0.0: Q(**GAZE, nod=-22 - 4 * k, Rc=(0.2, 0.15, 0.24))
    flow('peer_across_the_cosmos.Windup', [(0, S()), (6, lift)])
    flow('peer_across_the_cosmos.Strike', [(0, lift), (3, gaze(), 'out'), (20, gaze(1)), (33, S())])


def avert_your_gaze():      # no windup: the head turned away and down, the hand dropped from the face
    gaze = Q(**GAZE, nod=-14, Rc=(0.21, 0.15, 0.22))
    away = Q(u=-0.06, cl=7, look=-42, nod=16, R=(0.2, 0.18, -0.4), hR=(0.4, 0.4, -0.9))
    flow('avert_your_gaze.Strike', [(0, S()), (3, gaze, 'out'), (6, away, 'in'), (11, away), (20, S())])


def recollections_of_self():      # arms wrapped about themselves; then both pulled apart, and there are more of them
    def curl(k, s=0):
        return Q(u=-0.12 - 0.12 * k, r=0.004 * s, lean=6 + 8 * k, cl=12 + 12 * k, nod=10 + 14 * k, LF=(0.08, -0.03, 0), RF=(-0.08, 0.03, 0),
                 Lc=(0.17, 0.1, -0.13), Rc=(0.25, -0.1, -0.29), e=(0.5, 1, -0.6), h=(-0.25, -1, 0.1))
    torn = lambda k=0.0: Q(u=-0.06, lean=-2, cl=-10 - 3 * k, nod=-8, LF=(0.1, -0.05, 0), RF=(-0.12, 0.05, 0), B=(0.12, 0.49, -0.06), e=(-0.4, 0.4, -1), h=(0.3, 1, 0.15))
    flow('recollections_of_self.Windup', [(0, S()), (6, Q(u=-0.08, cl=8, nod=6, B=(0.34, -0.04, -0.2), h=(0.8, -0.5, 0.1))), (13, curl(0)), (30, curl(0.8))] + [(f, curl(0.8 + (f - 30) / 75, (-1) ** (f // 3)), 'even') for f in range(33, 46, 3)])
    flow('recollections_of_self.Strike', [(0, curl(1, -1)), (4, torn(), 'out'), (14, torn(1)), (28, S())])


# ---------------------------------------------------------------- close up

def overload():      # a glide in with one arm trailing, and an open palm driven into the chest
    ready = Q(f=-0.05, u=-0.14, yaw=24, lean=6, cy=12, cl=6, R=(-0.14, 0.12, -0.12), eR=(-1, 0.7, 0), hR=(0.3, 0, 1), L=(0.4, 0.06, -0.14), hL=AHEAD)
    glide = lambda k: Q(f=0.1, u=-0.1 + 0.02 * k, yaw=26, lean=14, cy=12, cl=8, LF=(0.24, -0.02, 0.05 + 0.03 * k), RF=(-0.4, 0.02, 0.1 + 0.04 * k), tL=(0.8, 0, -0.6), tR=(0.3, 0, -1),
                        R=(-0.4, 0.12, -0.2), eR=(-1, 0.4, 0), hR=(-0.6, 0.2, 0.5), L=(0.4, 0.04, -0.12), hL=AHEAD)
    palm = striding(1.1, yaw=-34, cy=-16, cl=8, LF=(-0.32, -0.05, 0), RF=(0.42, 0.03, 0), tR=(0.95, 0, -0.32), tL=(0.8, -0.1, -0.55), R=(0.53, -0.08, -0.06), hR=(0.3, 0, 1), L=(-0.36, -0.2, -0.2), hL=(-0.8, -0.3, -0.2))
    flow('overload.Windup', [(0, S()), (8, ready), (12, ready)])
    flow('overload.Dash', [(0, ready), (2, glide(0), 'out'), (6, glide(1))])
    flow('overload.Strike', [(0, glide(1)), (2, palm, 'in'), (12, palm), (24, S())])


def wild_swing():      # all composure gone: an overhand swing that all but topples them
    rear = lambda k: Q(f=-0.1, r=0.03, u=-0.08, yaw=34 + 6 * k, lean=-6, tilt=6, cy=16, cl=-6 - 4 * k, nod=4, cock=8, LF=(0.16, -0.08, 0.05), RF=(-0.2, 0.08, 0), tL=(0.9, -0.2, 0.1),
                       R=(-0.24, 0.2, 0.3), eR=(-0.4, 1, 0.3), hR=(-0.5, 0.2, 0.8), L=(0.2, -0.38, 0.02), hL=(0.4, -0.8, 0.5))
    over = striding(0.7, yaw=-5, tilt=-4, R=(0.3, 0.02, 0.38), eR=(0, 1, 0.3), hR=(0.9, 0, 0.3), L=(-0.1, -0.44, 0.0), hL=(-0.2, -1, 0.3))
    down = striding(1.25, yaw=-42, tilt=-8, cy=-20, cl=26, nod=6, R=(0.3, -0.28, -0.32), eR=(-0.2, 1, 0), hR=(0.4, -0.6, -0.7), L=(-0.4, -0.28, 0.0), hL=(-0.8, -0.5, 0.3))
    topple = Q(f=0.3, u=-0.16, yaw=-52, lean=26, tilt=-8, cy=-18, cl=24, nod=14, LF=(0.44, -0.03, 0), RF=(0.0, 0.1, 0.16), tR=(0.4, 0.2, -0.9), R=(0.16, -0.24, -0.42), hR=(0.1, -0.5, -0.8), L=(-0.26, -0.42, 0.12), hL=(-0.5, -0.9, 0.3))
    catch = Q(f=0.16, u=-0.2, yaw=-12, lean=14, cl=14, nod=8, LF=(0.36, -0.06, 0), RF=(0.04, 0.1, 0), R=(0.24, 0.16, -0.38), L=(0.06, -0.34, -0.32))
    flow('wild_swing.Windup', [(0, S()), (9, rear(0)), (14, rear(1))])
    flow('wild_swing.Strike', [(0, rear(1)), (2, over, 'in'), (4, down, 'even'), (9, topple), (14, catch), (26, S())])


ABILITIES = [mindshatter, rift_line, lance_of_destiny, vipers, spatial_ordinance, splinters, stutter,
             glimpse_of_infinity, withering_end, chronosphere, true_inversion,
             baneful_domain, trammels, scry, amblivate,
             reconstruct, regeneration_seal, unmake_the_harm, minutes_turn_to_centuries, scattersparks, luminous_masses,
             flawed_divinity, rampant_divinity, lucidity, peer_across_the_cosmos, avert_your_gaze, recollections_of_self,
             overload, wild_swing]
