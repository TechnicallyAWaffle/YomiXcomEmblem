# The Commune: a humanoid standing at a lopsided angle, one half of it slipped down against the other along a glowing
# seam, with a swollen right arm it fires out of. Run by Art/common/build_unit.py. Clips: the shared set, plus warped_blast
# (Warped Blast: the arm raised straight out at the target, kicking back as it fires) and schism (Schism: it hugs itself,
# shuddering, then tears apart).


def build_mesh():
    m = MeshBuilder()
    humanoid(m, w=0.95, skip=('head', 'torso', 'hips', 'upper_arm', 'forearm', 'hand'))
    def b(f, r, u, hf, hr, hu, g, mat='Body'):
        c = V(f, r, u); m.cbox((c.x, c.y, c.z), (hr, hf, hu), g, mat)
    # Two halves that don't meet: the left one lower and further back.
    b(0.01, 0.085, 0.97, 0.1, 0.075, 0.1, 'hips'); b(-0.02, -0.085, 0.94, 0.09, 0.075, 0.1, 'hips')
    b(0.02, 0.1, 1.27, 0.11, 0.095, 0.2, 'spine'); b(-0.03, -0.1, 1.19, 0.1, 0.095, 0.19, 'spine')
    b(-0.01, -0.23, 1.37, 0.06, 0.05, 0.05, 'spine')                         # what holds the thin arm on
    b(0.0, 0.0, 1.22, 0.085, 0.012, 0.22, 'spine', 'Glow')                  # the seam
    b(0.0, 0.0, 0.96, 0.07, 0.012, 0.08, 'hips', 'Glow')
    b(0.02, 0.06, 1.6, 0.1, 0.055, 0.12, 'head'); b(-0.02, -0.06, 1.54, 0.1, 0.055, 0.12, 'head')   # the head, split too
    b(0.0, 0.0, 1.57, 0.08, 0.01, 0.12, 'head', 'Glow')
    b(0.125, 0.07, 1.62, 0.01, 0.02, 0.02, 'head', 'Glow')                  # one eye
    b(0.085, -0.06, 1.5, 0.01, 0.03, 0.008, 'head', 'Dark')
    # The firing arm: swollen toward the hand, hollow at the end. The other hangs thin.
    b(0, 0.27, 1.28, 0.06, 0.06, 0.14, 'upper_arm.R'); b(0, 0.27, 1.01, 0.085, 0.085, 0.14, 'forearm.R')
    b(0, 0.27, 0.83, 0.1, 0.1, 0.07, 'hand.R', 'Dark'); b(0, 0.27, 0.755, 0.06, 0.06, 0.012, 'hand.R', 'Glow')
    for f, r in ((0.09, 0), (-0.09, 0), (0, 0.09), (0, -0.09)): b(f, 0.27 + r, 0.75, 0.02, 0.02, 0.05, 'hand.R')
    b(0, -0.27, 1.24, 0.045, 0.045, 0.15, 'upper_arm.L'); b(0, -0.27, 0.98, 0.04, 0.04, 0.15, 'forearm.L')
    b(0, -0.27, 0.8, 0.045, 0.035, 0.07, 'hand.L', 'Dark')
    return m.finish()


def S(drop=0.0, lean=8, yaw=8, f=0.0, tilt=14):
    return {
        'hips': {'off': V(f, -0.05, -0.05 - drop), 'yaw': yaw, 'lean': 4, 'tilt': tilt * 0.6},
        'spine': {'yaw': 0, 'lean': lean, 'tilt': tilt}, 'head': {'yaw': -8, 'lean': -lean, 'tilt': -tilt * 2.6},
        'leg.L': (stance_foot('L', 0.1 + f, -0.08), V(1, -0.2, 0)), 'leg.R': (stance_foot('R', -0.08 + f, 0.04), V(1, 0.4, 0)),
        'arm.L': (V(0.08, -0.26, -0.54 - drop * 0.4), V(-0.4, -1, 0)), 'hand.L': {'dir': V(0.2, 0, -1)},
        'arm.R': (V(0.12, 0.26, -0.5), V(-0.5, 1, 0)), 'hand.R': {'dir': V(0.3, 0.1, -1)},
    }


def build_clips():
    keys('Idle', 0, 60, [(0, S()), (18, S(drop=0.02, tilt=17)), (34, S(tilt=12, yaw=12)), (60, S())])
    run_cycle(lambda **k: S(**k), lambda ph: {'arm.L': (V(0.14 if ph in (0, 1) else -0.14, -0.26, -0.5), V(-0.4, -1, 0)),
                                              'arm.R': (V(0.2, 0.2, -0.36), V(-0.5, 1, -0.2))}, stride=0.85, lean=14)
    dashes(lambda **k: S(**k))
    reactions(lambda **k: S(**k))
    guard = merge(S(drop=0.05), arm_R=(V(0.34, 0.0, -0.1), V(-0.2, 1, -0.3)), hand_R={'dir': V(0, -0.3, 1), 'fwd': V(1, 0, 0)})
    keys('Block', 0, 6, [(0, S()), (3, guard), (6, guard)])
    # Warped Blast: the arm swings up until the hand points straight at the target; firing throws it back.
    aim = merge(S(drop=0.03, yaw=-12, lean=4), arm_R=(V(0.56, 0.2, -0.06), V(-0.2, 1, -0.4)), hand_R={'dir': V(1, 0, 0)})
    kick = merge(S(drop=0.0, yaw=14, lean=-6, f=-0.04), arm_R=(V(0.4, 0.26, 0.16), V(-0.2, 1, -0.6)), hand_R={'dir': V(1, 0, 0.6)})
    for pre in ('', 'warped_blast.'):
        keys(pre + 'Windup', 0, 12, [(0, S()), (7, aim), (12, aim)])
        keys(pre + 'Strike', 0, 18, [(0, aim), (2, kick), (8, aim), (18, S())])
    # Schism: both arms wrapped round itself, shaking; then thrown wide as the other half leaves.
    hug = lambda t: merge(S(drop=0.14, lean=28, yaw=0, tilt=t), arm_L=(V(0.2, 0.14, -0.3), V(0, -1, -0.3)), arm_R=(V(0.22, -0.12, -0.24), V(0, 1, -0.3)))
    torn = merge(S(drop=0.02, lean=-14, yaw=0, tilt=24), arm_L=(V(0.0, -0.52, 0.06), V(0, -1, 0.2)), hand_L={'dir': V(0, -1, 0.3)},
                 arm_R=(V(0.0, 0.52, 0.1), V(0, 1, 0.2)), hand_R={'dir': V(0, 1, 0.3)})
    keys('schism.Windup', 0, 27, [(0, S()), (9, hug(10)), (13, hug(-8)), (17, hug(12)), (21, hug(-10)), (27, hug(4))])
    keys('schism.Strike', 0, 16, [(0, hug(4)), (3, torn), (8, torn), (16, S())])


PREVIEW = [('Idle', 0), ('Idle', 18), ('Run', 0), ('Block', 6), ('warped_blast.Windup', 12), ('warped_blast.Strike', 2),
           ('schism.Windup', 13), ('schism.Strike', 4), ('DashForward', 6), ('HitHeavy', 3), ('Stun', 0), ('Death', 24)]
