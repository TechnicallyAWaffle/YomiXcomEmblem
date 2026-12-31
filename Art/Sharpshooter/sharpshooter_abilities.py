# The Sharpshooter's ability clips, <ability id>.<phase> (run by common/build_unit.py after sharpshooter.py, in the same
# namespace). Cold and economical, always looking down the barrel. Most abilities are shots, so each has a stance of its own,
# and the kick says how heavy it was. rifle_shot (Fire Rifle) and snipe (Precision Shot) are in sharpshooter.py. Pull The
# Trigger has none: only the ally it is lent to fires it.
# Take Aim lands, then channels: its Strike is the whole channel, its Strike2 one of the shots it takes from it.

UPRIGHT = (0.1, 0, 1)


def G(f=0.0, u=-0.06, r=0.0, yaw=20, lean=3, tilt=0, cy=5, cl=6, look=0, nod=0, cock=0,
      LF=(0.14, -0.04, 0), RF=(-0.14, 0.04, 0), kL=(1, -0.2, 0), kR=(1, 0.3, 0), tL=None, tR=None,
      at=(0.12, 0.12, -0.34), gw=None, gun=None, gc=(0.75, -0.55, 0.2), cant=0.0, eR=(-0.2, 1, -0.7),
      fore=FORE, lift=0.0, Lc=None, L=None, hL=(0.8, 0.2, 0.6), eL=(-0.2, -1, -0.7), kick=0.0):
    """A pose from the low ready. Hips: f / r / u, yaw, lean, tilt; chest on them: cy, cl; the head faces ahead, but for
    look, nod, cock. LF / RF: the feet, tL / tR: where the toes point. The rifle: the right wrist at 'at' (from the top of
    the chest, in its frame) or gw (from its shoulder, in the world), the barrel along gun (world) or gc (chest); cant 1:
    turned on its side. The left hand holds it 'fore' along the barrel, 'lift' above it, unless Lc (chest) or L (world,
    from its shoulder) sets it free, pointing along hL (world). kick: thrown back by a shot (1: a rifle's)."""
    lean, cl, f = lean - 3 * kick, cl - 5 * kick, f - 0.04 * kick
    chest = char_rot(yaw, lean, tilt) @ char_rot(cy, cl)
    into = chest.inverted()
    bones = rig_obj().data.bones
    shoulder = lambda s: bones['upper_arm.' + s].head_local - bones['spine'].tail_local
    aim = (into @ (V(*gun) + V(0, 0, 0.28 * kick)) if gun else V(*gc)).normalized()
    grip = (shoulder('R') + into @ V(*gw) if gw else V(*at)) - aim * 0.06 * kick
    fist = into @ (V(0.1, 0, -1) * (1 - cant) + V(0, 1, -0.1) * cant)
    p = {'hips': {'off': V(f, r, u), 'yaw': yaw, 'lean': lean, 'tilt': tilt},
         'spine': {'yaw': cy, 'lean': cl},
         'head': {'yaw': -yaw - cy + look, 'lean': -lean - cl + nod, 'tilt': -tilt + cock},
         'leg.L': (stance_foot('L', *LF), V(*kL)), 'leg.R': (stance_foot('R', *RF), V(*kR)),
         'arm.R': (grip, V(*eR)), 'hand.R': {'cdir': fist, 'cblade': aim}}
    if Lc or L:
        point = (into @ V(*hL)).normalized()
        flat = aim - point * aim.dot(point)
        if flat.length < 0.2: flat = V(0, 0, 1) - point * point.z
        p['arm.L'] = (V(*Lc) if Lc else shoulder('L') + into @ V(*L), V(*eL))
        p['hand.L'] = {'cdir': point, 'cblade': flat.normalized()}
    else:
        p['arm.L'] = (grip + aim * fore + into @ V(0, 0, lift), V(*eL))
        p['hand.L'] = {'cdir': fist, 'cblade': aim}
    if tL: p['foot.L'] = {'dir': V(*tL)}
    if tR: p['foot.R'] = {'dir': V(*tR)}
    return p


def aimed(**k):
    """At the shoulder: the chest turned right, the rifle run straight out past it, the head over the scope."""
    return G(**{**dict(u=-0.1, yaw=36, cy=-4, lean=3, cl=5, cock=8, nod=4, at=(0.19, 0.13, -0.06), gun=(1, 0, 0), fore=0.33), **k})


