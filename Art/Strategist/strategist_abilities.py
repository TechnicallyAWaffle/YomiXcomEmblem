# The Strategist's ability clips, <ability id>.<phase> (run by common/build_unit.py after strategist.py, in the same
# namespace). A ruler who hardly moves: the scepter and one free hand do the work, the body stays upright, and only the
# largest abilities make them bend. The five Makina are built by the scepter, each finish showing what the machine does.
# Conform and Travel Along Axes have none: only allies they are lent to use them.
# Gift of Thought, Dictation and Spatial Chrysalis land, then channel: their Strike is the whole channel (2.5 s) and 15
# frames back to rest.

BUTT = Vector((GX, 0.92, GZ))      # the scepter's foot, at rest


def N(f=0.0, u=-0.03, r=0.0, yaw=10, lean=1, tilt=0, cy=-5, cl=2, look=0, nod=0, cock=0,
      LF=(0.08, -0.03, 0), RF=(-0.08, 0.03, 0), kL=(1, -0.1, 0), kR=(1, 0.1, 0), tL=None, tR=None,
      R=None, st=(0.04, 0, 1), hR=(1, 0, -0.3), eR=(-0.3, 1, 0), L=None, hL=(-0.2, 0.6, -1), eL=None, on=None):
    """A pose from the measured stance S(). Hips: f / r / u, yaw, lean, tilt; chest on them: cy, cl; the head faces ahead,
    but for look, nod, cock. LF / RF: the feet, tL / tR: where the toes point. R: the right wrist from its own shoulder, in
    the world (None: at rest), the scepter's head toward st, the hand near hR. L: the left wrist likewise, its fingers
    toward hL (None: behind the back). on: instead, the left hand holds the scepter that far up it from the right."""
    chest = char_rot(yaw, lean, tilt) @ char_rot(cy, cl)
    into = chest.inverted()
    bones = rig_obj().data.bones
    shoulder = lambda s: bones['upper_arm.' + s].head_local - bones['spine'].tail_local
    staff = V(*st).normalized()
    grip = shoulder('R') + into @ V(*R) if R else V(0.17, 0.14, -0.46)
    p = {'hips': {'off': V(f, r, u), 'yaw': yaw, 'lean': lean, 'tilt': tilt},
         'spine': {'yaw': cy, 'lean': cl},
         'head': {'yaw': -yaw - cy + look, 'lean': -lean - cl + nod, 'tilt': -tilt + cock},
         'leg.L': (stance_foot('L', *LF), V(*kL)), 'leg.R': (stance_foot('R', *RF), V(*kR)),
         'arm.R': (grip, V(*eR)), 'hand.R': {'dir': V(*hR), 'blade': staff}}
    if on is not None:
        p['arm.L'] = (grip + into @ (staff * on), V(*(eL or (-0.2, -1, -0.6))))
        p['hand.L'] = {'dir': V(*hR), 'blade': staff}
    else:
        p['arm.L'] = (shoulder('L') + into @ V(*L), V(*(eL or (-0.2, -1, -0.6)))) if L else (V(-0.16, -0.1, -0.5), V(*(eL or (0, -1, 0.3))))
        point = V(*hL).normalized()                                   # the thumb: ahead of a hand hanging, over one held out
        thumb = V(1, 0, 0) * -point.z + V(0, 0, 1) * math.sqrt(max(0.0, 1 - point.z * point.z))
        thumb -= point * point.dot(thumb)
        p['hand.L'] = {'dir': point, 'blade': (thumb if thumb.length > 0.1 else V(1, 0, 0)).normalized()}
    if tL: p['foot.L'] = {'dir': V(*tL)}
    if tR: p['foot.R'] = {'dir': V(*tR)}
    return p


def staffed(**k):
    """N(), the right hand raised or lowered until the scepter's foot stands on the floor."""
    p = N(**k)
    rest = rig_obj().data.bones
    for _ in range(3):
        solve(p)
        w = CFG['world']
        z = (w['hand.R'] @ rest['hand.R'].matrix_local.inverted() @ BUTT).z
        into = (w['spine'].to_3x3() @ rest['spine'].matrix_local.to_3x3().inverted()).inverted()
        p['arm.R'] = (p['arm.R'][0] + into @ V(0, 0, 0.005 - z), p['arm.R'][1])
    return p


