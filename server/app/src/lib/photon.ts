// The Dossier theme's wallpaper, ported from the desktop app (PhotonField.cs): a dot-matrix night
// sky with a halftone planet, struck by the projector's light cone from the top left. Where the light
// leaves the planet it splits into rays, one of them signal red. Everything but the red ray is drawn
// once per window size; the ray's pulse drifts outward on an 8 s loop.

const hash = (x: number, y: number, salt: number) => {
  let h = (Math.imul(x, 374761393) + Math.imul(y, 668265263) + Math.imul(salt, 2147483647)) >>> 0;
  h = Math.imul(h ^ (h >>> 13), 1274126177) >>> 0;
  h = (h ^ (h >>> 16)) >>> 0;
  return (h & 0xffffff) / 0x1000000;
};
const lerp = (a: number, b: number, t: number) => a + (b - a) * t;
const clamp = (v: number, a: number, b: number) => Math.min(b, Math.max(a, v));
function noise(x: number, y: number, salt: number) {
  const ix = Math.floor(x), iy = Math.floor(y);
  let fx = x - ix, fy = y - iy;
  fx = fx * fx * (3 - 2 * fx);
  fy = fy * fy * (3 - 2 * fy);
  return lerp(lerp(hash(ix, iy, salt), hash(ix + 1, iy, salt), fx), lerp(hash(ix, iy + 1, salt), hash(ix + 1, iy + 1, salt), fx), fy);
}

const GROUND = [5, 5, 6], PAPER = [154, 152, 147];

