# The Duelist's ability clips, <ability id>.<phase> (run by common/build_unit.py after duelist.py, in the same namespace).
# Precise and economical: side-on, the blade leading, sharp moves and then stillness; the off hand stays behind the back.
# finite_blade, gouge and unsigned_rebuttal are in duelist.py. Follow has none: only the Duelist's allies use it.

BEHIND = (V(-0.17, -0.1, -0.4), V(-0.6, -1, 0))      # the off hand at the small of the back (arm.L, in the chest's frame)
HIGH_GRIP = (1, 0, 0.1)                                # the fist's own way when the blade stands up or hangs down


def P(f=0.0, u=-0.07, r=0.0, yaw=-30, lean=3, tilt=0, cy=-5, cl=6, look=0, nod=0,
      RF=(0.22, 0.02, 0), LF=(-0.2, -0.06, 0), kR=(1, 0.2, 0), kL=(1, -0.3, 0), tR=None, tL=None,
      R=None, Rc=(0.3, 0.14, -0.3), elbow=(-0.2, 1, -0.6), blade=(1, 0.08, 0.22), grip=(0.3, 0, -1),
      L=None, Lc=None, lelbow=(-0.4, -1, 0), palm=(-0.3, 0.2, -1)):
    """A pose from the en garde stance. Hips: f / r / u, yaw, lean, tilt; chest on them: cy, cl; the head faces ahead, but
    for look (right) and nod (down). RF / LF: the feet, tR / tL: where the toes point. R / L: a wrist from its own shoulder
    in the world (1 = 1 m); Rc / Lc: from the top of the chest, in its frame. blade, grip, palm: world aims."""
    p = {'hips': {'off': V(f, r, u), 'yaw': yaw, 'lean': lean, 'tilt': tilt},
         'spine': {'yaw': cy, 'lean': cl},
         'head': {'yaw': -yaw - cy + look, 'lean': -lean - cl + nod + 3, 'tilt': -tilt},
         'leg.R': (stance_foot('R', *RF), V(*kR)), 'leg.L': (stance_foot('L', *LF), V(*kL)),
         'arm.R': (V(*Rc), V(*elbow)), 'arm.L': (V(*Lc), V(*lelbow)) if Lc else BEHIND,
         'hand.R': {'dir': V(*grip), 'blade': V(*blade)}, 'hand.L': {'dir': V(*palm)}}
    if tR: p['foot.R'] = {'dir': V(*tR)}
    if tL: p['foot.L'] = {'dir': V(*tL)}
    if R: p = reaching(p, 'R', V(*R), V(*elbow))
    if L: p = reaching(p, 'L', V(*L), V(*lelbow))
    return p


def lunging(f=0.28, u=-0.24, front=0.72, back=-0.38, **k):
    """A fencer's lunge: the front (right) knee bent deep, the back leg straight."""
    return P(**{**dict(f=f, u=u, yaw=-45, lean=10, cl=10, RF=(front, 0.04, 0), LF=(back, -0.08, 0), tL=(0.8, -0.3, -0.5)), **k})


def crouched(**k):
    """Sunk low over both feet, the blade held behind, about to go."""
    return P(**{**dict(f=-0.06, u=-0.3, yaw=-15, lean=24, cl=16, RF=(0.26, 0.05, 0), LF=(-0.34, -0.08, 0.03),
                       tL=(0.7, 0, -0.7), Rc=(-0.12, 0.26, -0.34), elbow=(-1, 0.4, 0), blade=(-1, 0.28, -0.1),
                       Lc=(0.2, -0.16, -0.32), lelbow=(-0.2, -1, -0.2)), **k})


def dashing(air=1.0, **k):
    """Low through the air, right knee driving, the blade trailing."""
    return P(**{**dict(f=0.12, u=-0.1 + 0.05 * air, yaw=-8, lean=26, cy=-4, cl=16,
                       RF=(0.3, 0, 0.28 + 0.1 * air), LF=(-0.52, 0, 0.12 + 0.16 * air), kR=(1, 0, 0), kL=(1, 0, 0),
                       tL=(0.3, 0, -1), Rc=(-0.1, 0.24, -0.36), elbow=(-1, 0.3, 0), blade=(-1, 0.25, -0.1)), **k})


def dash(name, start, **k):
    """An ability's 0.2 s .Dash out of 'start': dashing(), with 'k'. Its .Strike starts from dashing(**k)."""
    flow(name + '.Dash', [(0, start), (2, dashing(0.0, **k), 'out'), (6, dashing(**k))])


def clasped(p):
    """p with the left hand closed over the sword hand's grip."""
    solve(p)
    wrist = CFG['world']['hand.R'].translation.copy()
    aim = p['hand.R']['blade'].normalized()
    q = planted(p, 'L', wrist - aim * 0.1, V(0.2, -1, -0.5))
    q['hand.L'] = {'dir': p['hand.R']['dir'], 'fwd': aim}
    return q