AT_REST = {'arm.L': (V(-0.16, -0.1, -0.5), V(0, -0.28, 0)), 'arm.R': (V(0.17, 0.14, -0.46), V(0.08, 0.12, 0))}   # wrist, and the way round

def act(name, frames):
    """flow(), with a hand that leaves its place at rest, or goes back to it, led out round the body and the legs."""
    def path(p, a, b, t):
        p = dict(p)
        for arm, (rest, way) in AT_REST.items():
            if ((a[arm][0] - rest).length < 1e-4) != ((b[arm][0] - rest).length < 1e-4):
                p[arm] = (p[arm][0] + way * math.sin(math.pi * t), p[arm][1])
        return p
    flow(name, frames, path=path)


POINT = dict(hR=(0.3, 0, -1), eR=(0, 1, -0.5))      # a hand that levels the scepter at something


# ---------------------------------------------------------------- the Makina

def termouls_monolith():      # raised overhead, and brought down like the thing itself
    up = N(u=-0.01, yaw=5, lean=-2, cl=-4, nod=-6, R=(0.12, -0.08, 0.43), st=(0.02, 0, 1), hR=(0.5, 0, 1), eR=(0, 1, 0), L=(0.46, 0.06, -0.06), hL=(1, 0, 0.2))
    down = staffed(f=0.08, u=-0.2, yaw=0, cy=0, lean=12, cl=16, nod=4, LF=(0.24, -0.06, 0), RF=(-0.26, 0.06, 0.02), tR=(0.8, 0.2, -0.45),
                   R=(0.4, -0.1, -0.2), st=(0.1, 0, 1), L=(0.12, -0.42, -0.24), hL=(0.2, -1, -0.2))
    act('termouls_monolith.Windup', [(0, N()), (14, up), (22, up)])
    act('termouls_monolith.Strike', [(0, up), (4, down, 'in'), (17, down), (30, N())])


def karraerms_hedron():      # drawn back at the hip and swept forward in a long arc: sent on its way
    back = N(f=-0.04, u=-0.09, yaw=48, cy=8, lean=2, LF=(0.16, -0.05, 0), RF=(-0.16, 0.05, 0), R=(-0.12, 0.26, -0.4), st=(-0.75, 0.6, 0.25), hR=(0.2, 0.3, -1), eR=(-1, 0.6, 0),
             L=(0.42, 0.0, -0.18), hL=(1, 0, 0))
    mid = N(f=0.02, u=-0.1, yaw=12, cy=0, lean=6, LF=(0.22, -0.05, 0), RF=(-0.18, 0.05, 0), R=(0.34, 0.26, -0.26), st=(0.75, 0.65, 0.12), hR=(0.3, 0.2, -1), eR=(0, 1, -0.4), L=(0.1, -0.36, -0.36), hL=(-0.2, -0.5, -1))
    sent = N(f=0.08, u=-0.12, yaw=-22, cy=-8, lean=8, cl=6, LF=(0.28, -0.05, 0), RF=(-0.22, 0.05, 0), tR=(0.85, 0.1, -0.4), R=(0.5, -0.08, -0.06), st=(1, -0.22, 0.2), **POINT, L=(-0.14, -0.34, -0.36), hL=(-0.6, -0.4, -1))
    act('karraerms_hedron.Windup', [(0, N()), (10, back), (15, back)])
    act('karraerms_hedron.Strike', [(0, back), (3, mid, 'in'), (7, sent, 'out'), (18, sent), (31, N())])


def monge_amperes_perfection():      # held out level, and drawn in to the chest with whatever the free hand has closed on
    out = N(f=0.03, u=-0.06, yaw=4, cy=0, lean=3, R=(0.45, -0.12, -0.16), st=(0.1, -1, 0.06), hR=(1, 0, -0.1), eR=(0, 1, -0.5), L=(0.5, 0.12, 0.05), hL=(1, 0.1, 0.4))
    drawn = N(f=-0.05, u=-0.1, yaw=4, cy=0, lean=-2, cl=6, nod=10, R=(0.23, -0.08, -0.32), st=(0.1, -1, 0.06), hR=(1, 0, -0.1), eR=(-0.6, 1, -0.4), L=(0.26, 0.12, -0.08), hL=(0.3, 0.4, 1))
    act('monge_amperes_perfection.Windup', [(0, N()), (9, out), (15, out)])
    act('monge_amperes_perfection.Strike', [(0, out), (11, drawn), (18, drawn), (31, N())])


