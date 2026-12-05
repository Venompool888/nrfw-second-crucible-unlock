"""Render the exported ironwhipchains mesh as two game icons, offline."""

import argparse
import json
import os
from pathlib import Path

import numpy as np
from PIL import Image


ROOT = Path(__file__).resolve().parents[2]
CHAIN_END = 0.26


def load_model(path):
    data = json.loads(path.read_bytes())
    mesh = next(mesh for mesh in data['meshes'] if mesh['name'] == 'nunchuckA_MDL')
    material = data['materials']['materials'][0]
    with Image.open(path.parents[2] / material['albedo']) as source:
        texture = np.asarray(source.convert('RGB'))
    srgb = np.arange(256, dtype=np.float32) / 255
    linear = np.where(srgb <= 0.04045, srgb / 12.92, ((srgb + 0.055) / 1.055) ** 2.4)
    uv = np.array(mesh['uvs']).reshape(-1, 2)
    if material['flipY']:
        uv[:, 1] = 1 - uv[:, 1]
    return (np.array(mesh['positions']).reshape(-1, 3),
            np.array(mesh['normals']).reshape(-1, 3),
            np.array(mesh['indices']).reshape(-1, 3), uv, linear[texture])


def components(triangles, count):
    parents = list(range(count))

    def root(i):
        while parents[i] != i:
            parents[i] = parents[parents[i]]
            i = parents[i]
        return i

    for a, b, c in triangles.tolist():
        parents[root(b)] = parents[root(c)] = root(a)
    parts = {}
    for i in range(count):
        parts.setdefault(root(i), []).append(i)
    return parts.values()


def rotate_z(v, angle):
    c, s = np.cos(angle), np.sin(angle)
    x, y, z = v.T
    return np.stack((c*x - s*y, s*x + c*y, z), axis=-1)


def fold(positions, normals, triangles, fold_deg):
    # Move the local YZ plane into XY, so the Z rotation below bends about local X.
    p = positions[:, [2, 1, 0]] * [-1, 1, 1]
    n = normals[:, [2, 1, 0]] * [-1, 1, 1]
    y = p[:, 1].copy()
    span = 2 * CHAIN_END
    u = np.linspace(0, 1, 1025)
    turn = np.deg2rad(180 - fold_deg)
    theta = turn * (u - 0.5 - 0.55 * np.sin(2 * np.pi * u) / (2 * np.pi))
    tangent = np.stack((-np.sin(theta), np.cos(theta), np.zeros_like(theta)), axis=-1)
    center = np.vstack((np.zeros(3), np.cumsum((tangent[:-1] + tangent[1:]) *
                                               (span / (2 * (len(u) - 1))), axis=0)))

    # Small, split components inside the nominal chain range are handle clevises.
    links = [part for part in components(triangles, len(p))
             if np.max(np.abs(y[part])) <= CHAIN_END and np.ptp(y[part]) > 0.05]
    anchor = np.where(y < 0, -CHAIN_END, CHAIN_END)
    rigid = len(links) > 1
    if rigid:
        for part in links:
            anchor[part] = y[part].mean()
    else:
        anchor = np.clip(y, -CHAIN_END, CHAIN_END)

    s = (anchor + CHAIN_END) / span
    angle = np.interp(s, u, theta)
    offset = np.stack([np.interp(s, u, coord) for coord in center.T], axis=-1)
    p[:, 1] -= anchor
    print(f'Chain link components: {len(links)}; local X bend; '
          f'{"rigid links" if rigid else "per-vertex chain bend"}')
    return rotate_z(p, angle) + offset, rotate_z(n, angle)


def unit(v):
    return v / np.linalg.norm(v, axis=-1, keepdims=True)