# ---------------------------------------------------------------- strikes

def incoherency():      # two flicks of the wrist, a small X; the body barely moves
    up_l = P(R=(0.34, 0.0, -0.1), blade=(0.7, -0.5, 0.55))
    down_r = P(yaw=-26, R=(0.46, 0.06, -0.14), blade=(0.95, 0.4, -0.25))
    up_r = P(yaw=-26, R=(0.4, 0.06, -0.08), blade=(0.7, 0.5, 0.55))
    down_l = P(yaw=-34, f=0.03, R=(0.48, 0.0, -0.14), blade=(0.95, -0.4, -0.25))
    flow('incoherency.Windup', [(0, S()), (3, up_l)])
    flow('incoherency.Strike', [(0, up_l), (1, down_r, 'even'), (2, down_r), (4, up_r), (5, down_l, 'even'), (8, down_l), (14, S())])


def recursive_severance():      # a two-handed diagonal chop; every other one comes back up the same way
    high = clasped(P(f=-0.04, yaw=5, lean=0, cy=10, cl=0, Rc=(0.12, 0.14, 0.12), elbow=(0, 1, -0.2), blade=(-0.45, 0.4, 0.85), grip=HIGH_GRIP))
    over = clasped(P(f=0.08, u=-0.1, yaw=-20, lean=8, Rc=(0.42, 0.0, -0.05), blade=(0.95, 0.05, 0.35)))
    low = clasped(P(f=0.14, u=-0.2, yaw=-45, lean=14, cy=-15, cl=14, RF=(0.34, 0.02, 0), LF=(-0.28, -0.08, 0), Rc=(0.34, -0.1, -0.34), blade=(0.6, -0.8, -0.3)))
    coil = clasped(P(f=0.02, u=-0.18, yaw=-50, lean=10, cy=-20, cl=12, Rc=(0.24, -0.14, -0.38), blade=(-0.2, -0.95, -0.25)))
    mid = clasped(P(f=0.1, u=-0.12, yaw=-25, lean=8, Rc=(0.42, 0.0, -0.2), blade=(1, -0.1, 0.0)))
    risen = clasped(P(f=0.12, u=-0.08, yaw=10, lean=4, cy=12, cl=2, RF=(0.32, 0.04, 0), Rc=(0.34, 0.16, 0.0), elbow=(0, 1, -0.4), blade=(0.35, 0.65, 0.65)))
    flow('recursive_severance.Windup', [(0, S()), (6, high), (9, high)])
    flow('recursive_severance.Strike', [(0, high), (1, over, 'even'), (3, low, 'out'), (9, low), (18, S())])
    flow('recursive_severance.Windup2', [(0, S()), (6, coil), (9, coil)])
    flow('recursive_severance.Strike2', [(0, coil), (1, mid, 'even'), (3, risen, 'out'), (9, risen), (18, S())])


def impending_demise():      # a short cut upward that ends with the point still at the throat
    low = P(f=-0.03, u=-0.14, yaw=-38, R=(0.16, 0.08, -0.44), blade=(0.75, 0.25, -0.6))
    up = P(f=0.1, u=-0.08, yaw=-38, RF=(0.36, 0.02, 0), R=(0.46, 0.02, 0.04), blade=(0.7, 0, 0.75))
    held = P(f=0.12, u=-0.1, yaw=-42, RF=(0.36, 0.02, 0), R=(0.5, 0.0, -0.05), blade=(1, -0.02, 0.1))
    flow('impending_demise.Windup', [(0, S()), (6, low)])
    flow('impending_demise.Strike', [(0, low), (2, up, 'out'), (6, held), (14, held), (22, S())])


def breakthrough():      # drawn back level with the eye, sighted along the off hand; a full-length thrust
    step = P(f=-0.06, yaw=5, RF=(0.0, 0.08, 0.08), LF=(0.0, -0.08, 0), Rc=(0.12, 0.3, -0.1), blade=(1, 0.0, 0.12), L=(0.38, 0.05, -0.12), palm=(1, 0, -0.1))
    aim = lambda k: P(f=-0.1 - 0.05 * k, u=-0.14 - 0.03 * k, yaw=40, lean=-2, cy=16, cl=2, RF=(-0.3, 0.1, 0), LF=(0.2, -0.06, 0),
                      Rc=(0.12 - 0.06 * k, 0.27, 0.13), elbow=(-0.7, 1, 0.1), blade=(1, -0.1, -0.04), grip=(0.2, 0, -1),
                      L=(0.5, 0.0, -0.06), palm=(1, 0, 0.05))
    thrust = lunging(f=0.34, u=-0.27, front=0.8, back=-0.42, yaw=-58, cy=-12, R=(0.54, 0.0, 0.0), blade=(1, 0, 0), L=(-0.4, -0.12, -0.12), palm=(-1, 0, 0))
    flow('breakthrough.Windup', [(0, S()), (5, step, 'even'), (10, aim(0)), (18, aim(1))])
    flow('breakthrough.Strike', [(0, aim(1)), (2, thrust, 'in'), (11, thrust), (24, S())])