def schalys_convextion():      # once round overhead, then set down, the free palm holding everything under it down
    def round_(a):
        t = math.radians(a)
        return N(u=-0.02, yaw=6, cy=0, lean=-2, cl=-3, nod=-6, R=(0.12, -0.04, 0.45), st=(-0.85 * math.cos(t), -0.85 * math.sin(t), 0.6), hR=(0, 0, 1), eR=(0.2, 1, 0), L=(0.2, -0.4, -0.2), hL=(0.5, -0.8, 0))
    press = staffed(u=-0.14, yaw=14, lean=8, cl=8, nod=8, LF=(0.18, -0.06, 0), RF=(-0.16, 0.05, 0), R=(0.28, 0.02, -0.36), L=(0.34, -0.06, -0.4), hL=(1, 0, 0.1))
    act('schalys_convextion.Windup', [(0, N()), (4, round_(0))] + [(4 + i, round_(36 * i), 'even') for i in range(1, 11)] + [(16, round_(360))])
    act('schalys_convextion.Strike', [(0, round_(0)), (6, press, 'in'), (18, press), (31, N())])


def fleuroes_dynamis():      # turned in both hands before the face; one sharp tap, and it is wound up
    def turn(a, k=0.0):
        t = math.radians(a)
        return N(u=-0.03, yaw=2, cy=0, lean=1, cl=5, nod=6, R=(0.36, -0.21, -0.24 + 0.05 * k), st=(0.07 * math.cos(t), 0.07 * math.sin(t), 1), hR=(1, 0.5 * math.sin(t), -0.1), eR=(-0.2, 1, -0.6), on=0.2)
    tap = staffed(u=-0.07, yaw=2, cy=0, lean=3, cl=8, nod=8, R=(0.34, -0.2, -0.36), st=(0.02, 0, 1), on=0.2, eR=(-0.2, 1, -0.6))
    lift = N(u=-0.03, yaw=2, cy=0, lean=1, cl=5, nod=6, R=(0.35, -0.2, -0.32), st=(0.02, 0, 1), on=0.2, eR=(-0.2, 1, -0.6))
    act('fleuroes_dynamis.Windup', [(0, N()), (6, turn(0))] + [(f, turn(24 * (f - 6)), 'even') for f in range(8, 20, 2)] + [(21, turn(360, 1))])
    act('fleuroes_dynamis.Strike', [(0, turn(360, 1)), (2, tap, 'in'), (4, lift, 'out'), (6, tap, 'in'), (13, tap), (24, N())])


# ---------------------------------------------------------------- the scepter's three words, each from where the last left it

FLICK = dict(yaw=2, cy=-8, u=-0.05, R=(0.42, -0.16, -0.08), st=(0.75, -0.8, 0.45), hR=(0.3, 0, -1), eR=(0, 1, -0.4))
SWEPT = dict(yaw=22, cy=6, u=-0.07, lean=3, look=-32, nod=-4, R=(0.4, 0.2, -0.14), st=(0.12, 1, 0.25), hR=(0.6, 0.1, -1), eR=(-0.2, 1, -0.4))

def scepter_of_tyranny():      # pointed at them, then flicked aside: a piece moved
    aim = N(yaw=22, u=-0.06, R=(0.4, -0.08, -0.12), st=(1, 0.05, 0.2), **POINT)
    act('scepter_of_tyranny.Windup', [(0, N()), (7, aim), (10, aim)])
    act('scepter_of_tyranny.Strike', [(0, aim), (3, N(**FLICK), 'out'), (8, N(**FLICK)), (17, N())])