def kneeling(**k):
    """aimed(), down on the right knee."""
    return aimed(**{**dict(f=-0.02, u=-0.42, yaw=30, cy=0, lean=6, LF=(0.34, -0.06, 0), RF=(-0.42, 0.06, 0.06), kR=(1, 0.2, -0.3), tR=(-0.25, 0, -1)), **k})


def lowered(**k):
    """The rifle hung at the right side in one hand, the left free (Lc, hL)."""
    return G(**{**dict(yaw=8, cy=2, at=(0.02, 0.33, -0.42), gun=(0.72, 0.22, -0.62), Lc=(0.14, -0.26, -0.4), hL=(0.2, 0, -1), eL=(-0.2, -1, -0.4)), **k})


def hanging(**k):
    """In the air (the battle lifts the model itself): one knee drawn up, aiming steeply down."""
    return aimed(**{**dict(u=0.06, lean=8, cl=12, nod=16, LF=(0.24, -0.03, 0.42), RF=(-0.12, 0.03, 0.1), kL=(1, -0.1, 0.4), tL=(0.6, 0, -0.8), tR=(0.1, 0, -1),
                           at=(0.2, 0.13, -0.08), gun=(0.78, 0, -0.62)), **k})


def shot(name, pose, kick, hold, end):
    """An ability's .Strike: fired from pose(kick=0), kicked, brought back on (held to 'hold') and lowered by 'end'."""
    flow(name + '.Strike', [(0, pose()), (1, pose(kick=kick), 'even'), (2 + round(2 * kick), pose(kick=kick * 0.8)), (hold, pose()), (end, S())])


# ---------------------------------------------------------------- shots

def snapshot():      # a wide, low stance the moment the rifle is up; a hard kick
    low = lambda **k: aimed(**{**dict(u=-0.24, lean=8, cl=8, LF=(0.34, -0.08, 0), RF=(-0.32, 0.1, 0), tR=(0.8, 0.4, -0.4)), **k})
    flow('snapshot.Windup', [(0, S()), (6, low(), 'out'), (11, low())])
    shot('snapshot', low, 1.5, 11, 20)


def deadshot():      # one-handed from the hip, not even sighted; the barrel is thrown at the sky
    hip = lambda k=0.0: G(u=-0.05, yaw=-34, cy=-8, lean=-1, cl=2, cock=14, nod=-4, LF=(-0.12, -0.05, 0), RF=(0.2, 0.03, 0), gw=(0.36 + 0.06 * k, 0.04, -0.26 + 0.04 * k), gun=(1, 0, 0.02),
                          L=(-0.18, -0.12, -0.46), hL=(-0.4, 0, -1), eL=(-1, -0.4, 0))
    flung = G(f=-0.06, u=-0.06, yaw=-20, cy=-4, lean=-6, cl=-8, cock=10, nod=-8, LF=(-0.2, -0.06, 0), RF=(0.16, 0.04, 0), gw=(0.24, 0.12, 0.2), gun=(0.3, 0.1, 0.95), L=(-0.26, -0.2, -0.4), hL=(-0.5, -0.2, -1), eL=(-1, -0.4, 0))
    flow('deadshot.Windup', [(0, S()), (10, hip()), (21, hip(1))])
    flow('deadshot.Strike', [(0, hip(1)), (3, flung, 'out'), (9, flung), (16, hip(0.3)), (26, S())])


def pierce_the_wound():      # tight and quick, the rifle turned on its side
    side = lambda **k: aimed(**{**dict(u=-0.12, cant=0.85, cock=16, eR=(-0.2, 1, 0.2), at=(0.2, 0.15, -0.05)), **k})
    flow('pierce_the_wound.Windup', [(0, S()), (6, side(), 'out'), (9, side())])
    shot('pierce_the_wound', side, 0.5, 7, 15)