def absence_of_blades():      # the blade turned back out of the way, a step in and the pommel driven forward
    turn = P(yaw=-15, Rc=(0.26, 0.3, -0.24), blade=(0.1, 0.9, 0.45))
    back = lambda k: P(f=-0.06 - 0.03 * k, u=-0.12, yaw=8, cy=14, Rc=(0.02 - 0.05 * k, 0.32, -0.18), elbow=(-1, 0.6, 0), blade=(-1, 0.3, 0.12), grip=(0, 0, -1))
    burst = lunging(f=0.26, u=-0.18, front=0.55, back=-0.3, cl=8, R=(0.5, 0.04, -0.06), blade=(-0.9, 0.5, 0.1), grip=(0.2, 0, -1))
    flow('absence_of_blades.Windup', [(0, S()), (5, turn, 'even'), (9, back(0)), (15, back(1))])
    flow('absence_of_blades.Strike', [(0, back(1)), (2, burst, 'in'), (10, burst), (15, plus(P(f=0.08), {'hand.R': turn['hand.R']}), 'even'), (22, S())])


def carved_into_memory():      # eyes closed, the blade at the hip as if sheathed; one cut through empty air, and away again
    hip = lambda k=0.0: P(f=-0.03, u=-0.1 - 0.05 * k, yaw=-48, lean=4, cy=-6, cl=8 + 5 * k, nod=22, Rc=(0.14, -0.16, -0.38), elbow=(0, 1, -0.5),
                          blade=(-0.8, -0.42, -0.2), Lc=(0.08, -0.25, -0.38), lelbow=(-0.5, -1, 0), palm=(0.5, 0.3, -1))
    side = P(u=-0.09, yaw=-42, nod=10, Rc=(0.3, -0.1, -0.3), blade=(0.3, -0.95, 0.0), Lc=(0.08, -0.25, -0.38), palm=(0.5, 0.3, -1))
    front = P(f=0.06, u=-0.14, yaw=-20, lean=8, R=(0.48, -0.05, -0.12), blade=(0.95, -0.2, 0.02), Lc=(0.04, -0.27, -0.36))
    cut = P(f=0.14, u=-0.2, yaw=22, lean=10, cy=14, cl=8, RF=(0.42, 0.02, 0), LF=(-0.3, -0.08, 0), R=(0.36, 0.36, -0.06), blade=(0.45, 0.9, 0.08), Lc=(-0.12, -0.28, -0.36))
    flow('carved_into_memory.Windup', [(0, S()), (4, side, 'even'), (9, hip()), (22, hip(0.5)), (27, hip(1))])
    flow('carved_into_memory.Strike', [(0, hip(1)), (1, front, 'even'), (3, cut, 'out'), (13, cut), (18, front, 'even'), (22, side, 'even'), (28, hip()), (33, hip()), (37, side, 'even'), (42, S())])


# ---------------------------------------------------------------- dashes

def a_duet():      # a dancer's turn into the dash and a sweeping cut out of the spin
    gather = P(u=-0.05, yaw=-20, lean=0, cl=2, RF=(0.1, 0.02, 0), LF=(-0.1, -0.03, 0.02), Rc=(0.24, 0.3, -0.22), blade=(0.3, 0.9, 0.2), L=(0.05, -0.4, 0.05), palm=(0, -1, 0.3))
    flying = P(f=0.1, u=-0.02, yaw=-10, lean=8, cl=4, RF=(0.2, 0.02, 0.16), LF=(-0.35, -0.02, 0.14), tL=(0.4, 0, -0.9), Rc=(0.22, 0.38, -0.16), blade=(0.2, 1, 0.05), L=(0, -0.42, 0.08), palm=(0, -1, 0.3))
    ready = P(f=0.06, u=-0.1, yaw=10, cy=12, RF=(0.3, 0.02, 0), LF=(-0.28, -0.06, 0), Rc=(0.2, 0.38, -0.16), blade=(0.25, 1, 0.05), L=(0, -0.42, 0.05), palm=(0, -1, 0.3))
    front = P(f=0.1, u=-0.13, yaw=-25, RF=(0.36, 0.02, 0), LF=(-0.28, -0.06, 0), R=(0.5, 0.02, -0.08), blade=(1, 0.1, 0), L=(-0.1, -0.42, 0.0), palm=(-0.2, -1, 0.3))
    swept = P(f=0.12, u=-0.16, yaw=-52, lean=8, cy=-16, RF=(0.38, 0.02, 0), LF=(-0.3, -0.08, 0), R=(0.36, -0.3, -0.12), blade=(0.45, -0.9, 0.05), L=(-0.4, -0.12, 0.05), palm=(-1, -0.3, 0.3))
    flow('a_duet.Windup', [(0, S()), (4, gather), (9, gather)], turn=lambda f: -180 * ease(f / 9))
    flow('a_duet.Dash', [(0, gather), (2, flying, 'out'), (6, ready)], turn=lambda f: -180 - 30 * f)
    flow('a_duet.Strike', [(0, ready), (1, front, 'even'), (3, swept, 'out'), (10, swept), (20, S())])


