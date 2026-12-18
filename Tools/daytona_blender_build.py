# Builds the Daytona track for the game from "Assets/GP90/Models/Daytona track.blend".
# Run with Blender 3.4 (the version the .blend was saved with), headless; the .blend itself is never saved:
#   blender -b "Assets/GP90/Models/Daytona track.blend" --python Tools/daytona_blender_build.py -- Assets/GP90/Models/Daytona [debug.json] [colliders-only]
# Writes Daytona.glb (visual) and Daytona_colliders.glb (Road / Pit / Offroad / Wall / WallAI meshes, Spawn /
# SpawnAhead markers and, if the .blend has a curve named "AI track", AI_000.. line markers).
# Then run GP90 > Rebuild Daytona Only in Unity. Material lists, spawn and pit-lane outline are specific to this track.
import bpy, bmesh, sys, os, json, math, time
from mathutils import Vector
from mathutils.bvhtree import BVHTree

args = sys.argv[sys.argv.index("--") + 1:]
OUT = args[0]                     # output folder (Assets/GP90/Models/Daytona)
DEBUG = args[1] if len(args) > 1 and args[1].endswith(".json") else None
os.makedirs(OUT, exist_ok=True)
t0 = time.time()

ASPHALT = {"m104", "m111", "m109", "m110"}
SKY = {"m100"}
FENCES = {"m21", "m11", "m19", "m229"}          # see-through fences still block cars
SPAWN = Vector((-158.0, 40.0, 0.0))            # main straight, just past the line (start line y ~57.5)
SPAWN_DIR = Vector((0.0, -1.0, 0.0))           # grid is north of the line: race runs towards -Y
GROUND_MAX_Z = 20.0
CELL = 1.0

def transparency(mat):
    if mat is None or not mat.use_nodes: return 0.0
    for n in mat.node_tree.nodes:
        if n.type == "TEX_IMAGE" and n.image and n.image.size[0] > 0:
            al = list(n.image.pixels)[3::4]
            return sum(1 for v in al if v < 0.5) / max(1, len(al))
    return 0.0
transp = {m.name: transparency(m) for m in bpy.data.materials}

# ---------------------------------------------------------------- optional hand-drawn AI line
# A curve (or edge-loop mesh) named "AI track" is the racing line for the AI, drawn in the driving direction.
# It is exported as markers AI_000, AI_001, ... and left out of the visuals and colliders.
from mathutils.geometry import interpolate_bezier
ai_points = []
for o in list(bpy.data.objects):
    if o.name.lower().replace("_", " ").strip() not in ("ai track", "ai line"): continue
    mw = o.matrix_world
    if o.type == "CURVE":
        for sp in o.data.splines[:1]:
            if sp.type == "BEZIER":
                bp = sp.bezier_points
                segs = len(bp) if sp.use_cyclic_u else len(bp) - 1
                for k in range(segs):
                    a, b = bp[k], bp[(k + 1) % len(bp)]
                    pts = interpolate_bezier(a.co, a.handle_right, b.handle_left, b.co, 9)
                    ai_points += [mw @ p for p in pts[:-1]]
            else:
                ai_points += [mw @ Vector(p.co[:3]) for p in sp.points]
    elif o.type == "MESH":
        me = o.data
        nbr = {}
        for e in me.edges:
            a, b = e.vertices
            nbr.setdefault(a, []).append(b); nbr.setdefault(b, []).append(a)
        if nbr:
            cur, prev, seen_ = next(iter(nbr)), None, set()
            while cur not in seen_:
                seen_.add(cur); ai_points.append(mw @ me.vertices[cur].co)
                nxt = [v for v in nbr[cur] if v != prev and v not in seen_]
                if not nxt: break
                prev, cur = cur, nxt[0]
    print("AI line from", o.name, o.type, len(ai_points), "points")
    bpy.data.objects.remove(o, do_unlink=True)
    break
else:
    print("AI line: none in the .blend (the game traces one)")