def rasterize(positions, normals, triangles, uv, texture, side, whirlwind):
    yaw, pitch, roll = np.deg2rad((157, -18, -35) if whirlwind else (13, -16, 37))
    cy, sy = np.cos(yaw), np.sin(yaw)
    cx, sx = np.cos(pitch), np.sin(pitch)
    view = np.array([[cy, sx*sy, -cx*sy], [0, cx, sx], [sy, -sx*cy, cx*cy]])
    p = rotate_z(positions @ view, roll)
    n = rotate_z(normals @ view, roll)
    xy = p[:, :2] * [1, -1]
    lo, hi = xy.min(axis=0), xy.max(axis=0)
    xy = (xy - (hi + lo) / 2) * (side * 0.88 / max(hi - lo)) + side / 2

    depth = np.full((side, side), -np.inf)
    rgba = np.zeros((side, side, 4), dtype=np.float32)
    h, w = texture.shape[:2]
    texcoords = uv * [w, h] - 0.5
    key, fill, rim, half = unit(np.array([[-0.48, 0.64, 0.60], [0.66, 0.03, 0.75],
                                         [0.45, 0.65, -0.56], [-0.48, 0.64, 1.60]]))

    for ids in triangles:
        a, b, c = xy[ids]
        ab, ac = b - a, c - a
        area = ab[0] * ac[1] - ab[1] * ac[0]
        if abs(area) < 1e-9:
            continue
        x0, y0 = np.maximum(np.floor(np.minimum(np.minimum(a, b), c)).astype(int), 0)
        x1, y1 = np.minimum(np.ceil(np.maximum(np.maximum(a, b), c)).astype(int), side)
        yy, xx = np.ogrid[y0:y1, x0:x1]
        dx, dy = xx + 0.5 - a[0], yy + 0.5 - a[1]
        wb = (dx * ac[1] - dy * ac[0]) / area
        wc = (ab[0] * dy - ab[1] * dx) / area
        wa = 1 - wb - wc
        z = wa * p[ids[0], 2] + wb * p[ids[1], 2] + wc * p[ids[2], 2]
        window = depth[y0:y1, x0:x1]
        mask = (wa >= -1e-8) & (wb >= -1e-8) & (wc >= -1e-8) & (z > window)
        if not mask.any():
            continue
        window[mask] = z[mask]
        weights = np.stack((wa[mask], wb[mask], wc[mask]), axis=-1)
        tex = weights @ texcoords[ids]
        ix, iy = np.floor(tex).astype(int).T
        fx, fy = (tex - np.stack((ix, iy), axis=-1)).T[..., None]
        x, x_next = ix % w, (ix + 1) % w
        y, y_next = iy % h, (iy + 1) % h
        color = ((texture[y, x] * (1 - fx) + texture[y, x_next] * fx) * (1 - fy) +
                 (texture[y_next, x] * (1 - fx) + texture[y_next, x_next] * fx) * fy)
        normal = unit(weights @ n[ids])
        lighting = (0.66 + 1.12 * np.maximum(normal @ key, 0) +
                    0.34 * np.maximum(normal @ fill, 0) + 0.26 * np.maximum(normal @ rim, 0))
        shine = 0.020 * np.maximum(normal @ half, 0) ** 23
        lit = color * lighting[:, None] + shine[:, None]
        srgb = np.where(lit <= 0.0031308, lit * 12.92, 1.055 * lit ** (1 / 2.4) - 0.055)
        tile = rgba[y0:y1, x0:x1]
        tile[mask, :3] = np.minimum(srgb, 1)
        tile[mask, 3] = 1
    return rgba


def add_wind(rgba):
    side = rgba.shape[0]
    y, x = np.ogrid[:side, :side]
    x, y = (x + 0.5) / side - 0.5, (y + 0.5) / side - 0.50
    u, v = (0.94*x - 0.342*y) / 0.403, (0.342*x + 0.94*y) / 0.266
    r, phi = np.hypot(u, v), np.arctan2(v, u)
    wind = np.zeros_like(r)
    for start, arc, radius, strength in [(-2.85, 2.68, 1, 0.26), (0.52, 2.22, 1, 0.20),
                                         (-2.56, 1.46, 0.93, 0.07)]:
        t = np.clip((phi - start) / arc, 0, 1)
        fade = np.sin(np.pi * t)
        sweep = radius + 0.027 * (t - 0.5)
        wind += strength * fade**0.7 * np.exp(-((r - sweep) / (0.013 + 0.025*t))**2 / 2)
    alpha = wind * (1 - rgba[..., 3])
    rgba[..., :3] += alpha[..., None] * [0.58, 0.72, 0.80]
    rgba[..., 3] += alpha


def downsample(rgba, size):
    # Filter premultiplied channels, then store straight alpha in the PNG.
    bands = [np.asarray(Image.fromarray(band).resize((size, size), Image.Resampling.LANCZOS))
             for band in np.moveaxis(rgba, -1, 0)]
    rgba = np.stack(bands, axis=-1)
    alpha = rgba[..., 3:]
    rgba[..., :3] = np.divide(rgba[..., :3], alpha, out=np.zeros_like(rgba[..., :3]),
                              where=alpha >= 0.5 / 255)
    return Image.fromarray(np.rint(np.clip(rgba, 0, 1) * 255).astype(np.uint8))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    exports = Path(os.environ.get('NRFW3D_EXPORTS', 'exports'))
    parser.add_argument('--model', type=Path, default=exports / 'models/ironwhipchains/model.json',
                        help='model JSON (default: ironwhipchains under NRFW3D_EXPORTS)')
    parser.add_argument('--out-dir', type=Path, default=ROOT / 'src/Weapons/Icons')
    parser.add_argument('--preview-dir', type=Path)
    parser.add_argument('--fold-deg', type=float, default=30)
    parser.add_argument('--size', type=int, default=256)
    args = parser.parse_args()

    p, n, triangles, uv, texture = load_model(args.model.resolve())
    p, n = fold(p, n, triangles, args.fold_deg)
    args.out_dir.mkdir(parents=True, exist_ok=True)
    icons = []
    for name, whirlwind in [('ironwhip', False), ('whirlwind', True)]:
        rgba = rasterize(p, n, triangles, uv, texture, args.size * 4, whirlwind)
        if whirlwind:
            add_wind(rgba)
        icon = downsample(rgba, args.size)
        path = args.out_dir / f'nunchaku_{name}.png'
        icon.save(path)
        icons.append(icon)
        print(f'Wrote {path} ({args.size}x{args.size} RGBA)')

    if args.preview_dir is not None:
        preview = Image.new('RGBA', (args.size * 2, args.size), (128, 128, 128, 255))
        for i, icon in enumerate(icons):
            preview.alpha_composite(icon, (i * args.size, 0))
        args.preview_dir.mkdir(parents=True, exist_ok=True)
        path = args.preview_dir / 'nunchaku_preview.png'
        preview.convert('RGB').save(path)
        print(f'Wrote {path}')


if __name__ == '__main__':
    main()