def lead():      # the target pointed out with the blade, then down into a crouch, and gone
    point = P(f=0.05, u=-0.06, yaw=-42, cy=-8, cl=3, R=(0.53, 0.0, 0.0), blade=(1, 0, 0.02))
    swing = crouched(u=-0.18, lean=14, Rc=(0.1, 0.36, -0.3), blade=(0.1, 0.95, -0.3))
    low = lambda k=0.0: crouched(f=-0.06 - 0.05 * k, u=-0.32 - 0.04 * k)
    front = P(f=0.14, u=-0.16, yaw=-20, lean=10, RF=(0.42, 0.02, 0), LF=(-0.3, -0.08, 0), R=(0.5, 0.0, -0.1), blade=(1, 0.1, 0.0))
    cut = lunging(f=0.22, u=-0.2, front=0.58, back=-0.34, yaw=-55, cy=-15, R=(0.4, -0.25, 0.04), blade=(0.6, -0.75, 0.3))
    flow('lead.Windup', [(0, S()), (4, point, 'out'), (9, point), (12, swing, 'even'), (15, low()), (18, low(1))])
    dash('lead', low(1))
    flow('lead.Strike', [(0, dashing()), (1, front, 'even'), (3, cut, 'out'), (10, cut), (20, S())])


def opening_theorem():      # a cut from the floor up that carries on into a leap, tucked and turning
    low = lambda k=0.0: crouched(u=-0.28 - 0.04 * k, blade=(-0.85, 0.35, -0.3))
    front = P(f=0.12, u=-0.16, yaw=-20, lean=8, RF=(0.36, 0.02, 0), LF=(-0.28, -0.06, 0), R=(0.46, 0.06, -0.22), blade=(0.95, 0.1, -0.25))
    leap = P(f=0.06, u=0.04, yaw=-30, lean=-4, cl=-6, nod=-12, RF=(0.2, 0.02, 0.32), LF=(-0.16, -0.04, 0.06), tL=(0.3, 0, -1), R=(0.2, 0.08, 0.46), blade=(0.25, 0.1, 1), grip=HIGH_GRIP)
    tuck = P(u=0.1, yaw=-20, lean=16, cl=22, RF=(0.2, 0.02, 0.5), LF=(0.1, -0.02, 0.42), kR=(1, 0, 0.4), kL=(1, 0, 0.4), tR=(0.4, 0, -0.9), tL=(0.4, 0, -0.9), Rc=(0.24, 0.32, -0.2), blade=(0.2, 1, 0.15), Lc=(0.26, -0.16, -0.3))
    land = P(u=-0.3, yaw=-25, lean=18, cl=12, RF=(0.26, 0.06, 0), LF=(-0.26, -0.1, 0), Rc=(0.2, 0.38, -0.24), blade=(0.35, 0.9, 0.15), L=(0.1, -0.4, 0), palm=(0, -1, 0.2))
    flow('opening_theorem.Windup', [(0, S()), (6, low()), (9, low(1))])
    dash('opening_theorem', low(1), blade=(-0.85, 0.35, -0.3))
    flow('opening_theorem.Strike', [(0, dashing(blade=(-0.85, 0.35, -0.3))), (1, front, 'even'), (3, leap, 'out'), (6, tuck), (9, tuck), (12, land), (15, land), (23, S())],
         turn=lambda f: -360 * ease(min(1, max(0, (f - 3) / 8))))


def conjecture():      # coiled low; through them, and stopped with the back to them while the slashes land
    coil = lambda k=0.0: crouched(f=-0.08 - 0.06 * k, u=-0.33 - 0.05 * k, yaw=20 + 10 * k, cy=10, nod=2)
    stop = lambda k=0.0: P(f=0.12, u=-0.3 + 0.02 * k, yaw=-40, lean=16, cy=-6, cl=10, nod=8 + 8 * k, RF=(0.5, 0.06, 0), LF=(-0.42, -0.1, 0), tL=(0.8, -0.3, -0.5),
                           Rc=(0.12, 0.42, -0.16), blade=(0.35, 0.95, 0.05))
    flick = P(f=0.02, u=-0.1, yaw=-25, RF=(0.3, 0.03, 0), LF=(-0.25, -0.06, 0), R=(0.2, 0.3, -0.34), blade=(0.5, 0.55, -0.65))
    flow('conjecture.Windup', [(0, S()), (8, coil()), (18, coil(1))])
    dash('conjecture', coil(1))
    flow('conjecture.Strike', [(0, dashing()), (2, stop(), 'out'), (20, stop(1)), (24, flick), (27, flick), (35, S())])


