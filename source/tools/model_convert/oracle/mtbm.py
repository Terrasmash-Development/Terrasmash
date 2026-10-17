# SPDX-License-Identifier: GPL-3.0-or-later
# mtbm.py -- agent:renderer-3d (attempt 2). Independent reader + oracle for MTBM v1 files written by
# MeleeModelConvert. It re-reads the files (never the .dat), checks them numerically, checks the joint and
# DObj mapping against the DLL's own INVBIND/DObj snapshots (posecap "map"), and renders bind-pose sheets
# with textures (numpy z-buffer rasteriser + PIL) to LOOK at.
# Usage: python -I mtbm.py <models_dir> <out_dir> [map.bin]
import sys, os, struct, json, math
import numpy as np
from PIL import Image, ImageDraw

CODES = ["Ca", "Dk", "Fx", "Gw", "Kb", "Kp", "Lk", "Lg", "Mr", "Ms", "Mt", "Ns", "Pe", "Pk", "Pp", "Pr", "Ss", "Ys", "Zd", "Sk", "Fc", "Cl", "Dr", "Fe", "Pc", "Gn"]  # index = CharacterKind

def read_mtbm(path):
    b = open(path, "rb").read(); o = 0
    mg, ver, vs, nj, nm, nt, src, _ = struct.unpack_from("<8I", b, o); o += 32
    assert mg == 0x4D42544D and ver == 1 and vs == 84, "bad header"
    J = []
    for k in range(nj):
        par, jf, fl, _ = struct.unpack_from("<iIII", b, o); o += 16
        bind = np.array(struct.unpack_from("<12f", b, o)).reshape(3, 4); o += 48
        ibm = np.array(struct.unpack_from("<12f", b, o)).reshape(3, 4); o += 48
        J.append(dict(parent=par, jflags=jf, flags=fl, bind=bind, ibm=ibm))
    T = []
    for k in range(nt):
        ln, = struct.unpack_from("<H", b, o); o += 2; name = b[o:o + ln].decode(); o += ln
        w, h = struct.unpack_from("<HH", b, o); o += 4; T.append(dict(name=name, w=w, h=h))
    M = []
    vdt = np.dtype([("pos", "<f4", 3), ("nrm", "<f4", 3), ("uv0", "<f4", 2), ("uv1", "<f4", 2), ("col", "u1", 4), ("j", "u1", 8), ("w", "<f4", 8)])
    for k in range(nm):
        joint, pfl, smode, rx, rj = struct.unpack_from("<iIiii", b, o); o += 20
        rbind = np.array(struct.unpack_from("<12f", b, o)).reshape(3, 4); o += 48
        rfl, = struct.unpack_from("<I", b, o); o += 4
        amb, dif, spc = b[o:o + 4], b[o + 4:o + 8], b[o + 8:o + 12]; o += 12
        alpha, shin, haspe = struct.unpack_from("<ffI", b, o); o += 12
        pe = b[o:o + 12]; o += 12
        ntex, = struct.unpack_from("<I", b, o); o += 4
        tex = []
        for q in range(4):
            ti, tfl, gsrc, ws, wt = struct.unpack_from("<iIIII", b, o); rs, rt = b[o + 20], b[o + 21]
            sx, sy, tx, ty, rz, bl = struct.unpack_from("<6f", b, o + 24); o += 48 + 4
            if q < ntex: tex.append(dict(tex=ti, flags=tfl, src=gsrc, wrap=(ws, wt), rep=(rs, rt), s=(sx, sy), t=(tx, ty), rz=rz))
        nv, ni = struct.unpack_from("<II", b, o); o += 8
        V = np.frombuffer(b, vdt, nv, o); o += nv * 84
        I = np.frombuffer(b, "<u4", ni, o).reshape(-1, 3); o += ni * 4
        M.append(dict(joint=joint, pflags=pfl, skin=smode, rx=rx, rj=rj, rbind=rbind, rflags=rfl, dif=dif, alpha=alpha, tex=tex, V=V, I=I))
    assert o == len(b), "trailing bytes"
    return dict(J=J, T=T, M=M, src=src, dir=os.path.dirname(path))