def flickershots():      # leaning out one side, then the other
    way = lambda d: lambda **k: aimed(**{**dict(r=0.07 * d, u=-0.12, tilt=9 * d, cock=6, LF=(0.16, -0.08, 0), RF=(-0.14, 0.08, 0)), **k})
    left, right = way(-1), way(1)
    flow('flickershots.Windup', [(0, S()), (6, right(), 'out'), (9, right())])
    shot('flickershots', right, 0.5, 6, 15)
    flow('flickershots.Windup2', [(0, right()), (6, left()), (9, left())])
    flow('flickershots.Strike2', [(0, left()), (1, left(kick=0.5), 'even'), (3, left(kick=0.4)), (6, left()), (15, S())])


def banish():      # braced, and firing again and again: it hardly comes down in between
    brace = lambda **k: aimed(**{**dict(f=0.05, u=-0.18, lean=12, cl=8, LF=(0.3, -0.06, 0), RF=(-0.3, 0.08, 0), tR=(0.8, 0.3, -0.45)), **k})
    flow('banish.Windup', [(0, brace(gun=(1, 0, -0.18))), (4, brace()), (6, brace())])
    shot('banish', brace, 0.9, 8, 20)


def execution():      # stood upright, the barrel lowered on to them without hurry; one shot, and still
    stand = lambda **k: aimed(**{**dict(u=-0.02, lean=0, cl=1, nod=2, LF=(0.07, -0.02, 0), RF=(-0.07, 0.04, 0)), **k})
    flow('execution.Windup', [(0, S()), (11, stand(gun=(0.45, 0, 0.9))), (36, stand()), (45, stand())])
    flow('execution.Strike', [(0, stand()), (1, stand(kick=1.3), 'even'), (5, stand(kick=1.0)), (14, stand()), (27, stand(nod=6)), (42, S())])


def mark_of_the_unmaker():      # a hand drawn down the barrel over the bullet inside it, then fired
    trace = lambda k: aimed(u=-0.08, lean=5, cl=9, nod=10, cock=4, at=(0.1, 0.1, -0.2), gun=(1, 0, 0.12), fore=0.12 + 0.28 * k, lift=0.075)
    flow('mark_of_the_unmaker.Windup', [(0, S()), (6, trace(0)), (18, trace(1)), (23, aimed()), (27, aimed())])
    shot('mark_of_the_unmaker', aimed, 1.0, 10, 22)


def strain_reduction_shot():      # hardly a shot at all: soft, and the barrel drifts up after it
    ease_ = lambda **k: aimed(**{**dict(u=-0.05, lean=1, cl=2, cock=5), **k})
    flow('strain_reduction_shot.Windup', [(0, S()), (6, ease_())])
    flow('strain_reduction_shot.Strike', [(0, ease_()), (2, ease_(kick=0.2)), (11, ease_(gun=(0.88, 0, 0.45), nod=0)), (14, ease_(gun=(0.88, 0, 0.45), nod=0)), (24, S())])


def mental_weapon():      # two fingers to their own temple, and the rifle levelled at a friend
    temple = lowered(u=-0.04, cl=4, nod=8, cock=-6, Lc=(0.1, -0.27, 0.15), hL=(0.05, 1, 0.1), eL=(0.1, -1, -0.5))
    flow('mental_weapon.Windup', [(0, S()), (5, temple, 'out'), (11, temple), (18, aimed(u=-0.06)), (21, aimed(u=-0.06))])
    shot('mental_weapon', lambda **k: aimed(**{**dict(u=-0.06), **k}), 0.7, 9, 18)


# ---------------------------------------------------------------- shots on the move

WAIST = dict(at=(0.1, 0.27, -0.33), gun=(1, 0, 0.02), fore=0.33)      # held at the waist, pointed

def dodging_shot():      # low and sidelong, the rifle tucked in; fired as they skid to a stop
    ready = G(u=-0.16, lean=10, cl=8)
    slide = lambda k: G(u=-0.24 + 0.04 * k, yaw=40, lean=16, tilt=10, cy=0, cl=10, LF=(0.36, -0.1, 0.04 * k), RF=(-0.38, 0.12, 0.05 + 0.05 * k), tR=(0.4, 0.1, -0.9), at=(0.16, 0.08, -0.24), gc=(0.55, -0.6, 0.55))
    skid = lambda **k: aimed(**{**dict(f=-0.04, u=-0.24, lean=2, tilt=6, LF=(0.36, -0.08, 0), RF=(-0.24, 0.12, 0), tR=(0.7, 0.5, -0.4)), **k})
    flow('dodging_shot.Windup', [(0, S()), (3, ready)])
    flow('dodging_shot.Dash', [(0, ready), (2, slide(0), 'out'), (4, slide(1)), (6, skid())])
    shot('dodging_shot', skid, 0.9, 9, 18)