def summation():      # to arm's length, then three taps of the point, as if counting
    gone = dict(yaw=-30, lean=14, cl=8, Rc=(0.2, 0.2, -0.3), elbow=(-0.4, 1, -0.4), blade=(1, 0.05, 0.1))
    ready = P(f=-0.02, u=-0.12, blade=(1, 0.05, 0.1), Rc=(0.2, 0.18, -0.28))
    draw = lambda r, u: P(f=0.04, u=-0.1, yaw=-38, R=(0.3, 0.03, -0.12), blade=(1, r, u))
    tap = lambda r, u: P(f=0.08, u=-0.11, yaw=-42, R=(0.5, 0.0, -0.08), blade=(1, r, u))
    flow('summation.Windup', [(0, S()), (3, ready)])
    dash('summation', ready, **gone)
    flow('summation.Strike', [(0, dashing(**gone)), (2, tap(-0.16, 0.0), 'out'), (3, tap(-0.16, 0.0)), (5, draw(0.05, 0.1)), (6, tap(0.16, 0.0), 'in'), (8, tap(0.16, 0.0)),
                              (10, draw(0.05, 0.15)), (11, tap(0.0, 0.22), 'in'), (16, tap(0.0, 0.22)), (23, S())])


def contempt():      # unhurried, the blade let hang; then in, and a stab down through the target's foot
    idle = lambda k=0.0: P(f=0.02 * k, u=-0.03, yaw=-18 + 4 * k, lean=-2, cy=0, cl=-4, nod=-8, look=6 * k, RF=(0.12, 0.02, 0), LF=(-0.1, -0.04, 0), R=(0.1, 0.14, -0.49), blade=(0.65, 0.35, -0.7))
    over = P(f=0.1, u=-0.04, yaw=-20, lean=8, RF=(0.32, 0.02, 0), LF=(-0.24, -0.06, 0), R=(0.36, 0.06, 0.2), elbow=(0, 1, 0), blade=(0.45, 0, -0.9), grip=HIGH_GRIP)
    pin = P(f=0.16, u=-0.24, yaw=-30, lean=20, cl=14, nod=-4, RF=(0.4, 0.04, 0), LF=(-0.36, -0.08, 0), tL=(0.8, 0, -0.6), R=(0.42, 0.0, -0.2), blade=(0.55, 0, -0.84), grip=HIGH_GRIP)
    flow('contempt.Windup', [(0, S()), (6, idle()), (18, idle(1))])
    dash('contempt', idle(1), blade=(-0.7, 0.4, -0.5))
    flow('contempt.Strike', [(0, dashing(blade=(-0.7, 0.4, -0.5))), (2, over, 'even'), (4, pin, 'in'), (12, pin), (23, S())])


def monostep():      # one gliding step, upright, the blade trailing
    ready = P(u=-0.14, yaw=-35, lean=4, Rc=(0.16, 0.3, -0.34), blade=(0.35, 0.75, -0.45))
    glide = lambda k=0.0: P(f=0.06, u=-0.13 + 0.03 * k, yaw=-48, lean=6, cl=4, RF=(0.42, 0.02, 0.04 * k), LF=(-0.42, -0.04, 0.02 + 0.04 * k), tL=(0.4, 0, -0.9),
                            Rc=(-0.1, 0.24, -0.4), elbow=(-1, 0.6, 0), blade=(-0.9, 0.3, -0.25))
    flow('monostep.Windup', [(0, S()), (3, ready)])
    flow('monostep.Dash', [(0, ready), (2, glide(), 'out'), (6, glide(1))])
    flow('monostep.Strike', [(0, glide(1)), (4, P(u=-0.12, yaw=-35, Rc=(0.16, 0.32, -0.34), blade=(0.3, 0.8, -0.4)), 'out'), (12, S())])