def scepter_of_neglect():      # a backhand across, without so much as a look
    across = N(yaw=-14, cy=-10, u=-0.06, look=10, R=(0.3, -0.34, -0.12), st=(0.25, -1, 0.3), hR=(0.4, 0, -1), eR=(0.2, 1, -0.3))
    through = N(yaw=6, cy=0, u=-0.07, look=-12, R=(0.48, -0.02, -0.06), st=(0.45, 0.05, 1), hR=(1, 0, -0.4), eR=(0, 1, -0.5))
    act('scepter_of_neglect.Windup', [(0, N(**FLICK)), (7, across), (10, across)])
    act('scepter_of_neglect.Strike', [(0, across), (2, through, 'in'), (5, N(**SWEPT), 'out'), (10, N(**SWEPT)), (19, N())])


def scepter_of_insanity():      # a step in, the gem put to their face
    draw = N(f=-0.05, u=-0.09, yaw=40, cy=6, lean=0, nod=4, LF=(0.12, -0.05, 0), RF=(-0.18, 0.05, 0), R=(-0.02, 0.06, -0.24), st=(1, -0.04, 0.22), hR=(0.3, 0, -1), eR=(-1, 0.7, 0))
    thrust = N(f=0.16, u=-0.16, yaw=-18, cy=-6, lean=12, cl=10, nod=6, LF=(0.42, -0.05, 0), RF=(-0.22, 0.05, 0), tR=(0.75, 0.1, -0.55), R=(0.53, -0.06, 0.02), st=(1, -0.04, 0.1), **POINT)
    act('scepter_of_insanity.Windup', [(0, N(**SWEPT)), (7, draw), (10, draw)])
    act('scepter_of_insanity.Strike', [(0, draw), (3, thrust, 'in'), (11, thrust), (22, N())])


# ---------------------------------------------------------------- others, put where they are wanted

def wrinkles_of_reality():      # a fold of the air gripped, twisted and pulled aside like cloth
    grip = N(yaw=14, u=-0.05, lean=3, L=(0.5, 0.1, 0.0), hL=(1, 0.1, 0.1))
    twist = N(yaw=16, u=-0.07, lean=4, L=(0.42, 0.12, -0.04), hL=(0.7, 0.8, -0.3))
    pull = N(yaw=-14, cy=-12, u=-0.09, lean=2, tilt=-4, look=6, L=(0.14, -0.48, -0.08), hL=(0.4, -1, 0.1), eL=(-0.6, -1, -0.6))
    act('wrinkles_of_reality.Windup', [(0, N()), (5, grip, 'out'), (9, twist), (10, twist)])
    act('wrinkles_of_reality.Strike', [(0, twist), (5, pull, 'in'), (12, pull), (22, N())])


def two_fitted_warp():      # two fingers, and nothing else
    act('two_fitted_warp.Windup', [(0, N()), (4, N(L=(0.32, 0.04, -0.14), hL=(0.8, 0.5, 0.2)), 'out')])
    off = N(L=(0.42, -0.24, 0.02), hL=(0.8, -0.8, 0.5))
    act('two_fitted_warp.Strike', [(0, N(L=(0.32, 0.04, -0.14), hL=(0.8, 0.5, 0.2))), (2, off, 'out'), (6, off), (14, N())])


def supersede():      # the hand and the scepter held apart, then passed across each other
    apart = N(yaw=2, cy=0, u=-0.05, R=(0.3, 0.3, -0.16), st=(0.15, 0.35, 1), eR=(-0.4, 1, -0.5), L=(0.3, -0.34, -0.1), hL=(0.8, -0.4, 0.5))
    crossed = N(yaw=2, cy=0, u=-0.07, lean=3, cl=5, R=(0.44, -0.26, -0.18), st=(0.15, -0.35, 1), eR=(0, 1, -0.5), L=(0.28, 0.24, -0.04), hL=(0.6, 0.9, 0.3), eL=(0.2, -1, -0.4))
    act('supersede.Windup', [(0, N()), (6, apart, 'out')])
    act('supersede.Strike', [(0, apart), (4, crossed, 'in'), (9, crossed), (18, N())])