# ---------------------------------------------------------------- remove exact duplicates
meshes = [o for o in bpy.data.objects if o.type == "MESH"]
seen = {}
removed = 0
for o in meshes:
    mw = o.matrix_world
    key = (tuple(s.material.name if s.material else "" for s in o.material_slots),
           tuple(tuple(round(c, 3) for c in (mw @ v.co)) for v in o.data.vertices))
    if key in seen:
        bpy.data.objects.remove(o, do_unlink=True); removed += 1
    else:
        seen[key] = o
meshes = [o for o in bpy.data.objects if o.type == "MESH"]
print("DEDUP removed", removed, "kept", len(meshes))

# ---------------------------------------------------------------- collect world-space faces
faces = []   # (verts[list Vector], normal, material)
for o in meshes:
    mw = o.matrix_world; nm = mw.to_3x3().inverted().transposed()
    me = o.data
    wv = [mw @ v.co for v in me.vertices]
    for p in me.polygons:
        mi = p.material_index
        mat = o.material_slots[mi].material.name if mi < len(o.material_slots) and o.material_slots[mi].material else ""
        n = (nm @ p.normal)
        if n.length < 1e-9: continue
        faces.append(([wv[i] for i in p.vertices], n.normalized(), mat))
print("faces", len(faces))

def bvh_of(fl):
    verts, polys = [], []
    for vs, n, m in fl:
        base = len(verts); verts.extend(vs); polys.append(list(range(base, base + len(vs))))
    return BVHTree.FromPolygons(verts, polys, all_triangles=False, epsilon=0.0) if polys else None

def centre(vs): return sum(vs, Vector()) / len(vs)

# ripped meshes have mixed winding: treat down-facing flats as ground too, rewound to face up
up = [(f[0] if f[1].z > 0 else list(reversed(f[0])), Vector((f[1].x, f[1].y, abs(f[1].z))), f[2])
      for f in faces if abs(f[1].z) > 0.5 and f[2] not in SKY and centre(f[0]).z < GROUND_MAX_Z]
road = [f for f in up if f[2] in ASPHALT]
road_bvh = bvh_of(road)

def hits(bvh, p, dz=1.0):
    loc, nrm, idx, dist = bvh.ray_cast(Vector((p.x, p.y, p.z + dz)), Vector((0, 0, -1)), 2 * dz)
    return loc is not None

# non-asphalt flat faces surrounded by asphalt (start line, grid, painted inserts) are road too
inserts = []
others = []
for f in up:
    if f[2] in ASPHALT: continue
    c = centre(f[0])
    k = sum(1 for d in ((4, 0), (-4, 0), (0, 4), (0, -4)) if hits(road_bvh, c + Vector((d[0], d[1], 0)), 1.5))
    (inserts if k >= 3 else others).append(f)
# a material that is mostly used as a road insert (painted lines, start line) is road everywhere it lies flat
from collections import Counter
tot = Counter(f[2] for f in up if f[2] not in ASPHALT)
ins = Counter(f[2] for f in inserts)
road_paint = {m for m in ins if ins[m] >= 0.5 * tot[m]}
print("road paint materials", sorted(road_paint))
moved = [f for f in others if f[2] in road_paint]
others = [f for f in others if f[2] not in road_paint]
road += inserts + moved

# the pit lane is drivable but kept out of the road the racing line is traced on
PIT = [(-139, 86), (-115, 86), (-115, -128), (-105, -175), (-80, -205), (-50, -222), (-28, -228), (-28, -246),
       (-60, -237), (-95, -221), (-123, -189), (-136, -150), (-139, -100)]
def in_poly(x, y, poly):
    inside_ = False
    for k in range(len(poly)):
        (x1, y1), (x2, y2) = poly[k], poly[(k + 1) % len(poly)]
        if (y1 > y) != (y2 > y) and x < x1 + (y - y1) * (x2 - x1) / (y2 - y1): inside_ = not inside_
    return inside_
pit = [f for f in road if in_poly(centre(f[0]).x, centre(f[0]).y, PIT)]
road = [f for f in road if not in_poly(centre(f[0]).x, centre(f[0]).y, PIT)]
print("pit faces", len(pit))
road_bvh = bvh_of(road)