def extricate():      # the muzzle jammed at the waist into them; the blast folds them up and away
    jam = lambda k: G(f=0.05 * k, u=-0.16, yaw=32, cy=-4, lean=10 + 3 * k, cl=8, nod=4, LF=(0.3, -0.06, 0), RF=(-0.28, 0.08, 0), tR=(0.8, 0.2, -0.45), **{**WAIST, 'at': (0.08 + 0.06 * k, 0.27, -0.33)})
    blown = lambda k: G(f=-0.2, u=-0.08, yaw=22, cy=0, lean=16, cl=22, nod=8, LF=(0.24, -0.06, 0.24 + 0.04 * k), RF=(0.1, 0.06, 0.18 + 0.04 * k), kL=(1, -0.1, 0.5), kR=(1, 0.1, 0.5), tL=(0.8, 0, 0.3), tR=(0.8, 0, 0.3),
                        at=(0.1, 0.27, -0.28), gun=(0.86, 0, 0.5), fore=0.33)
    land = G(f=-0.05, u=-0.28, yaw=26, lean=16, cl=10, LF=(0.2, -0.08, 0), RF=(-0.26, 0.08, 0), tR=(0.8, 0.2, -0.45))
    flow('extricate.Windup', [(0, S()), (7, jam(0)), (12, jam(1))])
    flow('extricate.Strike', [(0, jam(1)), (2, blown(0), 'out'), (6, blown(1)), (10, land, 'even'), (14, land), (24, S())])


def redress():      # no windup: from the waist, in the middle of the dodge
    snap = lambda k: G(u=-0.18, yaw=30, cy=-2, lean=6, tilt=6, cl=6, LF=(0.24, -0.08, 0), RF=(-0.26, 0.1, 0), kick=k, **WAIST)
    flow('redress.Strike', [(0, snap(0)), (1, snap(0.9), 'even'), (3, snap(0.7)), (8, snap(0)), (15, S())])


def skyward_demise():      # deep into the knees; up, tucked, the rifle on what is below
    deep = lambda k: G(f=-0.04, u=-0.32 - 0.05 * k, yaw=14, lean=24, cl=14, nod=-6, LF=(0.16, -0.06, 0), RF=(-0.2, 0.07, 0), at=(0.12, 0.14, -0.28), gc=(0.7, -0.6, 0.35))
    spring = G(u=0.08, yaw=14, lean=4, cl=-2, nod=-8, LF=(0.08, -0.03, 0.14), RF=(-0.22, 0.04, 0.12), tL=(0.1, 0, -1), tR=(0, 0, -1), at=(0.2, 0.08, -0.18), gc=(0.45, -0.5, 0.75))
    tuck = hanging(LF=(0.24, -0.04, 0.44), RF=(0.08, 0.05, 0.36), kR=(1, 0.1, 0.4), tR=(0.5, 0, -0.9), gun=(0.62, 0, -0.78))
    flow('skyward_demise.Windup', [(0, S()), (13, deep(0)), (21, deep(1))])
    flow('skyward_demise.Strike', [(0, deep(1)), (3, spring, 'out'), (9, tuck), (17, tuck), (28, S())])


# ---------------------------------------------------------------- from the air

def destiny_closes_in():      # up with one knee drawn, aiming steeply down
    flow('destiny_closes_in.Windup', [(0, S()), (3, G(u=-0.16, lean=10)), (9, hanging()), (12, hanging())])
    shot('destiny_closes_in', hanging, 1.0, 11, 24)


def fate_encumbers_its_prey():      # the bolt worked, leaning further over them
    over = lambda **k: hanging(**{**dict(f=0.04, lean=16, cl=16, nod=20, gun=(0.62, 0, -0.78)), **k})
    bolt = lambda back: over(fore=0.17 - 0.1 * back, lift=0.09)
    flow('fate_encumbers_its_prey.Windup', [(0, hanging()), (3, bolt(0)), (5, bolt(1), 'out'), (8, bolt(0), 'in'), (12, over())])
    shot('fate_encumbers_its_prey', over, 1.0, 11, 24)


