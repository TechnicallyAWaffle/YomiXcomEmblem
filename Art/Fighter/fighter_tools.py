# Fighter build helpers, run inside Blender after common/unit_tools.py (exec both into the same namespace): his mesh, his
# summoned weapons and their bones. The posing (V, solve, key, stance_foot...) and the mesh parts are unit_tools'.
# Not needed to edit the Fighter by hand: the .blend is the source.
import bpy, math
from mathutils import Vector

RIG, BODY = 'FighterRig', 'FighterBody'
WEAPONS = ('sword', 'dagger.L', 'dagger.R', 'axe')
CFG.update(rig=RIG, body=BODY, weapons=WEAPONS)


# ---------------------------------------------------------------- mesh

def build_mesh():
    """Rebuild the Fighter's body on MeshBuilder (run common/unit_tools.py first, then this file): each part rigidly
    weighted to one bone; gauntlets; etched arms; the summoned weapons."""
    m = MeshBuilder()
    def side(s, k, X):
        ax, lx = 0.27 * k, 0.1 * k                                                          # the arm's and leg's lines
        et = (0, 1, 2, 3) if s == 'L' else (4, 5, 6, 7)
        m.loft((ax, 0), [(1.14, 0.056, 0.058), (1.43, 0.072, 0.075)], 'upper_arm.' + s, 'Etched', [et[0], et[1], et[0], et[1]])
        m.joint((ax, 0, 1.14), 0.057, 'forearm.' + s)                                       # elbow
        m.loft((ax, 0), [(0.96, 0.05, 0.052), (1.14, 0.056, 0.058)], 'forearm.' + s, 'Etched', [et[2], et[3], et[2], et[3]])
        m.loft((ax, 0), [(0.87, 0.056, 0.058), (0.985, 0.068, 0.07)], 'forearm.' + s, 'Metal')   # gauntlet cuff
        m.loft((ax, 0), [(0.765, 0.056, 0.06), (0.88, 0.062, 0.065)], 'hand.' + s, 'Metal')      # gauntlet fist
        m.loft((lx, 0), [(0.48, 0.062, 0.068), (0.9, 0.084, 0.095)], 'thigh.' + s)
        m.joint((lx, 0, 0.48), 0.067, 'shin.' + s, width=0.0595)                                    # knee
        m.loft((lx, 0), [(0.07, 0.048, 0.052), (0.34, 0.064, 0.074, 0.008), (0.48, 0.061, 0.067)], 'shin.' + s)   # calf
        m.solid([Vector((lx + (0.058 if i & 1 else -0.058), 0.07 if i & 2 else -0.18,
                         (0.09 if i & 2 else 0.055) if i & 4 else 0.0)) for i in range(8)], 'foot.' + s)   # lower at the toe
    sym(side)
    m.loft((0, 0), [(0.87, 0.175, 0.105), (1.06, 0.158, 0.1)], 'hips')
    m.loft((0, 0), [(1.03, 0.158, 0.1), (1.24, 0.203, 0.122), (1.43, 0.216, 0.13), (1.48, 0.11, 0.085)], 'spine')   # waist, chest, shoulders
    m.loft((0, 0), [(1.41, 0.07, 0.07), (1.53, 0.064, 0.066)], 'head')                    # neck
    m.loft((0, -0.01), [(1.505, 0.092, 0.105), (1.58, 0.112, 0.116), (1.73, 0.108, 0.112)], 'head')   # jaw, skull

    # Curved sword (Rend The Flesh) on 'sword', in the right fist; the blade runs forward from it and sweeps up.
    cx, cz = -0.27, 0.825
    m.box((cx - 0.014, cx + 0.014), (-0.1, 0.08), (cz - 0.016, cz + 0.016), 'sword', 'Metal')     # grip
    m.box((cx - 0.03, cx + 0.03), (-0.12, -0.09), (cz - 0.07, cz + 0.07), 'sword', 'Metal')       # guard
    bm, metal = m.bm, m.mats['Metal']
    n = 6
    prev = None
    blade = []
    for i in range(n):
        t = i / (n - 1)
        y = -0.12 - 0.86 * t
        zc = cz + 0.2 * t * t
        h = 0.10 * (1.0 - 0.25 * t) if i < n - 1 else 0.02
        w = 0.009 if i < n - 1 else 0.004
        ring = [bm.verts.new((cx + dx, y, zc + dz)) for dx, dz in ((-w, -h * 0.35), (w, -h * 0.35), (w, h * 0.65), (-w, h * 0.65))]
        for v in ring: v[m.dl][m.groups['sword']] = 1.0
        if prev:
            for k in range(4): blade.append(bm.faces.new((prev[k], prev[(k + 1) % 4], ring[(k + 1) % 4], ring[k])))
        else:
            blade.append(bm.faces.new(ring))
        prev = ring
    blade.append(bm.faces.new(list(reversed(prev))))
    for f in blade:
        f.material_index = metal
        for l in f.loops: l[m.uvl].uv = (0.001, 0.001)

    # Daggers (Phantom Strike), one per fist, blades forward.
    for s, dx in (('L', 0.27), ('R', -0.27)):
        m.box((dx - 0.012, dx + 0.012), (-0.09, -0.07), (cz - 0.03, cz + 0.03), 'dagger.' + s, 'Metal')     # guard
        b0, b1 = -0.09, -0.36
        m.solid([Vector((dx + (0.006 if i & 1 else -0.006), b1 if i & 2 else b0,
                         cz + (1 if i & 4 else -1) * (0.005 if i & 2 else 0.024))) for i in range(8)], 'dagger.' + s, 'Metal')

    # Axe (Axe): a long haft through the right fist, a broad double-bitted head at its far end.
    m.taper(0.42, -0.72, (cx, cz), 0.015, 0.018, 0.015, 0.018, 'axe', 'Metal')                      # haft
    m.box((cx - 0.028, cx + 0.028), (-0.68, -0.52), (cz - 0.045, cz + 0.045), 'axe', 'Metal')       # eye
    for up in (1, -1):                                                                              # the two bits
        m.solid([Vector((cx + (1 if i & 1 else -1) * (0.003 if i & 4 else 0.02),
                         -0.6 + (1 if i & 2 else -1) * (0.19 if i & 4 else 0.06),
                         cz + up * (0.23 if i & 4 else 0.04))) for i in range(8)], 'axe', 'Metal')
    return m.finish()


def add_weapon(name, hand):
    """A new summoned weapon's bone in 'hand', laid out like the sword's, with its vertex group. Every action already in the
    file keys it hidden (scale 0); without that Unity would show it at full size in them. Then rebuild the mesh."""
    rig, body = bpy.data.objects[RIG], bpy.data.objects[BODY]
    if name in rig.data.bones: return
    for o in bpy.context.view_layer.objects: o.select_set(False)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode='EDIT')
    eb = rig.data.edit_bones
    b = eb.new(name); b.parent = eb[hand]; b.use_connect = False
    x = eb[hand].head.x
    b.head, b.tail, b.roll = (x, 0, 0.825), (x, -0.25, 0.825), eb['sword'].roll
    bpy.ops.object.mode_set(mode='OBJECT')
    body.vertex_groups.new(name=name)
    pb = rig.pose.bones[name]
    for act in bpy.data.actions:
        rig.animation_data.action = act
        if rig.animation_data.action_slot is None: rig.animation_data.action_slot = rig.animation_data.action_suitable_slots[0]
        pb.scale = (0, 0, 0)
        for fr in act.frame_range: pb.keyframe_insert('scale', frame=fr)