def m4(m): r = np.eye(4); r[:3, :] = m; return r

def checks(md):
    n = len(md["J"]); r = {}
    r["weight_sum_maxdev"] = max((float(np.abs(m["V"]["w"].sum(1) - 1).max()) for m in md["M"] if len(m["V"])), default=0.0)
    r["joint_index_ok"] = all(int(m["V"]["j"][m["V"]["w"] > 0].max(initial=0)) < n for m in md["M"])
    r["index_ok"] = all(int(m["I"].max(initial=0)) < len(m["V"]) for m in md["M"])
    r["bind_x_ibm_maxerr"] = max(float(np.abs(m4(j["bind"]) @ m4(j["ibm"]) - np.eye(4)).max()) for j in md["J"])
    return r

def skin(md, W=None):
    """W[k] 4x4 world per joint (None = bind). Returns per mesh (n,3) positions, normals."""
    S = [(m4(j["bind"]) if W is None else W[k]) @ m4(j["ibm"]) for k, j in enumerate(md["J"])]
    S = np.array(S)
    out = []
    for m in md["M"]:
        V = m["V"]
        if len(V) == 0: out.append((np.zeros((0, 3)), np.zeros((0, 3)))); continue
        p = np.c_[V["pos"], np.ones(len(V))]; nrm = V["nrm"].astype(float)
        if m["skin"] == 2 and W is not None:
            R = np.linalg.inv(W[m["rx"]]) @ W[m["rj"]] @ np.linalg.inv(m4(m["rbind"])); p = (R @ p.T).T; nrm = (R[:3, :3] @ nrm.T).T
        Mv = np.einsum("vk,vkij->vij", V["w"], S[V["j"]])
        P = np.einsum("vij,vj->vi", Mv, p)[:, :3]; N = np.einsum("vij,vj->vi", Mv[:, :3, :3], nrm)
        N /= np.maximum(np.linalg.norm(N, axis=1, keepdims=True), 1e-9)
        out.append((P, N))
    return out

_tc = {}
def tex_img(md, ti):
    k = os.path.join(md["dir"], md["T"][ti]["name"])  # key by file: texture indices are per .mtbm file
    if k not in _tc: _tc[k] = np.asarray(Image.open(k).convert("RGBA")).astype(float) / 255
    return _tc[k]