def witness_to_the_end():      # the rifle upright against the brow; then swung down for the last shot
    vow = lambda k: hanging(lean=2, cl=4, nod=12 + 4 * k, cock=0, yaw=14, cy=2, at=(0.28, 0.05, -0.22), gun=UPRIGHT, fore=0.2, LF=(0.1, -0.02, 0.18), RF=(-0.06, 0.03, 0.1), tL=(0.2, 0, -1), kL=(1, -0.1, 0))
    last = lambda **k: hanging(**{**dict(lean=14, cl=14, nod=18, gun=(0.66, 0, -0.75)), **k})
    flow('witness_to_the_end.Windup', [(0, hanging()), (7, vow(0)), (18, vow(1)), (25, last(), 'in'), (30, last())])
    shot('witness_to_the_end', last, 1.7, 15, 28)


# ---------------------------------------------------------------- held aim

def sweeping(a, **k):
    """kneeling(), the rifle swung a degrees to the right."""
    t = math.radians(a)
    return kneeling(**{**dict(cy=a, look=a, gun=(math.cos(t), math.sin(t), 0)), **k})

def take_aim():      # down on one knee, the barrel passed slowly over the ground ahead; the shots are taken from there
    pan = [(f, sweeping(13 * math.sin(2 * math.pi * f / 75)), 'even') for f in range(3, 76, 3)]
    flow('take_aim.Windup', [(0, S()), (14, sweeping(0)), (30, sweeping(0))])
    flow('take_aim.Strike', [(0, sweeping(0))] + pan + [(92, S())])
    flow('take_aim.Strike2', [(0, sweeping(0)), (1, sweeping(0, kick=1.3), 'even'), (4, sweeping(0, kick=1.0)), (12, sweeping(0))]
         + [(f, sweeping(10 * math.sin(2 * math.pi * (f - 12) / 63)), 'even') for f in range(15, 76, 3)] + [(92, S())])


def tracking_shot():      # Worldpiercer: flat on the ground behind the rifle, and not a movement
    def prone(k=0.0):
        return aimed(f=-0.2 - 0.07 * k, u=-0.72, yaw=8, cy=2, lean=76, cl=-10, nod=8 - 8 * k, cock=5, LF=(-1.0 - 0.05 * k, -0.12, -0.01), RF=(-1.0 - 0.05 * k, 0.12, -0.01), kL=(0.1, -1, 0.3), kR=(0.1, 1, 0.3),
                     tL=(-1, -0.3, -0.12), tR=(-1, 0.3, -0.12), at=None, gw=(0.24 - 0.08 * k, -0.08, -0.06), gun=(1, 0, 0.02 + 0.1 * k), fore=0.3, eR=(0.6, 1, 0.2), eL=(0.6, -1, 0.2))
    down = G(f=0.0, u=-0.42, yaw=12, lean=36, cl=14, LF=(0.22, -0.06, 0), RF=(-0.42, 0.08, 0.06), tR=(0.1, 0, -1), kR=(1, 0.2, -0.3), at=(0.24, 0.1, -0.24), gun=(1, 0, 0.1))
    back = aimed(f=-0.12, u=-0.6, yaw=10, cy=2, lean=56, cl=6, LF=(-0.45, -0.12, 0.06), RF=(-0.7, 0.12, 0.05), kL=(0.6, -1, 0), kR=(0.6, 1, 0), tL=(-0.2, -0.1, -1), tR=(-0.6, 0.1, -0.8), at=None, gw=(0.26, -0.06, -0.12), gun=(1, 0, 0.05), fore=0.3)
    flow('tracking_shot.Channel', [(0, S()), (7, down, 'even'), (12, back, 'even'), (18, prone(), 'out'), (63, prone())])
    flow('tracking_shot.Strike', [(0, prone()), (2, prone(1), 'out'), (6, prone(0.9)), (14, prone(0.3)), (20, back, 'even'), (26, down, 'even'), (36, S())])


