"""Simplifie un STL trop détaillé pour le fablab : remplissage en voxels (pas `h` mm), léger lissage
(efface les écailles microscopiques), puis surface FERMÉE par marching cubes. Échelle conservée.
Usage : python Outils/simplifier_stl.py entree.stl sortie.stl [h_mm=0.2] [lissage=0.8]"""
import sys, numpy as np
from scipy.ndimage import gaussian_filter
from skimage.measure import marching_cubes

src, dst = sys.argv[1], sys.argv[2]
h = float(sys.argv[3]) if len(sys.argv) > 3 else 0.2
sigma = float(sys.argv[4]) if len(sys.argv) > 4 else 0.8
d = np.fromfile(src, dtype=np.uint8)
n = int(np.frombuffer(d[80:84].tobytes(), '<u4')[0])
T = np.frombuffer(d[84:84 + n * 50].tobytes(), dtype=np.dtype([('n', '<f4', 3), ('v', '<f4', (3, 3)), ('a', '<u2')]))['v'].astype(np.float64)
lo, hi = T.reshape(-1, 3).min(0), T.reshape(-1, 3).max(0)
print(f"{src} : {n} triangles, {np.round(hi - lo, 2)} mm")
pad = 3
o = lo - pad * h + 1e-4 * np.array([1.0, 0.7071, 0.0])  # léger décalage : évite les rayons pile sur une arête
nx, ny, nz = (np.ceil((hi - o) / h).astype(int) + pad)
cnt = np.zeros((nx, ny, nz + 1), np.int32)

# Remplissage : rayons verticaux au centre de chaque colonne (x, y), parité des traversées
for s in range(0, n, 200000):
    t = T[s:s + 200000]
    x0 = np.ceil((t[:, :, 0].min(1) - o[0]) / h - 0.5).astype(int); x1 = np.floor((t[:, :, 0].max(1) - o[0]) / h - 0.5).astype(int)
    y0 = np.ceil((t[:, :, 1].min(1) - o[1]) / h - 0.5).astype(int); y1 = np.floor((t[:, :, 1].max(1) - o[1]) / h - 0.5).astype(int)
    wx, wy = np.maximum(x1 - x0 + 1, 0), np.maximum(y1 - y0 + 1, 0)
    k = wx * wy
    ti = np.repeat(np.arange(len(t)), k)
    r = np.arange(k.sum()) - np.repeat(np.cumsum(k) - k, k)
    cx = x0[ti] + r % np.maximum(wx[ti], 1); cy = y0[ti] + r // np.maximum(wx[ti], 1)
    px, py = o[0] + (cx + 0.5) * h, o[1] + (cy + 0.5) * h
    a, b, c = t[ti, 0], t[ti, 1], t[ti, 2]
    det = (b[:, 0] - a[:, 0]) * (c[:, 1] - a[:, 1]) - (c[:, 0] - a[:, 0]) * (b[:, 1] - a[:, 1])
    ok = np.abs(det) > 1e-15
    u = ((px - a[:, 0]) * (c[:, 1] - a[:, 1]) - (c[:, 0] - a[:, 0]) * (py - a[:, 1])) / np.where(ok, det, 1)
    w = ((b[:, 0] - a[:, 0]) * (py - a[:, 1]) - (px - a[:, 0]) * (b[:, 1] - a[:, 1])) / np.where(ok, det, 1)
    ok &= (u >= 0) & (w >= 0) & (u + w <= 1)
    z = a[:, 2] + u * (b[:, 2] - a[:, 2]) + w * (c[:, 2] - a[:, 2])
    kz = np.clip(np.ceil((z - o[2]) / h - 0.5).astype(int), 0, nz)
    np.add.at(cnt, (cx[ok], cy[ok], kz[ok]), 1)
vol = (np.cumsum(cnt, axis=2)[:, :, :nz] % 2).astype(np.float32)
print(f"volume plein : {vol.sum() * h ** 3 / 1000:.2f} cm³")

vol = gaussian_filter(vol, sigma)
verts, faces, _, _ = marching_cubes(vol, 0.5, spacing=(h, h, h))
verts += o + 0.5 * h
p = verts[faces]
nrm = np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0])
nrm /= np.maximum(np.linalg.norm(nrm, axis=1, keepdims=True), 1e-12)
# marching_cubes oriente selon le gradient : on retourne si les normales pointent vers l'intérieur
if np.sum(nrm * (p.mean(1) - verts.mean(0))) < 0: p = p[:, ::-1]; nrm = -nrm
out = np.zeros(len(faces), dtype=np.dtype([('n', '<f4', 3), ('v', '<f4', (3, 3)), ('a', '<u2')]))
out['n'] = nrm; out['v'] = p
with open(dst, 'wb') as f:
    f.write(b'Godzilla simplifie (voxels + marching cubes)'.ljust(80, b' ')); f.write(np.uint32(len(faces)).tobytes()); f.write(out.tobytes())
print(f"{dst} : {len(faces)} triangles ({len(faces) * 50 / 1e6:.1f} Mo), {np.round(p.reshape(-1,3).max(0) - p.reshape(-1,3).min(0), 2)} mm")