def graze_the_precipice():      # the same step gone at hard: pitched forward, the blade held back at a slant
    slant = dict(Rc=(-0.14, 0.3, -0.22), elbow=(-1, 0.7, 0.2), blade=(-0.75, 0.35, 0.6), grip=(-0.4, 0, -1))
    ready = P(f=-0.04, u=-0.2, yaw=-30, lean=16, cl=10, LF=(-0.28, -0.06, 0), Rc=(0.12, 0.38, -0.24), blade=(0.1, 0.8, 0.5))
    drive = lambda k=0.0: P(f=0.18, u=-0.22 + 0.03 * k, yaw=-38, lean=30, cy=-6, cl=18, nod=-4, RF=(0.6, 0.02, 0.05 * k), LF=(-0.56, -0.04, 0.08 + 0.05 * k), tL=(0.3, 0, -1),
                            L=(-0.36, -0.2, -0.16), palm=(-1, -0.2, -0.2), **slant)
    brake = P(f=0.06, u=-0.24, yaw=-35, lean=16, cl=12, RF=(0.42, 0.04, 0), LF=(-0.34, -0.08, 0), tL=(0.8, 0, -0.6), **slant)
    flow('graze_the_precipice.Windup', [(0, S()), (3, ready)])
    flow('graze_the_precipice.Dash', [(0, ready), (2, drive(), 'out'), (6, drive(1))])
    flow('graze_the_precipice.Strike', [(0, drive(1)), (3, brake, 'out'), (7, brake), (11, ready, 'even'), (16, S())])


# ---------------------------------------------------------------- stances and counters

def predestination():      # no windup: a flourish of the blade, all the way round, into a closed guard
    def whirl(a):
        t = math.radians(a)
        return P(u=-0.08, yaw=-28, R=(0.36, 0.1 + 0.05 * math.sin(t), -0.14), blade=(0.55, 0.85 * math.sin(t), 0.85 * math.cos(t)), grip=(0.8, 0, -0.4))
    ward = lambda k=0.0: P(f=-0.06, u=-0.17 - 0.01 * k, yaw=-34, lean=2, cy=-6, cl=8, nod=4, RF=(0.26, 0.04, 0), LF=(-0.28, -0.1, 0), R=(0.34, 0.02, -0.26), blade=(0.35, -0.42, 0.85), grip=(1, 0.1, 0),
                           Lc=(0.22, -0.16, -0.2), lelbow=(-0.2, -1, -0.5), palm=(0.4, 0.3, 1))
    flow('predestination.Strike', [(0, S())] + [(i, whirl(i * 60), 'even') for i in range(1, 6)] + [(8, ward(), 'out'), (18, ward(1)), (26, S())])


def closure():      # gathered, a spin on the heel, and out of it a stab straight ahead
    ward = P(f=-0.04, u=-0.16, yaw=-30, Rc=(0.26, 0.1, -0.26), blade=(0.5, -0.4, 0.8), grip=(1, 0, 0))
    wound = P(f=-0.05, u=-0.18, yaw=10, lean=6, cy=16, RF=(0.12, 0.06, 0), LF=(-0.18, -0.06, 0), Rc=(0.14, 0.24, -0.26), blade=(0.55, 0.3, 0.75), grip=(1, 0, 0), Lc=(0.18, -0.12, -0.28))
    whirl = P(u=-0.08, yaw=0, lean=2, cl=4, RF=(0.05, 0.02, 0.16), LF=(0.0, 0.08, 0.0), kR=(1, 0.3, 0), Rc=(0.2, 0.16, -0.26), blade=(0.65, 0.2, 0.7), grip=(1, 0, 0), Lc=(0.22, -0.08, -0.26))
    cocked = P(f=-0.02, u=-0.16, yaw=25, lean=6, cy=12, RF=(0.24, 0.04, 0.06), LF=(-0.2, -0.06, 0), Rc=(-0.06, 0.26, -0.2), elbow=(-1, 0.6, 0), blade=(1, -0.05, 0.03), Lc=(0.22, -0.18, -0.24))
    stab = lunging(f=0.32, u=-0.26, front=0.78, back=-0.4, yaw=-55, cy=-12, R=(0.54, 0.0, -0.02), blade=(1, 0, 0), L=(-0.38, -0.14, -0.1), palm=(-1, 0, 0))
    flow('closure.Windup', [(0, S()), (6, ward), (14, wound), (18, whirl, 'even'), (25, whirl), (30, cocked)],
         turn=lambda f: -360 * ease(min(1, max(0, (f - 14) / 15))))
    flow('closure.Strike', [(0, cocked), (2, stab, 'in'), (12, stab), (24, S())])


def countersign():      # a name signed in the air with the point, underlined
    pen = lambda r, u, reach=0.44: P(u=-0.06, yaw=-36, R=(reach, 0.03 + 0.12 * r, -0.04 + 0.1 * u), blade=(1, 0.42 * r, 0.12 + 0.42 * u))
    flow('countersign.Windup', [(0, S()), (3, pen(-0.8, 0.5)), (4, pen(-0.5, 1), 'even'), (5, pen(-0.2, 0.2), 'even'), (6, pen(-0.4, -0.5), 'even'), (7, pen(-0.6, 0.1), 'even'), (8, pen(0.0, 0.8), 'even'), (9, pen(0.4, 0.4), 'even')])
    flow('countersign.Strike', [(0, pen(0.4, 0.4)), (1, pen(0.3, -0.3), 'even'), (2, pen(0.7, 0.2), 'even'), (4, pen(-0.9, -0.7)), (6, pen(1.1, -0.7, 0.5), 'in'), (12, pen(1.1, -0.7, 0.5)), (19, S())])


