# SPDX-License-Identifier: GPL-3.0-or-later
import bpy, sys, os, re, math, json
from mathutils import Vector, Matrix, Euler

a = sys.argv[sys.argv.index("--")+1:]
GLB, FLAGS, ANIMDIR, OUT, CW, CH, NF, LIST = a[0], a[1], a[2], a[3], int(a[4]), int(a[5]), int(a[6]), a[7]
os.makedirs(OUT, exist_ok=True)
wanted = [x.strip() for x in LIST.split(",") if x.strip()]

def parse_anim(path):
    txt = open(path, encoding="utf-8", errors="ignore").read()
    m = re.search(r"endTime\s+([\d.]+)", txt); end = float(m.group(1)) if m else 0.0
    tracks = {}
    pat = re.compile(r"anim\s+(?:([\w.]+)\s+(\w+)\s+)?(\w+)\s+\d+\s+\d+\s+\d+;\s*(animData\s*\{(.*?)\n\})?", re.S)
    for mt in pat.finditer(txt):
        chan, bone, block = mt.group(2), mt.group(3), mt.group(5)
        if not chan or not block: continue
        k = re.search(r"keys\s*\{(.*?)\}", block, re.S)
        if not k: continue
        pts = []
        for line in k.group(1).strip().splitlines():
            p = line.strip().rstrip(";").split()
            if len(p) >= 2:
                try: pts.append((float(p[0]), float(p[1])))
                except ValueError: pass
        if pts: tracks.setdefault(bone, {})[chan] = pts
    return tracks, end

def sample(pts, t):
    if not pts: return None
    if t <= pts[0][0]: return pts[0][1]
    if t >= pts[-1][0]: return pts[-1][1]
    for i in range(len(pts)-1):
        t0,v0 = pts[i]; t1,v1 = pts[i+1]
        if t0 <= t <= t1: return v0 if t1==t0 else v0+(v1-v0)*((t-t0)/(t1-t0))
    return pts[-1][1]

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=GLB)
sc = bpy.context.scene
meshes=[o for o in sc.objects if o.type=="MESH"]
arm = next((o for o in sc.objects if o.type=="ARMATURE"), None)

hide = set(json.load(open(os.path.join(os.path.dirname(FLAGS), "hide.json")))["hide"])
flags = json.load(open(FLAGS))["meshes"]
for i, ob in enumerate(meshes):
    if i in hide:
        ob.hide_render = True
print(f"[info] ocultadas {len(hide)} mallas low-poly de {len(meshes)}")
for i, ob in enumerate(meshes):
    f = flags[i] if i < len(flags) else None
    if not f: continue
    # Aurora GXCull.cpp:24 -- "Swap front/back to match hardware convention".
    # GX_CULL_FRONT llega al hardware como CULL_BACK y viceversa. Asi que
    # POBJ_FLAG.CULLFRONT == descartar caras TRASERAS == convencion estandar:
    # backface culling a secas, SIN voltear normales.
    if f["cullFront"]:
        for sl in ob.material_slots:
            if sl.material: sl.material.use_backface_culling = True
    elif f["cullBack"]:
        # descartar caras frontales: Blender no lo hace nativo -> voltear + cull
        ob.data.flip_normals()
        for sl in ob.material_slots:
            if sl.material: sl.material.use_backface_culling = True
    else:
        for sl in ob.material_slots:
            if sl.material: sl.material.use_backface_culling = False

# Sin alfa. El volcado del .dat dice XLU=0 en las 59 mallas, y HSD_SetupPEMode
# (melee/src/sysdolphin/baselib/state.c:203) hace alpha compare ALWAYS cuando XLU
# esta limpio: sin test de alfa y sin blending. Todo opaco.
# Conectar el canal alfa de la textura inventa una transparencia que el juego no tiene
# -- sintoma: la gorra se volvia translucida y se veia el craneo a traves.
for m in bpy.data.materials:
    if not m.use_nodes: continue
    nt = m.node_tree
    b = next((x for x in nt.nodes if x.type=='BSDF_PRINCIPLED'), None)
    if b and 'Alpha' in b.inputs:
        for lk in [l for l in nt.links if l.to_socket == b.inputs['Alpha']]:
            nt.links.remove(lk)
        b.inputs['Alpha'].default_value = 1.0
    for n in nt.nodes:
        if n.type == 'TEX_IMAGE' and n.image:
            n.interpolation = 'Closest'
    if b:
        if 'Specular IOR Level' in b.inputs: b.inputs['Specular IOR Level'].default_value=0.05
        if 'Roughness' in b.inputs: b.inputs['Roughness'].default_value=0.9
    try: m.blend_method = 'OPAQUE'
    except Exception: pass