# offroad: opaque flat ground, but not roofs/tops of things standing on other ground
cand = [f for f in others if transp.get(f[2], 0) < 0.1]
cand_bvh = bvh_of(cand + road + pit)
offroad = []
for f in cand:
    c = centre(f[0])
    loc, nrm, idx, dist = cand_bvh.ray_cast(c - Vector((0, 0, 0.6)), Vector((0, 0, -1)), 50)
    if loc is None: offroad.append(f)
print("road", len(road), "(inserts", len(inserts), ") offroad", len(offroad), "of", len(cand), "t", round(time.time() - t0))
drive_bvh = bvh_of(road + pit + offroad)

# ---------------------------------------------------------------- walls from the model
wall = []
for f in faces:
    vs, n, m = f
    if abs(n.z) > 0.5 or m in SKY: continue
    if transp.get(m, 0) >= 0.1 and m not in FENCES: continue
    zs = [v.z for v in vs]
    if min(zs) > GROUND_MAX_Z or max(zs) - min(zs) < 0.4: continue
    c = centre(vs)
    base = Vector((c.x, c.y, min(zs)))
    flat_n = Vector((n.x, n.y, 0)).normalized() if Vector((n.x, n.y, 0)).length > 1e-6 else Vector((1, 0, 0))
    standing = False
    for off in (0.0, 1.0, -1.0, 2.5, -2.5):
        p = base + flat_n * off
        loc, nrm, idx, dist = drive_bvh.ray_cast(p + Vector((0, 0, 1.5)), Vector((0, 0, -1)), 4.0)
        if loc is not None and min(zs) < loc.z + 1.5 and max(zs) > loc.z + 0.4:
            standing = True; break
    if standing: wall.append(f)
print("model walls", len(wall), "t", round(time.time() - t0))

# ---------------------------------------------------------------- perimeter of the drivable area
lo = Vector((1e9, 1e9)); hi = Vector((-1e9, -1e9))
for vs, n, m in road + pit + offroad:
    for v in vs:
        lo.x = min(lo.x, v.x); lo.y = min(lo.y, v.y); hi.x = max(hi.x, v.x); hi.y = max(hi.y, v.y)
nx = int((hi.x - lo.x) / CELL) + 3; ny = int((hi.y - lo.y) / CELL) + 3
ox, oy = lo.x - CELL, lo.y - CELL
H = [[None] * ny for _ in range(nx)]
for i in range(nx):
    x = ox + (i + 0.5) * CELL
    col = H[i]
    for j in range(ny):
        loc, nrm, idx, dist = drive_bvh.ray_cast(Vector((x, oy + (j + 0.5) * CELL, GROUND_MAX_Z + 30)), Vector((0, 0, -1)), 400)
        if loc is not None: col[j] = loc.z
print("raster", nx, "x", ny, "t", round(time.time() - t0))

# keep only the area connected to the start (drops stray islands), then close 1-cell cracks
inside = [[H[i][j] is not None for j in range(ny)] for i in range(nx)]
# close: a cell with drivable neighbours on two opposite sides is drivable
closed_cells = []
for _ in range(2):
    add = []
    for i in range(1, nx - 1):
        for j in range(1, ny - 1):
            if not inside[i][j] and ((inside[i-1][j] and inside[i+1][j]) or (inside[i][j-1] and inside[i][j+1])):
                add.append((i, j))
    closed_cells.extend(add)
    for i, j in add:
        inside[i][j] = True
        nb = [H[a][b] for a, b in ((i-1, j), (i+1, j), (i, j-1), (i, j+1)) if H[a][b] is not None]
        H[i][j] = sum(nb) / len(nb) if nb else 0.0
si, sj = int((SPAWN.x - ox) / CELL), int((SPAWN.y - oy) / CELL)
reach = [[False] * ny for _ in range(nx)]
stack = [(si, sj)]
while stack:
    i, j = stack.pop()
    if i < 0 or j < 0 or i >= nx or j >= ny or reach[i][j] or not inside[i][j]: continue
    reach[i][j] = True
    stack += [(i+1, j), (i-1, j), (i, j+1), (i, j-1)]
# fill enclosed holes (cells not reachable from outside the grid through non-drivable cells)
outside = [[False] * ny for _ in range(nx)]
stack = [(0, 0)]
while stack:
    i, j = stack.pop()
    if i < 0 or j < 0 or i >= nx or j >= ny or outside[i][j] or reach[i][j]: continue
    outside[i][j] = True
    stack += [(i+1, j), (i-1, j), (i, j+1), (i, j-1)]