def clear_and_steady():      # the blade upright before the face; one breath, and still
    salute = lambda k=0.0: P(u=-0.02 + 0.015 * k, yaw=-12, lean=0, cy=-2, cl=2 - 5 * k, nod=4 - 4 * k, RF=(0.07, 0.0, 0), LF=(-0.05, -0.02, 0), Rc=(0.27, 0.06, -0.16), elbow=(-0.2, 1, -0.8), blade=(0.05, 0, 1), grip=(1, -0.1, 0))
    lowered = P(u=-0.05, yaw=-20, cl=3, RF=(0.14, 0.01, 0), LF=(-0.1, -0.04, 0), R=(0.28, 0.28, -0.32), blade=(0.65, 0.45, -0.6))
    flow('clear_and_steady.Windup', [(0, S()), (6, salute()), (11, salute(1)), (15, salute(0.2))])
    flow('clear_and_steady.Strike', [(0, salute(0.2)), (4, lowered, 'out'), (9, lowered), (16, S())])


def third_intention():      # three guards in a row, high, middle and low, each snapped into place
    high = P(f=-0.04, u=-0.06, yaw=-20, cl=0, R=(0.16, 0.14, 0.36), elbow=(0, 1, 0), blade=(0.9, -0.25, -0.2), grip=(0.3, 0, -1))
    middle = P(f=0.02, u=-0.1, yaw=-40, R=(0.42, 0.04, -0.12), blade=(0.85, -0.05, 0.55))
    low = P(f=0.04, u=-0.24, yaw=-46, lean=8, cl=8, RF=(0.36, 0.04, 0), LF=(-0.32, -0.08, 0), R=(0.32, 0.08, -0.4), blade=(0.95, 0.05, -0.22))
    flow('third_intention.Windup', [(0, S()), (3, high, 'out'), (7, high), (9, middle, 'out'), (13, middle), (15, low, 'out'), (21, low)])
    flow('third_intention.Strike', [(0, low), (3, P(f=0.04, u=-0.05, yaw=-38, R=(0.46, 0.03, -0.08), blade=(1, 0.02, 0.12)), 'out'), (8, P(u=-0.06, yaw=-36, R=(0.44, 0.04, -0.1), blade=(1, 0.02, 0.14))), (15, S())])


def vindication():      # round on the heel, the blade level at the end of it
    tight = P(u=-0.09, yaw=-15, lean=2, RF=(0.05, 0.02, 0.06), LF=(-0.04, 0.02, 0), Rc=(0.22, 0.14, -0.26), blade=(0.7, 0.2, 0.65), grip=(1, 0, 0))
    level = P(f=0.06, u=-0.14, yaw=-46, cy=-8, RF=(0.36, 0.02, 0), LF=(-0.28, -0.08, 0), R=(0.52, 0.0, -0.03), blade=(1, 0, 0.02))
    flow('vindication.Windup', [(0, S()), (3, tight)], turn=lambda f: -20 * f)
    flow('vindication.Strike', [(0, tight), (4, tight), (6, level, 'out'), (12, level), (20, S())], turn=lambda f: -60 - 300 * ease(min(1, f / 5)))


# ---------------------------------------------------------------- provocations

def appel():      # the fencer's stamp: the front knee up, a hard stomp, and a hand that beckons
    knee = lambda k=0.0: P(f=-0.05, u=0.0, yaw=-25, lean=-4, cl=0, RF=(0.26, 0.04, 0.38 + 0.05 * k), LF=(-0.06, -0.04, 0), kR=(1, 0.1, 0.4), tR=(0.8, 0, -0.5), R=(0.24, 0.26, -0.2), blade=(0.55, 0.5, 0.65))
    stomp = P(f=0.06, u=-0.2, yaw=-28, lean=10, cl=10, RF=(0.36, 0.04, 0), LF=(-0.24, -0.08, 0), R=(0.26, 0.28, -0.32), blade=(0.7, 0.5, -0.4))
    def beckon(curl):
        return P(f=0.02, u=-0.12, yaw=12, lean=2, cy=8, cl=2, nod=-6, RF=(0.32, 0.04, 0), LF=(-0.22, -0.08, 0), R=(0.1, 0.24, -0.44), blade=(0.55, 0.45, -0.6),
                 L=(0.46 - 0.12 * curl, 0.02, -0.12 + 0.04 * curl), lelbow=(0, -0.5, -1), palm=(1 - 1.1 * curl, 0, 0.15 + 0.9 * curl))
    flow('appel.Windup', [(0, S()), (8, knee()), (13, knee(1)), (15, knee(0.8))])
    flow('appel.Strike', [(0, knee(0.8)), (1, stomp, 'in'), (6, stomp), (11, beckon(0)), (14, beckon(1)), (17, beckon(0)), (20, beckon(1)), (28, S())])