CHAN={"rotateX":("rot",0),"rotateY":("rot",1),"rotateZ":("rot",2),
      "translateX":("loc",0),"translateY":("loc",1),"translateZ":("loc",2),
      "scaleX":("scl",0),"scaleY":("scl",1),"scaleZ":("scl",2)}
# Reposo local de cada hueso respecto a su padre, descompuesto en TRS.
# MayaAnim da la transformacion LOCAL ABSOLUTA; pose_bone.location en Blender es un
# desplazamiento RELATIVO al reposo. Confundirlos deforma el skinning (poligonos estirados).
restTRS = {}
if arm:
    for pb in arm.pose.bones:
        b = pb.bone
        rl = (b.parent.matrix_local.inverted() @ b.matrix_local) if b.parent else b.matrix_local.copy()
        t, q, sc_ = rl.decompose()
        restTRS[pb.name] = (rl, t, q.to_euler('XYZ'), sc_)

def apply_frame(tracks, t):
    if not arm: return
    for pb in arm.pose.bones:
        tr = tracks.get(pb.name)
        rl, rt, rr, rs = restTRS[pb.name]
        if not tr:
            pb.matrix_basis = Matrix.Identity(4)
            continue
        loc = list(rt); rot = list(rr); scl = list(rs)
        for chan, pts in tr.items():
            if chan not in CHAN: continue
            kind, idx = CHAN[chan]
            v = sample(pts, t)
            if v is None: continue
            if kind == "rot": rot[idx] = v
            elif kind == "loc": loc[idx] = v
            else: scl[idx] = v
        anim_local = (Matrix.Translation(Vector(loc))
                      @ Euler(rot, 'XYZ').to_matrix().to_4x4()
                      @ Matrix.Diagonal(Vector(scl).to_4d()))
        pb.matrix_basis = rl.inverted() @ anim_local

def world_bbox():
    dg = bpy.context.evaluated_depsgraph_get()
    mn=Vector((1e9,)*3); mx=Vector((-1e9,)*3)
    for o in meshes:
        ev=o.evaluated_get(dg)
        for c in ev.bound_box:
            w=ev.matrix_world@Vector(c)
            mn=Vector(min(mn[i],w[i]) for i in range(3)); mx=Vector(max(mx[i],w[i]) for i in range(3))
    return mn,mx

# Melee keeps a character's root motion on TransN (JOBJ_1): a jump animation really
# translates the skeleton upward, a dash attack really slides it forward. The mod moves
# the player itself, so that motion must NOT also be baked into the sprite -- and, worse,
# if the camera is framed on the union of every frame of every action, the root motion of
# the ledge jumps and the up special blows the bounding box up and every character comes
# out tiny. Mario rendered 9 pixels tall inside a 45 pixel cell that way.
#
# So everything is measured and framed relative to the root instead.
def root_pos():
    if arm is None:
        return Vector((0.0, 0.0, 0.0))
    for nm in ("JOBJ_1", "JOBJ_0"):
        pb = arm.pose.bones.get(nm)
        if pb is not None:
            return arm.matrix_world @ pb.head
    return Vector((0.0, 0.0, 0.0))

# --- pase 1: bbox global sobre TODAS las animaciones y frames ---
files=[]
for name in wanted:
    p=os.path.join(ANIMDIR, f"PlyMario5K_Share_ACTION_{name}_figatree.anim")
    if os.path.exists(p): files.append((name,p))
    else: print(f"[warn] falta {name}")
cache={}
samples=[]        # (minx, maxx, minz, maxz, action) per frame, root-relative
for name,p in files:
    tr,end = parse_anim(p); cache[name]=(tr,end)
    for i in range(NF):
        apply_frame(tr, end*i/max(NF-1,1) if end>0 else 0)
        bpy.context.view_layer.update()
        mn,mx = world_bbox()
        rp = root_pos()
        mn = mn - rp; mx = mx - rp          # root-relative: cancel the root motion
        samples.append((mn.x, mx.x, mn.z, mx.z, name))

# A handful of actions put the body a long way from its root -- hanging off a ledge,
# lying on the floor after a knockdown, a throw that swings the victim out wide. Framing
# the camera on the union of ALL of them is what made every sprite 22% of its cell once
# the action list grew from 29 to 89. Take a percentile instead and let those few clip:
# a slightly cropped ledge hang beats a fighter too small to read.
def pct(values, q):
    vs = sorted(values)
    if not vs:
        return 0.0
    k = min(len(vs) - 1, max(0, int(round(q * (len(vs) - 1)))))
    return vs[k]

LO, HI = 0.02, 0.98
lo_x = pct([s[0] for s in samples], LO)
hi_x = pct([s[1] for s in samples], HI)
lo_z = min(0.0, pct([s[2] for s in samples], LO))   # the feet are the floor of the cell
hi_z = pct([s[3] for s in samples], HI)