def render(items, view, size=240, bounds=None):
    """items: list of (md, skinned, visible_mask or None). Painter z-buffer, textured, lambert."""
    def proj(P):
        if view == "front": return np.c_[P[:, 0], P[:, 1], P[:, 2]]
        if view == "side": return np.c_[P[:, 2], P[:, 1], -P[:, 0]]
        return np.c_[P[:, 0], -P[:, 2], P[:, 1]]  # top
    allp = [proj(P) for md, sk, vis in items for mi, (P, N) in enumerate(sk) if len(P) and (vis is None or vis[mi])]
    if not allp: return Image.new("RGB", (size, size), (40, 40, 48))
    A = np.vstack(allp); lo, hi = A.min(0), A.max(0)
    if bounds is not None: lo, hi = bounds
    sc = 0.9 * size / max(hi[0] - lo[0], hi[1] - lo[1], 1e-6); cx, cy = (lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2
    img = np.zeros((size, size, 3)); img[:] = (0.16, 0.16, 0.19); zb = np.full((size, size), -1e30)
    L = np.array([0.35, 0.55, 0.75]); L /= np.linalg.norm(L)
    for md, sk, vis in items:
        for mi, (P, N) in enumerate(sk):
            m = md["M"][mi]
            if len(P) == 0 or (vis is not None and not vis[mi]): continue
            Q = proj(P); X = (Q[:, 0] - cx) * sc + size / 2; Y = size / 2 - (Q[:, 1] - cy) * sc; Z = Q[:, 2]
            NV = proj(N)
            t0 = next((t for t in m["tex"] if t["tex"] >= 0 and (t["flags"] & 0xF) == 0), None)
            timg = tex_img(md, t0["tex"]) if t0 else None
            base = np.array(list(m["dif"][:3])) / 255.0
            uv = m["V"]["uv0"].astype(float); col = m["V"]["col"][:, :3].astype(float) / 255
            if t0:
                s = np.array([t0["rep"][0] / t0["s"][0] if t0["s"][0] else 1, t0["rep"][1] / t0["s"][1] if t0["s"][1] else 1]); uv = uv * s - np.array(t0["t"])
            for a, b_, c in m["I"]:
                xs = X[[a, b_, c]]; ys = Y[[a, b_, c]]
                x0, x1 = int(max(0, math.floor(xs.min()))), int(min(size - 1, math.ceil(xs.max())))
                y0, y1 = int(max(0, math.floor(ys.min()))), int(min(size - 1, math.ceil(ys.max())))
                if x0 > x1 or y0 > y1: continue
                den = (ys[1] - ys[2]) * (xs[0] - xs[2]) + (xs[2] - xs[1]) * (ys[0] - ys[2])
                if abs(den) < 1e-12: continue
                gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
                l0 = ((ys[1] - ys[2]) * (gx - xs[2]) + (xs[2] - xs[1]) * (gy - ys[2])) / den
                l1 = ((ys[2] - ys[0]) * (gx - xs[2]) + (xs[0] - xs[2]) * (gy - ys[2])) / den
                l2 = 1 - l0 - l1; ins = (l0 >= -1e-4) & (l1 >= -1e-4) & (l2 >= -1e-4)
                if not ins.any(): continue
                z = l0 * Z[a] + l1 * Z[b_] + l2 * Z[c]
                sub = zb[y0:y1 + 1, x0:x1 + 1]; upd = ins & (z > sub)
                if not upd.any(): continue
                n = NV[a] + NV[b_] + NV[c]; n /= max(np.linalg.norm(n), 1e-9)
                shade = 0.45 + 0.55 * abs(float(n @ L))
                vc = (l0[..., None] * col[a] + l1[..., None] * col[b_] + l2[..., None] * col[c])
                if timg is not None:
                    u = l0 * uv[a, 0] + l1 * uv[b_, 0] + l2 * uv[c, 0]; v = l0 * uv[a, 1] + l1 * uv[b_, 1] + l2 * uv[c, 1]
                    h, w = timg.shape[:2]
                    def wrap(q, mode):
                        if mode == 1: return q % 1.0
                        if mode == 2: q = q % 2.0; return np.where(q > 1, 2 - q, q)
                        return np.clip(q, 0, 0.9999)
                    tu = (wrap(u, t0["wrap"][0]) * w).astype(int).clip(0, w - 1); tv = (wrap(v, t0["wrap"][1]) * h).astype(int).clip(0, h - 1)
                    rgb = timg[tv, tu, :3]
                else: rgb = np.broadcast_to(base, vc.shape)
                rgb = rgb * vc * shade
                sub[upd] = z[upd]; img[y0:y1 + 1, x0:x1 + 1][upd] = rgb[upd]
    return Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8))