def soulseeker():      # fired, and then followed: head bowed, one hand steering the bullet through the air
    def steer(f):
        t = f / 11
        return lowered(u=-0.05 + 0.006 * math.sin(t), cl=5, nod=14, look=5 * math.sin(t * 0.8), Lc=(0.36, -0.12 + 0.13 * math.sin(t), -0.04 + 0.07 * math.sin(2 * t)),
                       hL=(1, 0.7 * math.cos(t), 0.2 + 0.4 * math.sin(2 * t)))
    flow('soulseeker.Windup', [(0, S()), (9, aimed()), (22, aimed(u=-0.12))])
    flow('soulseeker.Strike', [(0, aimed(u=-0.12)), (1, aimed(u=-0.12, kick=0.9), 'even'), (4, aimed(u=-0.12, kick=0.7)), (8, aimed(u=-0.1)), (17, steer(17))]
         + [(f, steer(f), 'even') for f in range(20, 123, 3)] + [(136, S())])


# ---------------------------------------------------------------- Schemas: instant; something shaped before the face

def shaping(**k):
    return lowered(**{**dict(u=-0.05, cl=3, nod=4, Lc=(0.32, -0.12, 0.0), hL=(0.3, 0.2, 1)), **k})

def schema(id, *steps, end=22):
    """A Schema's .Strike: the hand up before the face, then its own steps [(frame, shaping arguments, how), ...]."""
    flow(id + '.Strike', [(0, S()), (4, shaping(**steps[0][1]) if steps[0][0] == 4 else shaping(), 'out')]
         + [(f, shaping(**a), how) for f, a, how in steps if f != 4] + [(end, S())])


def accrual_schema():      # flicked out one way and the other: it ricochets
    schema('accrual_schema', (7, dict(Lc=(0.34, -0.36, 0.06), hL=(0.5, -1, 0.3), look=-8), 'in'), (9, dict(Lc=(0.34, -0.36, 0.06), hL=(0.5, -1, 0.3), look=-8), 'even'),
           (12, dict(Lc=(0.42, 0.04, 0.1), hL=(0.6, 0.9, 0.3), look=8), 'in'), (16, dict(Lc=(0.42, 0.04, 0.1), hL=(0.6, 0.9, 0.3), look=8), 'even'), end=25)


def aggregation_schema():      # clenched and pulled in: more behind it
    fist = dict(u=-0.1, lean=6, cl=10, nod=6, Lc=(0.2, -0.17, -0.2), hL=(0.2, 0.35, 1))
    schema('aggregation_schema', (4, dict(Lc=(0.42, -0.12, 0.02), hL=(1, 0, 0.5)), 'out'), (8, fist, 'in'), (14, fist, 'even'))


def arbitration_schema():      # a coin off the thumb, and caught
    schema('arbitration_schema', (4, dict(Lc=(0.32, -0.12, -0.18), hL=(1, 0.2, 0.1)), 'out'), (6, dict(Lc=(0.33, -0.12, -0.04), hL=(0.6, 0.1, 0.8), nod=-6), 'in'),
           (9, dict(Lc=(0.33, -0.12, -0.08), hL=(0.8, 0.1, 0.5), nod=-4), 'even'), (11, dict(Lc=(0.35, -0.1, 0.06), hL=(0.8, 0.3, 0.3), nod=0), 'in'), (13, dict(Lc=(0.28, -0.13, -0.12), hL=(0.8, 0.3, -0.1)), 'out'), end=21)


def extension_schema():      # run out along the barrel, as far as the arm goes
    level = dict(yaw=24, cy=4, at=(0.08, 0.2, -0.3), gun=(1, 0, 0.04))
    far = dict(level, f=0.04, lean=6, Lc=(0.47, -0.05, -0.18), hL=(1, 0.1, 0.1))
    schema('extension_schema', (4, dict(level, Lc=(0.22, 0.0, -0.16), hL=(1, 0.2, 0.3)), 'out'), (11, far, 'smooth'), (15, far, 'even'))


def marking_shot():      # Inclusion Schema: one finger, picking someone out
    tap = dict(f=0.02, yaw=22, Lc=(0.44, -0.12, 0.04), hL=(1, 0, 0.0))
    schema('marking_shot', (4, dict(yaw=16, Lc=(0.28, -0.14, 0.06), hL=(1, 0, 0.5)), 'out'), (7, tap, 'in'), (14, tap, 'even'))