def theory_of_displacement():      # two things at arm's length, brought together
    wide = N(yaw=2, cy=0, u=-0.04, lean=-1, cl=-3, R=(0.14, 0.46, -0.1), st=(0.05, 0.1, 1), eR=(-0.6, 1, -0.4), L=(0.14, -0.48, -0.06), hL=(0.6, -1, 0.3), eL=(-0.6, -1, -0.4))
    met = N(yaw=2, cy=0, f=0.03, u=-0.09, lean=5, cl=8, nod=4, R=(0.42, -0.15, -0.14), st=(0.1, 0, 1), eR=(-0.2, 1, -0.4), L=(0.42, 0.12, -0.1), hL=(0.9, 0.3, 0.3), eL=(-0.2, -1, -0.4))
    act('theory_of_displacement.Windup', [(0, N()), (7, wide, 'out'), (10, wide)])
    act('theory_of_displacement.Strike', [(0, wide), (4, met, 'in'), (11, met), (20, N())])


# ---------------------------------------------------------------- and themselves

def cross_beyond_thresholds():      # a doorway drawn on the air, and one step through it
    draw = lambda r, z: N(yaw=20, u=-0.04, R=(0.42, 0.02 + 0.16 * r, -0.14 + 0.1 * z), st=(1, 0.2 * r - 0.15, 0.15 + 0.6 * z), **POINT)
    step = staffed(f=0.12, u=-0.12, yaw=-8, cy=0, lean=6, LF=(0.38, -0.02, 0), RF=(-0.2, 0.04, 0), tR=(0.8, 0.1, -0.5), R=(0.3, 0.02, -0.34), st=(0.12, 0, 1))
    act('cross_beyond_thresholds.Windup', [(0, N()), (4, draw(-1, 0)), (6, draw(-1, 1), 'even'), (8, draw(1, 1), 'even'), (10, draw(1, 0), 'even')])
    act('cross_beyond_thresholds.Strike', [(0, draw(1, 0)), (4, step, 'out'), (9, step), (19, N())])


def stride_in_unison():      # everyone gathered in with one arm, then one long stride for them all
    sweep = lambda L, hL, **k: N(u=-0.05, L=L, hL=hL, **k)
    gather = [(0, N()), (5, sweep((0.42, 0.2, -0.06), (1, 0.6, 0.1), yaw=14)), (10, sweep((0.44, -0.24, 0.0), (0.9, -0.5, 0.1), yaw=2), 'even'), (15, sweep((0.02, -0.52, -0.04), (0.1, -1, 0.1), yaw=-14, eL=(-0.8, -1, -0.4)), 'out'),
              (18, sweep((0.02, -0.52, -0.04), (0.1, -1, 0.1), yaw=-14, eL=(-0.8, -1, -0.4)))]
    stride = staffed(f=0.16, u=-0.17, yaw=-12, cy=2, lean=5, cl=3, nod=-3, LF=(0.46, -0.02, 0), RF=(-0.3, 0.04, 0), tR=(0.7, 0.1, -0.6), R=(0.44, -0.02, -0.26), st=(0.08, 0, 1), L=(-0.14, -0.3, -0.4), hL=(-0.6, -0.4, -1))
    act('stride_in_unison.Windup', gather)
    act('stride_in_unison.Strike', [(0, gather[-1][1]), (4, stride, 'out'), (11, stride), (22, N())])


# ---------------------------------------------------------------- on someone

def actualize():      # a palm raised, a fist to break them, and the hand opened again to give them their shield
    palm = lambda k: N(yaw=4, u=-0.04, L=(0.36 + 0.06 * k, 0.04, -0.12 + 0.18 * k), hL=(0.8 - 0.2 * k, 0, 0.6 + 0.3 * k), nod=-3 * k)
    fist = N(yaw=6, cy=-2, u=-0.1, lean=4, cl=8, nod=6, R=(0.3, -0.1, -0.44), L=(0.26, 0.06, -0.16), hL=(0.2, 0.3, 1))
    give = N(yaw=0, u=-0.05, lean=3, L=(0.5, 0.04, -0.03), hL=(1, 0, 0.25))
    act('actualize.Windup', [(0, N()), (8, palm(0)), (20, palm(1)), (24, palm(1))])
    act('actualize.Strike', [(0, palm(1)), (3, fist, 'in'), (8, fist), (13, give, 'out'), (18, give), (29, N())])