def sheet(tiles, cols, path, tile=240):
    rows = (len(tiles) + cols - 1) // cols; S = Image.new("RGB", (cols * tile, rows * (tile + 14)), (20, 20, 24)); d = ImageDraw.Draw(S)
    for i, (lab, im) in enumerate(tiles):
        x, y = (i % cols) * tile, (i // cols) * (tile + 14); S.paste(im.resize((tile, tile)), (x, y + 14)); d.text((x + 3, y + 1), lab, fill=(230, 230, 230))
    S.save(path)

def read_map(path):
    b = open(path, "rb").read(); o = 0; res = {}
    def pose(o, n):
        h = struct.unpack_from("<5I3iI6I", b, o); nj, nd = h[9], h[10]; p = o + 64; Js = []; Ds = []
        for k in range(nj):
            m = np.array(struct.unpack_from("<12f", b, p)).reshape(3, 4); part, mi, par, fl = struct.unpack_from("<iiiI", b, p + 48); p += 64
            Js.append(dict(m=m, part=part, model=mi, parent=par, flags=fl))
        for k in range(nd):
            jt, mi, li, fl = struct.unpack_from("<iiiI", b, p); p += 16; Ds.append(dict(joint=jt, model=mi, local=li, flags=fl))
        return Js, Ds
    while o < len(b):
        mg, ck, ri = struct.unpack_from("<IiI", b, o); o += 12
        inv = pose(o, ri); o += ri
        rw, = struct.unpack_from("<i", b, o); o += 4; wor = pose(o, rw); o += rw
        res[ck] = (inv, wor)
    return res

def map_check(md, inv, wor):
    Js, Ds = inv; r = dict(dll_model_joints=sum(j["model"] >= 0 for j in Js), file_joints=len(md["J"]), dll_model_dobjs=sum(d["model"] >= 0 for d in Ds), file_meshes=len(md["M"]))
    e = 0.0; nib = 0; bad_par = 0
    for j in Js:
        if j["model"] < 0: continue
        if not (j["flags"] & 0x8) and (md["J"][j["model"]]["flags"] & 1):
            e = max(e, float(np.abs(j["m"] - md["J"][j["model"]]["ibm"]).max())); nib += 1
        p = j["parent"]
        while p >= 0 and Js[p]["model"] < 0: p = Js[p]["parent"]
        if (Js[p]["model"] if p >= 0 else -1) != md["J"][j["model"]]["parent"]: bad_par += 1
    bad_owner = sum(1 for d in Ds if d["model"] >= 0 and Js[d["joint"]]["model"] != md["M"][d["model"]]["joint"])
    r.update(ibm_compared=nib, ibm_maxdiff=e, parent_mismatch=bad_par, dobj_owner_mismatch=bad_owner)
    return r

if __name__ == "__main__":
    MD, OUT = sys.argv[1], sys.argv[2]; os.makedirs(OUT, exist_ok=True)
    mp = read_map(sys.argv[3]) if len(sys.argv) > 3 else {}
    rep = {}; tiles = []; atiles = []
    for ck, c in enumerate(CODES + ["Nn"]):
        d = os.path.join(MD, c); fs = sorted(f for f in os.listdir(d) if f.endswith(".mtbm"))
        for f in fs:
            md = read_mtbm(os.path.join(d, f)); r = checks(md); key = f[:-5]
            if f.endswith("Nr.mtbm") and ck in mp: r["map"] = map_check(md, *mp[ck])
            sk = skin(md); r["bind_skinned_vs_stored_maxdiff"] = max((float(np.abs(P - m["V"]["pos"]).max()) for (P, N), m in zip(sk, md["M"]) if len(P)), default=0.0)
            rep[key] = r; print(key, json.dumps(r)); sys.stdout.flush()
            vis = None
            if f.endswith("Nr.mtbm"):  # hide low-poly / metal duplicates using the DLL's own visibility at frame 60
                if ck in mp:
                    vis = [False] * len(md["M"])
                    for dd in mp[ck][1][1]:
                        if dd["model"] >= 0 and (dd["flags"] & 4): vis[dd["model"]] = True
                tiles.append((key + " front", render([(md, sk, vis)], "front"))); tiles.append((key + " side", render([(md, sk, vis)], "side")))
            else:
                atiles.append((key + " front", render([(md, sk, None)], "front"))); atiles.append((key + " side", render([(md, sk, None)], "side")))
            if key == "PlMr_art2":
                sheet([("cape front", render([(md, sk, None)], "front", 400)), ("cape side", render([(md, sk, None)], "side", 400)), ("cape top", render([(md, sk, None)], "top", 400))], 3, os.path.join(OUT, "cape_bind.png"), 400)
    for i in range(0, len(tiles), 18): sheet(tiles[i:i + 18], 6, os.path.join(OUT, "bind_bodies_%d.png" % (i // 18)))
    for i in range(0, len(atiles), 24): sheet(atiles[i:i + 24], 8, os.path.join(OUT, "bind_articles_%d.png" % (i // 24)), 180)
    json.dump(rep, open(os.path.join(OUT, "oracle_report.json"), "w"), indent=1)
    print("ORACLE DONE")