def crippling_pursuit():      # Negation Schema: the palm turned over, and pressed down
    press = dict(u=-0.1, cl=8, nod=10, Lc=(0.34, -0.14, -0.3), hL=(1, 0.1, 0.05))
    schema('crippling_pursuit', (4, dict(Lc=(0.32, -0.12, 0.02), hL=(0.9, 0, 0.6)), 'out'), (7, dict(Lc=(0.34, -0.13, 0.04), hL=(0.9, 0.1, -0.4)), 'even'), (12, press, 'in'), (16, press, 'even'), end=24)


def repetition_schema():      # a slow circle, closed on itself
    ring = lambda a: dict(Lc=(0.37, -0.12 + 0.1 * math.sin(math.radians(a)), 0.0 + 0.1 * math.cos(math.radians(a))), hL=(1, 0, 0.3))
    schema('repetition_schema', (4, ring(0), 'out'), *[(4 + i, ring(36 * i), 'even') for i in range(1, 11)], (18, dict(Lc=(0.3, -0.12, -0.04), hL=(0.3, 0.3, 1)), 'out'), end=27)


def verification_schema():      # the edge of the hand, straight through it
    chop = dict(f=0.03, yaw=24, lean=6, cl=8, Lc=(0.45, -0.12, -0.12), hL=(1, 0.05, -0.15))
    schema('verification_schema', (4, dict(yaw=0, Lc=(0.14, -0.3, 0.1), hL=(-0.1, 0, 1)), 'out'), (6, dict(yaw=0, Lc=(0.14, -0.3, 0.1), hL=(-0.1, 0, 1)), 'even'), (9, chop, 'in'), (15, chop, 'even'), end=24)


# ---------------------------------------------------------------- focus and tricks

def random_schemas():      # shuffled through like a fan of cards; one of them snatched
    fan = lambda k: shaping(Lc=(0.37 - 0.05 * abs(k), -0.12 + 0.16 * k, 0.03 - 0.05 * abs(k)), hL=(0.6, 0.9 * k, 0.8), look=6 * k)
    snatch = shaping(u=-0.08, cl=8, Lc=(0.22, -0.18, -0.12), hL=(0.2, 0.3, 1))
    flow('random_schemas.Windup', [(0, S()), (4, fan(-1)), (8, fan(1)), (12, fan(-1)), (15, fan(1)), (18, fan(-0.8)), (21, fan(0.2))])
    flow('random_schemas.Strike', [(0, fan(0.2)), (2, shaping(Lc=(0.44, -0.12, 0.05), hL=(1, 0, 0.3)), 'in'), (6, snatch, 'out'), (13, snatch), (22, S())])


def century_caliber():      # the rifle held close, one breath, and settled down into their boots
    close = lambda k: G(u=-0.04 + 0.02 * k, yaw=12, cy=3, lean=1, cl=4 - 7 * k, nod=8 - 8 * k, at=(0.24, 0.07, -0.34), gc=(0.12, -0.3, 0.95), fore=0.28)
    settle = G(u=-0.2, yaw=16, lean=7, cl=8, LF=(0.24, -0.1, 0), RF=(-0.24, 0.1, 0), at=(0.2, 0.1, -0.32), gc=(0.55, -0.6, 0.55))
    flow('century_caliber.Windup', [(0, S()), (6, close(0)), (15, close(1))])
    flow('century_caliber.Strike', [(0, close(1)), (6, settle), (12, settle), (22, S())])


def flurry():      # the shoulders rolled, the rifle spun once round the hand, and they can't keep still
    roll = G(u=-0.03, yaw=-10, cy=-8, cl=-4, cock=8, at=(0.1, 0.3, -0.32), gun=(1, 0.1, 0), Lc=(0.08, -0.32, -0.36), hL=(0.2, -0.2, -1))
    def spin(a):
        t = math.radians(a)
        return G(u=-0.06, yaw=-14, cy=-8, cl=2, at=(0.22, 0.36, -0.2), eR=(-0.3, 1, -0.5), gun=(math.cos(t), 0.12, math.sin(t)), Lc=(0.08, -0.34, -0.34), hL=(0.2, -0.3, -1))
    bounce = lambda u, side: G(u=u, r=0.03 * side, yaw=18, tilt=4 * side, lean=6, cl=6, cock=-4 * side, LF=(0.18, -0.07, 0), RF=(-0.18, 0.07, 0))
    flow('flurry.Windup', [(0, S()), (5, roll), (8, spin(0))] + [(8 + i, spin(36 * i), 'even') for i in range(1, 11)] + [(21, bounce(-0.14, 0), 'out')])
    flow('flurry.Strike', [(0, bounce(-0.14, 0)), (4, bounce(-0.03, 1)), (8, bounce(-0.14, 1)), (12, bounce(-0.03, -1)), (16, bounce(-0.14, -1)), (24, S())])