def compression():      # something between the hands that would rather not be made smaller
    def press(k, shake=0.0):
        return N(yaw=2, cy=0, u=-0.06 - 0.06 * k, lean=4 + 3 * k, cl=8 + 6 * k, nod=4, R=(0.38, 0.08 - 0.2 * k + shake, -0.18 - 0.04 * k), st=(0.05, 0.12, 1), hR=(1, -0.3, -0.1), eR=(-0.2, 1, -0.1),
                 L=(0.38, -0.08 + 0.2 * k + shake, -0.18 - 0.04 * k), hL=(1, 0.3, 0.1), eL=(-0.2, -1, -0.1))
    act('compression.Windup', [(0, N()), (5, press(0))] + [(f, press((f - 5) / 13, 0.008 * (-1) ** f), 'even') for f in range(6, 16)])
    act('compression.Strike', [(0, press(10 / 13)), (2, press(1.2), 'in'), (7, press(1.15)), (18, N())])


def madness():      # their own brow laid to the scepter; then the head comes up, and it is somebody else's
    bow = lambda k: N(yaw=6, cy=0, u=-0.05 - 0.02 * k, lean=2, cl=8 + 3 * k, nod=18 + 4 * k, R=(0.33, -0.2, -0.36), st=(0, -0.08, 1), eR=(-0.2, 1, -0.5), on=0.2)
    stare = N(f=0.03, yaw=6, cy=0, u=-0.05, lean=4, cl=6, nod=-8, cock=9, R=(0.42, 0.04, -0.22), st=(0.5, -0.06, 0.87), eR=(-0.2, 1, -0.5), L=(0.1, -0.24, -0.45), hL=(0.4, -0.4, -1))
    act('madness.Windup', [(0, N()), (8, bow(0)), (15, bow(1))])
    act('madness.Strike', [(0, bow(1)), (3, stare, 'in'), (19, stare), (32, N())])


TEMPLE = dict(L=(0.12, 0.05, 0.16), hL=(0.0, 1, 0.15), eL=(0.2, -1, -0.4))

def second_mind():      # a thought taken from the temple and handed over
    act('second_mind.Windup', [(0, N()), (4, N(nod=4, cock=-4, **TEMPLE), 'out')])
    point = N(yaw=16, lean=2, L=(0.52, 0.06, 0.04), hL=(1, 0, 0))
    act('second_mind.Strike', [(0, N(nod=4, cock=-4, **TEMPLE)), (4, point, 'in'), (12, point), (22, N())])


def mindmeld():      # wiped clean, slowly, with the flat of the hand
    start = N(yaw=16, L=(0.38, 0.24, 0.02), hL=(0.6, 0.5, 0.9))
    done = N(yaw=-4, look=-6, L=(0.36, -0.36, 0.02), hL=(0.6, -0.4, 0.9))
    act('mindmeld.Windup', [(0, N()), (4, start, 'out')])
    act('mindmeld.Strike', [(0, start), (12, done), (16, done), (27, N())])


def wrathful_reflection():      # the scepter snapped upright at arm's length: look at yourself
    up = lambda k: N(f=0.02 * k, yaw=-6, cy=-4, u=-0.06 - 0.03 * k, lean=3 + 2 * k, LF=(0.16, -0.04, 0), RF=(-0.14, 0.04, 0), R=(0.46 + 0.05 * k, -0.2, -0.08), st=(-0.04 * k, 0, 1), eR=(0, 1, -0.4))
    act('wrathful_reflection.Windup', [(0, N()), (4, up(0), 'out'), (6, up(0))])
    act('wrathful_reflection.Strike', [(0, up(0)), (2, up(1.4), 'out'), (5, up(0.9)), (11, up(1)), (20, N())])


def locus_of_attention():      # levelled at one of them, and left there
    level = lambda k: N(yaw=26, cy=2, u=-0.02, lean=-1, nod=-7, R=(0.5, -0.06, -0.03), st=(1, 0.0, 0.08 + 0.12 * k), **POINT)
    act('locus_of_attention.Windup', [(0, N()), (6, level(1), 'out')])
    act('locus_of_attention.Strike', [(0, level(1)), (3, level(0)), (18, level(0)), (29, N())])