def feint():      # a lunge that means it, stopped halfway and taken back
    back = P(f=-0.08, u=-0.13, yaw=-28, Rc=(0.08, 0.26, -0.24), elbow=(-0.8, 1, 0), blade=(1, 0.02, 0.06))
    half = lunging(f=0.18, u=-0.17, front=0.5, back=-0.28, R=(0.46, 0.0, -0.04), blade=(1, 0, 0.0))
    away = P(f=-0.12, u=-0.12, yaw=-32, lean=-2, cl=0, RF=(0.16, 0.02, 0), LF=(-0.28, -0.06, 0), Rc=(0.2, 0.2, -0.28), blade=(0.85, 0.05, 0.5))
    flow('feint.Windup', [(0, S()), (6, back), (9, back)])
    flow('feint.Strike', [(0, back), (2, half, 'in'), (4, half), (7, away, 'out'), (12, away), (19, S())])


def delusion_of_victory():      # no windup: a shove with the off hand, then both arms wide
    shove = P(f=0.16, u=-0.12, yaw=30, lean=10, cy=16, cl=6, RF=(0.1, 0.08, 0), LF=(0.3, -0.04, 0), R=(-0.05, 0.24, -0.42), blade=(0.35, 0.6, -0.65), L=(0.52, 0.08, -0.02), palm=(0.35, 0, 1))
    wide = lambda k=0.0: P(f=-0.02, u=-0.02, yaw=-4, lean=-4, cy=0, cl=-8 - 4 * k, nod=-6, RF=(0.12, 0.06, 0), LF=(-0.08, -0.06, 0), R=(0.08, 0.46, -0.16 + 0.03 * k), elbow=(-0.4, 0.4, -1), blade=(0.35, 0.95, -0.15),
                           L=(0.08, -0.46, -0.16 + 0.03 * k), lelbow=(-0.4, -0.4, -1), palm=(0.3, -1, 0.15))
    flow('delusion_of_victory.Strike', [(0, S()), (2, shove, 'out'), (7, shove), (13, wide()), (22, wide(1)), (31, S())])


def quell_the_uproar():      # one level sweep all the way round, ended with an open palm: stop
    wound = lambda k=0.0: P(u=-0.14, yaw=-55 - 8 * k, cy=-16, lean=6, Rc=(0.28, -0.08, -0.26), blade=(-0.1, -1, 0.05), Lc=(0.06, -0.28, -0.34))
    out = P(u=-0.14, yaw=-10, lean=4, cy=5, cl=4, RF=(0.14, 0.1, 0), LF=(-0.14, -0.1, 0), R=(0.28, 0.42, -0.06), blade=(0.5, 0.88, 0), L=(-0.1, -0.42, -0.06), palm=(0, -1, 0))
    front = P(u=-0.13, yaw=-30, cy=-5, R=(0.46, 0.0, -0.1), blade=(1, -0.1, 0), Lc=(0.02, -0.3, -0.32))
    stop = P(f=0.04, u=-0.12, yaw=22, lean=4, cy=14, cl=4, RF=(0.06, 0.08, 0), LF=(0.2, -0.06, 0), R=(-0.05, 0.3, -0.4), blade=(-0.15, 0.75, -0.6), L=(0.52, 0.06, 0.02), palm=(0.3, 0, 1))
    flow('quell_the_uproar.Windup', [(0, S()), (3, front, 'even'), (7, wound()), (12, wound(1))])
    flow('quell_the_uproar.Strike', [(0, wound(1)), (1, front, 'even'), (2, out, 'even'), (7, out), (10, stop, 'out'), (18, stop), (28, S())], turn=lambda f: 360 * EASES['out'](min(1, f / 8)))


def redirected_hostility():      # the blade raised to point straight at the enemy, and held there too long
    hang = P(u=-0.05, yaw=-32, cl=3, R=(0.22, 0.1, -0.44), blade=(0.8, 0.1, -0.55))
    point = lambda k=0.0: P(f=0.03, u=-0.05, yaw=-48, cy=-10, cl=2, nod=5 * k, R=(0.53, 0.0, 0.04), blade=(1, 0, 0.04))
    flow('redirected_hostility.Windup', [(0, S()), (3, hang), (9, point())])
    flow('redirected_hostility.Strike', [(0, point()), (14, point(1)), (18, hang), (25, S())])


ABILITIES = [incoherency, recursive_severance, impending_demise, breakthrough, absence_of_blades, carved_into_memory,
             a_duet, lead, opening_theorem, conjecture, summation, contempt, monostep, graze_the_precipice,
             predestination, closure, countersign, clear_and_steady, third_intention, vindication,
             appel, feint, delusion_of_victory, quell_the_uproar, redirected_hostility]