def dreadful_fixation():      # the rifle forgotten; only the stare
    stare = lambda k: lowered(f=0.03 * k, u=-0.06 - 0.03 * k, lean=5 + 4 * k, cl=10 + 8 * k, nod=2 + 6 * k, Lc=(0.06, -0.28, -0.4), hL=(0, 0, -1))
    flow('dreadful_fixation.Windup', [(0, S()), (6, stare(0)), (12, stare(0.7))])
    flow('dreadful_fixation.Strike', [(0, stare(0.7)), (4, stare(1.2), 'out'), (20, stare(1.1)), (32, S())])


def refraction_cloak():      # side-on, an arm swept across, and gone behind it
    open_ = lowered(u=-0.05, yaw=-4, Lc=(0.06, -0.46, -0.08), hL=(0.1, -1, 0.1))
    hide = lambda k: G(u=-0.24 - 0.04 * k, yaw=52, cy=10, lean=8, cl=16, look=-6, nod=16, LF=(0.2, -0.04, 0), RF=(-0.2, 0.06, 0), at=(0.04, 0.32, -0.36), gun=(0.45, 0.6, -0.55),
                       Lc=(0.3, -0.02, 0.05), hL=(0.1, 0.9, 0.35), eL=(0.4, -1, 0.1))
    flow('refraction_cloak.Windup', [(0, S()), (4, open_, 'out'), (12, hide(0))])
    flow('refraction_cloak.Strike', [(0, hide(0)), (5, hide(1)), (9, hide(1)), (17, S())])


def retaliate():      # Elusive Redress: on the balls of the feet, the barrel beckoning
    toes = lambda **k: G(**{**dict(u=0.0, yaw=26, lean=3, cl=3, nod=-4, LF=(0.15, -0.05, 0.05), RF=(-0.14, 0.05, 0.06), tL=(0.7, 0, -0.7), tR=(0.7, 0.1, -0.7), at=(0.08, 0.22, -0.36), gun=(0.93, 0, -0.36), fore=0.32), **k})
    call = toes(u=0.01, gun=(0.93, 0, 0.12))
    flow('retaliate.Windup', [(0, S()), (6, toes())])
    flow('retaliate.Strike', [(0, toes()), (4, call, 'out'), (7, toes()), (11, call, 'out'), (14, toes()), (23, S())])


def trap():      # Ensnare: tossed low, underhand
    back = lowered(u=-0.14, yaw=-14, lean=10, cl=8, LF=(-0.1, -0.05, 0), RF=(0.16, 0.05, 0), Lc=(-0.2, -0.3, -0.36), hL=(-0.4, 0, -1), eL=(-1, -0.5, 0))
    toss = lowered(f=0.05, u=-0.12, yaw=20, cy=8, lean=6, cl=4, LF=(-0.1, -0.05, 0), RF=(0.16, 0.05, 0), Lc=(0.46, -0.16, -0.06), hL=(1, 0, 0.5))
    flow('trap.Windup', [(0, S()), (8, back), (12, back)])
    flow('trap.Strike', [(0, back), (3, toss, 'in'), (8, toss), (17, S())])


ABILITIES = [snapshot, deadshot, pierce_the_wound, flickershots, banish, execution, mark_of_the_unmaker, strain_reduction_shot, mental_weapon,
             dodging_shot, extricate, redress, skyward_demise, destiny_closes_in, fate_encumbers_its_prey, witness_to_the_end,
             take_aim, tracking_shot, soulseeker,
             accrual_schema, aggregation_schema, arbitration_schema, extension_schema, marking_shot, crippling_pursuit, repetition_schema, verification_schema,
             random_schemas, century_caliber, flurry, dreadful_fixation, refraction_cloak, retaliate, trap]