# ---------------------------------------------------------------- over the ground

def obstruction():      # low across the body, then hauled up with a wall on the end of it
    low = N(u=-0.24, yaw=2, cy=0, lean=14, cl=14, nod=6, LF=(0.16, -0.08, 0), RF=(-0.14, 0.08, 0), R=(0.3, -0.06, -0.42), st=(0.08, -1, 0.0), hR=(0.6, 0, -1), eR=(-0.4, 1, 0), on=0.42)
    half = N(u=-0.1, yaw=2, cy=0, lean=5, cl=2, LF=(0.16, -0.08, 0), RF=(-0.14, 0.08, 0), R=(0.42, -0.06, -0.1), st=(0.08, -1, 0.0), hR=(1, 0, 0), eR=(-0.2, 1, -0.4), on=0.42)
    high = N(u=-0.01, yaw=2, cy=0, lean=-3, cl=-6, nod=-6, LF=(0.16, -0.08, 0), RF=(-0.14, 0.08, 0), R=(0.26, -0.04, 0.38), st=(0.08, -1, 0.0), hR=(0.5, 0, 1), eR=(0.2, 1, -0.2), on=0.42)
    act('obstruction.Windup', [(0, N()), (11, low), (15, low)])
    act('obstruction.Strike', [(0, low), (3, half, 'in'), (7, high, 'out'), (14, high), (26, N())])


def strange_axis():      # turned head down, and a line cut across the ground with it
    cut = lambda r: N(yaw=20 + 26 * r, cy=2 + 4 * r, u=-0.1, lean=9, cl=9, nod=8, look=8 * r, LF=(0.18, -0.07, 0), RF=(-0.16, 0.07, 0), R=(0.36, 0.02 + 0.16 * r, -0.28), st=(0.62, 0.55 * r, -0.72), hR=(0.7, 0, 0.7), eR=(-0.3, 1, 0.2))
    turn = N(yaw=30, cy=4, u=-0.05, lean=3, R=(0.4, 0.14, -0.16), st=(1, 0.45, 0.1), hR=(0.5, 0, 0.2), eR=(-0.3, 1, 0))
    act('strange_axis.Windup', [(0, N()), (6, turn), (12, cut(1)), (15, cut(1))])
    act('strange_axis.Strike', [(0, cut(1)), (9, cut(-1)), (14, cut(-1)), (20, turn), (30, N())])


def unstable_axis():      # rolled between the palms, faster and faster; then the hand comes away and it stands there
    def roll(t, k=0.05):
        s = math.sin(t)
        return N(yaw=2, cy=0, u=-0.05, lean=3, cl=5, nod=6, R=(0.36 + k * s, -0.19, -0.3), st=(0.02, 0, 1), hR=(1, 0.7 * s, -0.1), eR=(-0.2, 1, -0.5), L=(0.4 - k * s, 0.15, -0.24), hL=(1, 0.2 - 0.3 * s, 0.1), eL=(-0.2, -1, -0.4))
    go = staffed(yaw=2, cy=0, u=-0.05, lean=1, nod=2, R=(0.36, -0.12, -0.34), st=(0.02, 0, 1), eR=(-0.2, 1, -0.5), L=(0.28, -0.38, 0.0), hL=(0.7, -0.7, 0.6))
    act('unstable_axis.Windup', [(0, N()), (5, roll(0))] + [(f, roll(0.55 * (f - 5) + 0.02 * (f - 5) ** 2), 'even') for f in range(6, 22)])
    act('unstable_axis.Strike', [(0, roll(0.55 * 16 + 0.02 * 256)), (3, go, 'out'), (11, go), (21, N())])


