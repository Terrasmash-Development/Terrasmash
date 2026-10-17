# SPDX-License-Identifier: GPL-3.0-or-later
import bpy, sys, os, math, json
from mathutils import Vector
a = sys.argv[sys.argv.index("--")+1:]
GLB, FLAGS, OUT, CELL_W, CELL_H = a[0], a[1], a[2], int(a[3]), int(a[4])
os.makedirs(OUT, exist_ok=True)
flags = json.load(open(FLAGS))["meshes"]

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=GLB)
sc = bpy.context.scene
meshes = [o for o in sc.objects if o.type=="MESH"]
arms   = [o for o in sc.objects if o.type=="ARMATURE"]
acts   = list(bpy.data.actions)
print(f"[info] mallas={len(meshes)} armatures={len(arms)} acciones={len(acts)}")
if arms: print(f"[info] huesos={len(arms[0].data.bones)}")

# CULLFRONT del .dat -> invertir winding + backface culling en Blender
fl = 0
for i, ob in enumerate(meshes):
    f = flags[i] if i < len(flags) else None
    if f and f["cullFront"]:
        ob.data.flip_normals(); fl += 1
        for sl in ob.material_slots:
            if sl.material: sl.material.use_backface_culling = True
print(f"[info] winding corregido en {fl} mallas")

for m in bpy.data.materials:
    if not m.use_nodes: continue
    b = next((x for x in m.node_tree.nodes if x.type=='BSDF_PRINCIPLED'), None)
    for n in m.node_tree.nodes:
        if n.type=='TEX_IMAGE' and n.image:
            n.interpolation='Closest'
            if b: m.node_tree.links.new(n.outputs['Alpha'], b.inputs['Alpha'])
    if b:
        if 'Specular IOR Level' in b.inputs: b.inputs['Specular IOR Level'].default_value=0.05
        if 'Roughness' in b.inputs: b.inputs['Roughness'].default_value=0.9

mn=Vector((1e9,)*3); mx=Vector((-1e9,)*3)
for o in meshes:
    for c in o.bound_box:
        w=o.matrix_world@Vector(c)
        mn=Vector(min(mn[i],w[i]) for i in range(3)); mx=Vector(max(mx[i],w[i]) for i in range(3))
size,ctr = mx-mn,(mn+mx)/2

_e=[i.identifier for i in sc.render.bl_rna.properties["engine"].enum_items]
sc.render.engine = next((x for x in ("BLENDER_EEVEE_NEXT","BLENDER_EEVEE") if x in _e), _e[0])
sc.render.resolution_x, sc.render.resolution_y = CELL_W*8, CELL_H*8
sc.render.film_transparent=True
sc.view_settings.view_transform="Standard"
sc.world = bpy.data.worlds.new("w"); sc.world.use_nodes=True
sc.world.node_tree.nodes["Background"].inputs[0].default_value=(0.45,0.45,0.5,1)
sc.world.node_tree.nodes["Background"].inputs[1].default_value=0.8
sc.render.image_settings.color_mode="RGBA"

cd=bpy.data.cameras.new("c"); cd.type="ORTHO"; cd.ortho_scale=size.z*1.15
cam=bpy.data.objects.new("c",cd); sc.collection.objects.link(cam); sc.camera=cam
# perfil lateral: Melee mira a +X, camara en -Y mirando +Y lo da de frente, asi que 90deg
r = math.radians(90)
R = max(size.x,size.y)*8
cam.location=(ctr.x+math.sin(r)*R, ctr.y-math.cos(r)*R, ctr.z)
cam.rotation_euler=(math.radians(90),0,r)
for nm,loc,en in (("k",(-4,-7,4),1400),("f",(5,-5,0),900),("r",(0,5,3),700),("t",(0,-3,8),600)):
    l=bpy.data.lights.new(nm,"AREA"); l.energy=en; l.size=12
    o=bpy.data.objects.new(nm,l)
    o.location=ctr+Vector((loc[0]*math.cos(r)-loc[1]*math.sin(r), loc[0]*math.sin(r)+loc[1]*math.cos(r), loc[2]))
    o.rotation_euler=(math.radians(60),0,math.radians(30)+r); sc.collection.objects.link(o)

sc.render.filepath=os.path.join(OUT,"mario_side_")
bpy.ops.render.render(write_still=True)
print("[ok]")