class _S:
    pass
size = _S(); size.x = hi_x - lo_x; size.z = hi_z - lo_z
GMN = Vector((lo_x, 0.0, lo_z)); GMX = Vector((hi_x, 0.0, hi_z))

worst = max(samples, key=lambda s: s[3])
print(f"[bbox] relativo a la raiz, percentil {int(HI*100)}: "
      f"alto={size.z:.2f} ancho={size.x:.2f}  ({len(files)} anims, {len(samples)} frames)")
print(f"[bbox] la pose mas alta es {worst[4]} a {worst[3]:.2f}; se recorta si se pasa")

_e=[i.identifier for i in sc.render.bl_rna.properties["engine"].enum_items]
sc.render.engine=next((x for x in ("BLENDER_EEVEE_NEXT","BLENDER_EEVEE") if x in _e), _e[0])
sc.render.resolution_x, sc.render.resolution_y = CW*8, CH*8
sc.render.film_transparent=True; sc.view_settings.view_transform="Standard"
sc.render.image_settings.color_mode="RGBA"
sc.world=bpy.data.worlds.new("w"); sc.world.use_nodes=True
sc.world.node_tree.nodes["Background"].inputs[0].default_value=(0.5,0.5,0.55,1)
sc.world.node_tree.nodes["Background"].inputs[1].default_value=0.85

cd=bpy.data.cameras.new("c"); cd.type="ORTHO"
# The render is taller than it is wide, so ortho_scale spans the VERTICAL.
#
# CELL_UNITS, when given, is MeleeUnits.CellUnits from the mod: how many Melee world
# units one sprite cell is supposed to cover. Honouring it is what makes the drawn
# fighter exactly as big as the one the physics is moving -- otherwise the sprite's
# scale is whatever the animations happened to need and the two drift apart.
# Without it, fall back to fitting the poses.
# Render with room to spare and let the packer do the final framing. Trying to land
# the character exactly inside the cell from here means getting the root height, the
# percentile bounds and the foot padding all right at once, and getting any of them
# wrong crops his head -- which is exactly what happened. The packer can simply LOOK
# at the rendered pixels, so that is where the fit belongs.
cd.ortho_scale = max(size.z, size.x*CH/CW) * 1.7
print(f"[cam] ortho_scale={cd.ortho_scale:.2f} con margen; el encuadre final lo hace el empaquetador")
# Where the feet sit inside the cell, as a fraction of the cell height. The mod anchors
# the sprite at (cell height - FootPadding), so leave the same gap here.
FOOT_PAD = 2.0 / CH
print(f"[cam] ortho_scale={cd.ortho_scale:.2f} -> el personaje ocupa "
      f"{100.0*size.z/cd.ortho_scale:.0f}% de la celda")
cam=bpy.data.objects.new("c",cd); sc.collection.objects.link(cam); sc.camera=cam
r=math.radians(90); R=max(size.x, size.z)*8 + 100.0
cam.rotation_euler=(math.radians(90),0,r)

def aim_camera():
    """Keep the character put: the camera follows the root, feet near the cell's floor."""
    rp = root_pos()
    bottom = rp.z + GMN.z
    cam.location = (rp.x + math.sin(r)*R,
                    rp.y - math.cos(r)*R,
                    bottom + cd.ortho_scale * (0.5 - FOOT_PAD))

aim_camera()
light_ctr = root_pos() + Vector((0.0, 0.0, size.z * 0.5))
for nm,loc,en in (("k",(-4,-7,4),1400),("f",(5,-5,0),900),("r",(0,5,3),700),("t",(0,-3,8),600)):
    l=bpy.data.lights.new(nm,"AREA"); l.energy=en; l.size=14
    o=bpy.data.objects.new(nm,l)
    o.location=light_ctr+Vector((loc[0]*math.cos(r)-loc[1]*math.sin(r), loc[0]*math.sin(r)+loc[1]*math.cos(r), loc[2]))
    o.rotation_euler=(math.radians(60),0,math.radians(30)+r); sc.collection.objects.link(o)

# --- pase 2: render ---
manifest={}
for name,p in files:
    tr,end = cache[name]
    d=os.path.join(OUT,name); os.makedirs(d, exist_ok=True)
    for i in range(NF):
        apply_frame(tr, end*i/max(NF-1,1) if end>0 else 0)
        bpy.context.view_layer.update()
        aim_camera()
        sc.render.filepath=os.path.join(d, f"f{i:02d}_")
        bpy.ops.render.render(write_still=True)
    manifest[name]={"frames":NF,"endTime":end,"bones":len(tr)}
    print(f"[ok] {name}  {NF}f  endTime={end:.0f}  huesos={len(tr)}")
json.dump(manifest, open(os.path.join(OUT,"manifest.json"),"w"), indent=1)
print("[done]")