# small enclosed holes (cracks between ripped pieces) become drivable; big ones (lake, infield gaps) get walls
holes = big = 0
patch = []
seenh = [[False] * ny for _ in range(nx)]
for i0 in range(nx):
    for j0 in range(ny):
        if reach[i0][j0] or outside[i0][j0] or seenh[i0][j0]: continue
        comp, stack = [], [(i0, j0)]
        while stack:
            i, j = stack.pop()
            if i < 0 or j < 0 or i >= nx or j >= ny or seenh[i][j] or reach[i][j] or outside[i][j]: continue
            seenh[i][j] = True; comp.append((i, j))
            stack += [(i+1, j), (i-1, j), (i, j+1), (i, j-1)]
        if len(comp) <= 12:
            for i, j in comp: reach[i][j] = True
            holes += len(comp)
            patch.extend(comp)
        else:
            big += 1
print("filled crack cells", holes, "walled holes", big)

def ground(i, j):
    if 0 <= i < nx and 0 <= j < ny and H[i][j] is not None: return H[i][j]
    for r in range(1, 6):
        vals = [H[a][b] for a in range(i - r, i + r + 1) for b in range(j - r, j + r + 1)
                if 0 <= a < nx and 0 <= b < ny and H[a][b] is not None and reach[a][b]]
        if vals: return sum(vals) / len(vals)
    return 0.0

# wall quads on every cell edge between reachable and outside
perim = []
for i in range(nx):
    for j in range(ny):
        if not reach[i][j]: continue
        z = ground(i, j)
        x0, y0 = ox + i * CELL, oy + j * CELL
        x1, y1 = x0 + CELL, y0 + CELL
        for di, dj, a, b in ((-1, 0, (x0, y0), (x0, y1)), (1, 0, (x1, y1), (x1, y0)),
                             (0, -1, (x1, y0), (x0, y0)), (0, 1, (x0, y1), (x1, y1))):
            a2, b2 = i + di, j + dj
            if 0 <= a2 < nx and 0 <= b2 < ny and outside[a2][b2] is False and reach[a2][b2]: continue
            vs = [Vector((a[0], a[1], z - 2)), Vector((b[0], b[1], z - 2)), Vector((b[0], b[1], z + 40)), Vector((a[0], a[1], z + 40))]
            perim.append((vs, None, "perimeter"))
print("perimeter quads", len(perim), "t", round(time.time() - t0))
# floor for filled cracks and closed cells (slightly oversized, just under the surrounding ground)
for i, j in patch + [c for c in closed_cells if reach[c[0]][c[1]]]:
    z = ground(i, j) - 0.02
    x0, y0 = ox + i * CELL - 0.1, oy + j * CELL - 0.1
    x1, y1 = x0 + CELL + 0.2, y0 + CELL + 0.2
    offroad.append(([Vector((x0, y0, z)), Vector((x1, y0, z)), Vector((x1, y1, z)), Vector((x0, y1, z))], Vector((0, 0, 1)), "patch"))

# ---------------------------------------------------------------- AI-only barrier
# The AI bodies ignore the normal walls and do not brake for corners on added tracks, so at speed they run wide
# and get launched off the banking. A tall invisible barrier keeps them on and near the asphalt: it encloses the
# road and pit lane plus up to AI_SLACK m of level ground beside them (so they can still cut a corner over the
# grass, as on the island), but never crosses a drop or a wall of the model. Only the AI's layer collides with it.
AI_SLACK = 6
road_pit_bvh = bvh_of(road + pit)
Z = [[None] * ny for _ in range(nx)]
for i in range(nx):
    x = ox + (i + 0.5) * CELL
    for j in range(ny):
        loc, nrm, idx, dist = road_pit_bvh.ray_cast(Vector((x, oy + (j + 0.5) * CELL, GROUND_MAX_Z + 30)), Vector((0, 0, -1)), 400)
        if loc is not None: Z[i][j] = loc.z