def suppress_reality():      # both arms up, and nothing moves; both down, and there is nothing
    up = lambda k: N(u=-0.01, yaw=0, cy=0, lean=-2, cl=-5, nod=-10, R=(0.16, 0.12, 0.42 * k), st=(0.02, 0.08, 1), hR=(0.6, 0, 1), eR=(0, 1, -0.1), L=(0.16, -0.14, 0.44 * k), hL=(0.2, -0.1, 1), eL=(0, -1, -0.1))
    end = staffed(u=-0.17, yaw=0, cy=0, lean=8, cl=12, nod=22, LF=(0.14, -0.07, 0), RF=(-0.12, 0.07, 0), R=(0.26, 0.1, -0.34), st=(0.04, 0.03, 1), L=(0.18, -0.2, -0.44), hL=(0.4, -0.2, -1))
    act('suppress_reality.Windup', [(0, N()), (14, up(1)), (21, up(1))])
    act('suppress_reality.Strike', [(0, up(1)), (3, end, 'in'), (11, end), (23, N())])


# ---------------------------------------------------------------- channels

def gift_of_thought():      # a hand to the temple, the scepter held out to them, and slow breath
    def give(f):
        s = math.sin(2 * math.pi * f / 45)
        return N(yaw=8, u=-0.05 + 0.008 * s, lean=3, cl=4 - 1.5 * s, nod=8 + 2 * s, cock=-5, R=(0.42, -0.08, -0.16 + 0.015 * s), st=(0.85, 0, 0.6), hR=(0.6, 0, -0.8), eR=(0, 1, -0.5), **TEMPLE)
    act('gift_of_thought.Windup', [(0, N()), (8, give(0)), (10, give(0))])
    act('gift_of_thought.Strike', [(0, give(0))] + [(f, give(f), 'even') for f in range(3, 76, 3)] + [(90, N())])


def dictation():      # four beats to the bar, exactly
    beats = [((0.42, -0.08, -0.2), (1, 0, 0.0)), ((0.38, -0.2, -0.12), (0.9, -0.5, 0.3)), ((0.38, 0.2, -0.12), (0.95, 0.28, 0.3)), ((0.34, -0.06, 0.02), (0.7, 0, 0.9))]
    def beat(i):
        R, st = beats[i % 4]
        return N(yaw=14, u=-0.04 - (0.02 if i % 4 == 0 else 0), nod=4 if i % 4 == 0 else 0, R=R, st=st, hR=(0.4, 0, -1), eR=(0, 1, -0.5), L=(0.2, -0.16, -0.36), hL=(1, 0.2, 0.2))
    keys_ = [(0, N()), (6, beat(3))]
    for i in range(7): keys_ += [(12 + 9 * i, beat(i), 'in'), (15 + 9 * i, beat(i))]
    act('dictation.Strike', keys_ + [(75, beat(3)), (90, N())])


def spatial_chrysalis():      # closed in a fist, and it takes all they have to keep it closed
    open_ = N(yaw=2, u=-0.05, L=(0.48, 0.06, 0.02), hL=(1, 0, 0.5))
    def hold(f):
        t = min(1.0, f / 75)
        shake = (0.006 + 0.008 * t) * (-1) ** (f // 2)
        return N(yaw=6, u=-0.08 - 0.04 * t, lean=4, cl=6 + 3 * t, nod=2, LF=(0.16, -0.05, 0), RF=(-0.14, 0.05, 0), L=(0.42 - 0.03 * t, 0.06 + shake, -0.05 - shake), hL=(0.8, 0.3, 0.8), eL=(-0.2, -1, -0.4))
    act('spatial_chrysalis.Windup', [(0, N()), (6, open_, 'out')])
    act('spatial_chrysalis.Strike', [(0, open_), (4, hold(4), 'in')] + [(f, hold(f), 'even') for f in range(6, 76, 2)] + [(78, open_, 'out'), (90, N())])


ABILITIES = [termouls_monolith, karraerms_hedron, monge_amperes_perfection, schalys_convextion, fleuroes_dynamis,
             scepter_of_tyranny, scepter_of_neglect, scepter_of_insanity,
             wrinkles_of_reality, two_fitted_warp, supersede, theory_of_displacement, cross_beyond_thresholds, stride_in_unison,
             actualize, compression, madness, second_mind, mindmeld, wrathful_reflection, locus_of_attention,
             obstruction, strange_axis, unstable_axis, suppress_reality, gift_of_thought, dictation, spatial_chrysalis]