/** Draws the still field into `canvas` (CSS pixels) and returns a function that draws the red ray at time t. */
export function photonField(canvas: HTMLCanvasElement, w: number, h: number) {
  canvas.width = w;
  canvas.height = h;
  const ctx = canvas.getContext('2d')!;
  const unit = h / 800;
  const pitch = Math.max(4, Math.round(6 * unit));
  const img = ctx.createImageData(w, h);
  const buf = img.data;
  for (let i = 0; i < buf.length; i += 4) {
    buf[i] = GROUND[0]; buf[i + 1] = GROUND[1]; buf[i + 2] = GROUND[2]; buf[i + 3] = 255;
  }
  const dot = (cx: number, cy: number, s: number, tone: number) => {
    const v = clamp(tone, 0, 1);
    const x0 = cx - (s >> 1), y0 = cy - (s >> 1);
    for (let y = Math.max(0, y0); y < Math.min(h, y0 + s); y++) {
      for (let x = Math.max(0, x0); x < Math.min(w, x0 + s); x++) {
        const o = (y * w + x) * 4;
        for (let c = 0; c < 3; c++) buf[o + c] = Math.max(buf[o + c], lerp(GROUND[c], PAPER[c], v));
      }
    }
  };

  const px = w * 0.66, py = h * 0.5, radius = Math.min(h * 0.19, w * 0.3);
  const bx = -w * 0.06, by = h * 0.12;
  const span = Math.hypot(px - bx, py - by);
  const dx = (px - bx) / span, dy = (py - by) / span;
  const ln = Math.hypot(dx, dy, 1.1);
  const light = [-dx / ln, -dy / ln, 1.1 / ln];
  const angles = [-0.3, -0.16, -0.04, 0.08, 0.21, 0.36];
  const RED = 4;
  const rays = angles.map((a) => [dx * Math.cos(a) - dy * Math.sin(a), dx * Math.sin(a) + dy * Math.cos(a)]);
  for (let gy = 0; gy * pitch < h; gy++) {
    for (let gx = 0; gx * pitch < w; gx++) {
      const cx = gx * pitch + (pitch >> 1), cy = gy * pitch + (pitch >> 1);
      let v = 0.03, s = 1;
      const n = noise(cx / (190 * unit), cy / (150 * unit), 3) * 0.65 + noise(cx / (70 * unit), cy / (60 * unit), 4) * 0.35;
      v += Math.max(0, n - 0.46) * 0.6 * Math.exp(-(((cy / h - 0.2 - (cx / w) * 0.5) / 0.2) ** 2));
      const star = hash(gx, gy, 11);
      if (star > 0.986) {
        const mag = (star - 0.986) / 0.014;
        v = Math.max(v, 0.25 + mag * 0.75);
        s = mag > 0.85 ? 2 : 1;
      }
      const ex = cx - bx, ey = cy - by;
      const along = ex * dx + ey * dy;
      if (along > 0 && along < span) {
        const inCone = 1 - clamp(Math.abs(ex * dy - ey * dx) / (4 * unit + (along / span) * radius * 0.9), 0, 1);
        if (inCone > 0) {
          const dens = inCone ** 0.8 * (0.1 + 0.9 * (along / span) ** 1.2);
          if (hash(gx, gy, 23) < dens) v = Math.max(v, 0.1 + 0.5 * dens);
        }
      }
      const qx = (cx - px) / radius, qy = (cy - py) / radius;
      const r2 = qx * qx + qy * qy;
      if (r2 < 1) {
        const tone = Math.max(0, qx * light[0] + qy * light[1] + Math.sqrt(1 - r2) * light[2]) ** 1.6;
        s = clamp(Math.trunc(1 + tone * (pitch - 2) + (hash(gx, gy, 57) - 0.5) * 0.9), 1, Math.max(1, pitch - 2));
        v = 0.1 + 0.48 * tone;
      } else if (r2 < 1.16) {
        const l = Math.sqrt(r2);
        v = Math.max(v, Math.max(0, (qx / l) * -dx + (qy / l) * -dy) * (1 - (r2 - 1) / 0.16) * 0.38);
      } else if ((cx - px) * dx + (cy - py) * dy > 0) {
        rays.forEach(([rx, ry], i) => {
          if (i === RED) return;
          const a = (cx - px) * rx + (cy - py) * ry;
          const off = Math.abs((cx - px) * ry - (cy - py) * rx);
          if (a > 0 && off < pitch * 0.5 + Math.max(0, a - radius) * 0.02) {
            const fade = clamp(1 - (a - radius) / (w * 0.5), 0, 1);
            if (hash(gx, gy, 31 + i) < 0.5 + 0.5 * fade) v = Math.max(v, 0.1 + 0.5 * fade);
          }
        });
      }
      dot(cx, cy, s, v);
    }
  }
  ctx.putImageData(img, 0, 0);

  const cells: { x: number; y: number; u: number; under: ImageData }[] = [];
  const seen = new Set<string>();
  const reach = h * 0.95;
  const [rx, ry] = rays[RED];
  for (let a = pitch; a < reach; a += pitch) {
    const x = px + rx * (radius + a), y = py + ry * (radius + a);
    if (x > w - 2 || y > h - 2 || x < 2 || y < 2) break;
    const cx = Math.floor(x / pitch) * pitch + (pitch >> 1), cy = Math.floor(y / pitch) * pitch + (pitch >> 1);
    if (seen.has(`${cx},${cy}`)) continue;
    seen.add(`${cx},${cy}`);
    cells.push({ x: cx - 1, y: cy - 1, u: a / reach, under: ctx.getImageData(cx - 1, cy - 1, 3, 3) });
  }
  return (t: number) => {
    const phase = (t / 8) % 1;
    for (const c of cells) {
      const dist = (((c.u - phase) % 1) + 1) % 1;
      const pulse = Math.exp(-((Math.min(dist, 1 - dist) / 0.08) ** 2));
      ctx.putImageData(c.under, c.x, c.y);
      ctx.fillStyle = `rgba(227, 38, 60, ${clamp((1 - c.u) * (0.35 + 0.55 * pulse), 0, 0.9)})`;
      const s = pulse > 0.5 ? 3 : 2;
      ctx.fillRect(c.x, c.y, s, s);
    }
  };
}