for _ in range(2):   # close cracks between ripped pieces
    add = []
    for i in range(1, nx - 1):
        for j in range(1, ny - 1):
            if Z[i][j] is None and ((Z[i-1][j] is not None and Z[i+1][j] is not None) or (Z[i][j-1] is not None and Z[i][j+1] is not None)):
                nb = [Z[a][b] for a, b in ((i-1, j), (i+1, j), (i, j-1), (i, j+1)) if Z[a][b] is not None]
                add.append((i, j, sum(nb) / len(nb)))
    for i, j, z in add: Z[i][j] = z
# cells crossed by a wall of the model
blocked = set()
for vs, n, m in wall:
    a_, b_ = max(((p, q) for p in vs for q in vs), key=lambda pq: (pq[0].xy - pq[1].xy).length)
    L = (a_.xy - b_.xy).length
    for k in range(int(L / (CELL * 0.4)) + 2):
        t = k / (int(L / (CELL * 0.4)) + 1)
        x = a_.x + (b_.x - a_.x) * t; y = a_.y + (b_.y - a_.y) * t
        blocked.add((int((x - ox) / CELL), int((y - oy) / CELL)))
frontier = [(i, j) for i in range(nx) for j in range(ny) if Z[i][j] is not None]
for step in range(AI_SLACK):
    nxt = []
    for i, j in frontier:
        for a, b in ((i+1, j), (i-1, j), (i, j+1), (i, j-1)):
            if not (0 <= a < nx and 0 <= b < ny) or Z[a][b] is not None or (a, b) in blocked: continue
            if not reach[a][b] or H[a][b] is None or abs(H[a][b] - Z[i][j]) > 1.0: continue
            Z[a][b] = H[a][b]; nxt.append((a, b))
    frontier = nxt
ai_wall = []
for i in range(nx):
    for j in range(ny):
        z = Z[i][j]
        if z is None: continue
        x0, y0 = ox + i * CELL, oy + j * CELL
        x1, y1 = x0 + CELL, y0 + CELL
        for di, dj, a, b in ((-1, 0, (x0, y0), (x0, y1)), (1, 0, (x1, y1), (x1, y0)),
                             (0, -1, (x1, y0), (x0, y0)), (0, 1, (x0, y1), (x1, y1))):
            a2, b2 = i + di, j + dj
            if 0 <= a2 < nx and 0 <= b2 < ny and Z[a2][b2] is not None: continue
            ai_wall.append(([Vector((a[0], a[1], z - 2)), Vector((b[0], b[1], z - 2)), Vector((b[0], b[1], z + 60)), Vector((a[0], a[1], z + 60))], None, "ai"))
print("AI barrier quads", len(ai_wall), "blocked cells", len(blocked))

# ---------------------------------------------------------------- build collider objects
def make_obj(name, fl):
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    cache = {}
    for vs, n, m in fl:
        idx = []
        for v in vs:
            k = (round(v.x, 4), round(v.y, 4), round(v.z, 4))
            if k not in cache: cache[k] = bm.verts.new(v)
            idx.append(cache[k])
        if len(set(idx)) < 3: continue
        try: bm.faces.new(idx)
        except ValueError: pass   # duplicate face
    bm.to_mesh(me); bm.free()
    o = bpy.data.objects.new(name, me)
    return o

col = bpy.data.collections.new("GP90Colliders")
bpy.context.scene.collection.children.link(col)
# Wall faces in the model mostly face away from the track, and PhysX pushes a body that hits the back of a
# triangle through it. Every wall face becomes a thin two-sided slab so a car always meets a front face.
def slab(fl, half=0.05):
    out_ = []
    for vs, n, m in fl:
        nn = Vector()
        for k in range(len(vs)):
            a, b = vs[k], vs[(k + 1) % len(vs)]
            nn.x += (a.y - b.y) * (a.z + b.z); nn.y += (a.z - b.z) * (a.x + b.x); nn.z += (a.x - b.x) * (a.y + b.y)
        if nn.length < 1e-9: continue
        nn.normalize()
        out_.append(([v + nn * half for v in vs], nn, m))
        out_.append(([v - nn * half for v in reversed(vs)], -nn, m))
    return out_
