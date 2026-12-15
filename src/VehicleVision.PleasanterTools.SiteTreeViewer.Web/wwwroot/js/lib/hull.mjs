// 凸包と、角丸の輪郭（承継のまとまりを囲む点線）の計算。純粋な関数。

/** Andrew の単調連鎖法。反時計回り・同一直線上の点は除く。 */
export function convexHull(points) {
  const pts = [...new Map(points.map((p) => [`${p.x},${p.y}`, p])).values()].sort((a, b) => a.x - b.x || a.y - b.y);
  if (pts.length <= 2) {
    return pts;
  }
  const cross = (o, a, b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
  const lower = [];
  for (const p of pts) {
    while (lower.length >= 2 && cross(lower[lower.length - 2], lower[lower.length - 1], p) <= 0) {
      lower.pop();
    }
    lower.push(p);
  }
  const upper = [];
  for (const p of [...pts].reverse()) {
    while (upper.length >= 2 && cross(upper[upper.length - 2], upper[upper.length - 1], p) <= 0) {
      upper.pop();
    }
    upper.push(p);
  }
  lower.pop();
  upper.pop();
  return [...lower, ...upper];
}

/** 矩形の四隅を pad だけ外へ広げた点。 */
export function rectCorners(rects, pad) {
  return rects.flatMap((r) => [
    { x: r.x - pad, y: r.y - pad },
    { x: r.x + r.w + pad, y: r.y - pad },
    { x: r.x + r.w + pad, y: r.y + r.h + pad },
    { x: r.x - pad, y: r.y + r.h + pad },
  ]);
}

/**
 * 多角形の各頂点を、半径 radius の曲線で丸めた SVG のパス。
 * 辺が短い時は、辺の半分までに収める。
 */
export function roundedPolygonPath(poly, radius) {
  const n = poly.length;
  if (n < 3) {
    return '';
  }
  const f = (v) => Math.round(v * 10) / 10;
  const segments = [];
  for (let i = 0; i < n; i += 1) {
    const prev = poly[(i + n - 1) % n];
    const cur = poly[i];
    const next = poly[(i + 1) % n];
    const dPrev = Math.hypot(cur.x - prev.x, cur.y - prev.y);
    const dNext = Math.hypot(next.x - cur.x, next.y - cur.y);
    const r = Math.min(radius, dPrev / 2, dNext / 2);
    const a = { x: cur.x + ((prev.x - cur.x) / dPrev) * r, y: cur.y + ((prev.y - cur.y) / dPrev) * r };
    const b = { x: cur.x + ((next.x - cur.x) / dNext) * r, y: cur.y + ((next.y - cur.y) / dNext) * r };
    segments.push({ a, cur, b });
  }
  let d = `M${f(segments[0].a.x)} ${f(segments[0].a.y)}`;
  for (let i = 0; i < n; i += 1) {
    const s = segments[i];
    if (i > 0) {
      d += `L${f(s.a.x)} ${f(s.a.y)}`;
    }
    d += `Q${f(s.cur.x)} ${f(s.cur.y)} ${f(s.b.x)} ${f(s.b.y)}`;
  }
  return `${d}Z`;
}

/** 矩形の集まりを囲む、角丸の凸包のパス（矩形が 0 件なら空）。 */
export function hullPathForRects(rects, pad = 12, radius = 16) {
  if (rects.length === 0) {
    return '';
  }
  return roundedPolygonPath(convexHull(rectCorners(rects, pad)), radius);
}