objs = [make_obj("Road", road), make_obj("Pit", pit), make_obj("Offroad", offroad), make_obj("Wall", slab(wall + perim)), make_obj("WallAI", slab(ai_wall))]
for o in objs: col.objects.link(o)
sp = bpy.data.objects.new("Spawn", None); sp.location = SPAWN; col.objects.link(sp)
for k, p in enumerate(ai_points):
    e = bpy.data.objects.new("AI_%03d" % k, None); e.location = p; col.objects.link(e)
sa = bpy.data.objects.new("SpawnAhead", None); sa.location = SPAWN + SPAWN_DIR * 10; col.objects.link(sa)
for o in objs: print("collider", o.name, len(o.data.vertices), "verts", len(o.data.polygons), "faces")

if DEBUG:
    zc = lambda f: sum(v.z for v in f[0]) / len(f[0])
    json.dump({"road": [[[list(v)[:2] for v in f[0]], zc(f)] for f in road], "pit": [[[list(v)[:2] for v in f[0]], zc(f)] for f in pit],
               "offroad": [[[list(v)[:2] for v in f[0]], zc(f)] for f in offroad],
               "wall": [[[list(v)[:2] for v in f[0][:2]], max(v.z for v in f[0]) - min(v.z for v in f[0]), min(v.z for v in f[0])] for f in wall],
               "ai": [[list(v)[:2] for v in f[0][:2]] for f in ai_wall],
               "perim": [[list(v)[:2] for v in f[0][:2]] for f in perim]}, open(DEBUG.replace(".json", "_z.json"), "w"))
    json.dump({"road": [[list(v)[:2] for v in f[0]] for f in road], "pit": [[list(v)[:2] for v in f[0]] for f in pit],
               "offroad": [[list(v)[:2] for v in f[0]] for f in offroad],
               "wall": [[list(v)[:2] for v in f[0][:2]] for f in wall],
               "perim": [[list(v)[:2] for v in f[0][:2]] for f in perim]}, open(DEBUG, "w"))

# ---------------------------------------------------------------- export
def select_only(objs_):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs_: o.select_set(True)

select_only(list(col.objects))
bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, "Daytona_colliders.glb"), export_format="GLB", use_selection=True,
                          export_materials="NONE", export_normals=False, export_texcoords=False, export_colors=False,
                          export_apply=True, export_yup=True)

if "colliders-only" in args:
    print("DONE colliders only", round(time.time() - t0), "s"); sys.exit(0)

# visual: cut-out materials get "_alpha" in their name so the content builder makes them cut-out
for m in bpy.data.materials:
    if m.blend_method in ("CLIP", "HASHED", "BLEND") and not m.name.endswith("_alpha"):
        m.name = m.name + "_alpha"
bpy.data.collections.remove(col)
for o in [o for o in bpy.data.objects if o.name in ("Road", "Pit", "Offroad", "Wall", "WallAI", "Spawn", "SpawnAhead") or o.name.startswith("AI_")]:
    bpy.data.objects.remove(o, do_unlink=True)
# mixed winding: turn every down-facing flat face up so ground and roofs are not culled away in Unity
flipped = 0
done_meshes = set()
for o in [o for o in bpy.data.objects if o.type == "MESH"]:
    me = o.data
    if me.name in done_meshes: continue      # shared mesh data: flip once
    done_meshes.add(me.name)
    if me.has_custom_normals:
        with bpy.context.temp_override(object=o, active_object=o):
            bpy.ops.mesh.customdata_custom_splitnormals_clear()
    nm = o.matrix_world.to_3x3().inverted().transposed()
    bm = bmesh.new(); bm.from_mesh(me)
    bad = [f for f in bm.faces if (nm @ f.normal).normalized().z < -0.5]
    if bad:
        bmesh.ops.reverse_faces(bm, faces=bad); flipped += len(bad)
        bm.to_mesh(me)
    bm.free()
print("flipped faces", flipped)
bpy.ops.object.select_all(action="SELECT")
bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, "Daytona.glb"), export_format="GLB", use_selection=True,
                          export_apply=True, export_yup=True, export_colors=True, export_image_format="AUTO")
print("DONE", round(time.time() - t0), "s")
