// ER の自動配置（自前の階層配置。依存なし・決定的・DOM に触れない純粋な関数）。
// 左から右へ層を並べる。線の向き（リンクを持つ側 → リンク先）が左から右になる。
// 手順: 連結成分に分ける → 循環を除く（逆向きの線として扱う）→ 最長経路で層を決める → 重心法で層内の順序を決める
//       → 層内の y を近傍へ寄せる → 成分を行折り返しで敷き詰める → 線を結ぶ。
// 限界: 層をまたぐ線に中継点は入れない（交差は重心法で減らすが、最小にはしない。またぐ層のサイトの上を通ることがある）。

import { reasonLabel } from './gone.mjs';

export const ER_BOX = Object.freeze({ w: 250, headerH: 46, rowH: 20, padB: 14, maxRows: 6, gapX: 210, gapY: 30, gapComp: 56 });

/** サイトの高さ。行は maxRows まで（超えた分は「ほか N 行」の 1 行）。 */
export function boxHeight(node, opt = ER_BOX) {
  const rows = node.rows.length;
  const shown = rows === 0 ? 0 : Math.min(rows, opt.maxRows) + (rows > opt.maxRows ? 1 : 0);
  return opt.headerH + shown * opt.rowH + (shown > 0 ? 4 : 0) + opt.padB;
}

const round = (v) => Math.round(v * 10) / 10;

/**
 * @param {{nodes:object[],edges:object[]}} model buildErModel の結果
 * @returns {{nodes:object[],index:Map<string,object>,edges:object[],width:number,height:number}}
 */
export function layoutEr(model, opt = ER_BOX) {
  const placed = model.nodes.map((n) => ({ key: n.key, node: n, x: 0, y: 0, w: opt.w, h: boxHeight(n, opt), rank: 0 }));
  const index = new Map(placed.map((p) => [p.key, p]));
  const components = connectedComponents(placed, model.edges);

  const laid = components.map((members) => layoutComponent(members, model.edges, index, opt));
  const total = packComponents(laid, opt);

  const edges = routeEdges(model.edges, index, opt);
  return { nodes: placed, index, edges, width: Math.max(total.width, opt.w), height: Math.max(total.height, 1) };
}

function connectedComponents(placed, edges) {
  const parent = new Map(placed.map((p) => [p.key, p.key]));
  const find = (k) => {
    while (parent.get(k) !== k) {
      parent.set(k, parent.get(parent.get(k)));
      k = parent.get(k);
    }
    return k;
  };
  for (const e of edges) {
    if (parent.has(e.from) && parent.has(e.to)) {
      parent.set(find(e.from), find(e.to));
    }
  }
  const groups = new Map();
  for (const p of placed) {
    const r = find(p.key);
    (groups.get(r) ?? groups.set(r, []).get(r)).push(p);
  }
  // 大きい成分から（同数なら、先頭のサイトの並びで安定させる）
  return [...groups.values()].sort((a, b) => b.length - a.length || placed.indexOf(a[0]) - placed.indexOf(b[0]));
}

function layoutComponent(members, edges, index, opt) {
  const keys = new Set(members.map((m) => m.key));
  const order = new Map(members.map((m, i) => [m.key, i]));
  const out = new Map(members.map((m) => [m.key, []]));
  const inn = new Map(members.map((m) => [m.key, []]));
  const seen = new Set();
  for (const e of edges) {
    if (e.from === e.to || !keys.has(e.from) || !keys.has(e.to)) {
      continue;
    }
    const pair = `${e.from}>${e.to}`;
    if (seen.has(pair)) {
      continue;
    }
    seen.add(pair);
    out.get(e.from).push(e.to);
    inn.get(e.to).push(e.from);
  }

  // 1. 循環を除く（深さ優先。灰色の相手へ戻る線を逆向きにする）。始点は、入る線のないサイトを先に
  const dag = new Map(members.map((m) => [m.key, new Set()]));
  const state = new Map();
  const starts = [...members].sort((a, b) => (inn.get(a.key).length - inn.get(b.key).length) || order.get(a.key) - order.get(b.key));
  for (const s of starts) {
    if (state.has(s.key)) {
      continue;
    }
    const stack = [{ k: s.key, i: 0 }];
    state.set(s.key, 1);
    while (stack.length > 0) {
      const top = stack[stack.length - 1];
      const next = out.get(top.k)[top.i];
      if (next === undefined) {
        state.set(top.k, 2);
        stack.pop();
        continue;
      }
      top.i += 1;
      const st = state.get(next);
      if (st === 1) {
        dag.get(next).add(top.k); // 戻る線は逆向きに
      } else {
        dag.get(top.k).add(next);
        if (st === undefined) {
          state.set(next, 1);
          stack.push({ k: next, i: 0 });
        }
      }
    }
  }

  // 2. 層: 最長経路（Kahn の順）。入る線のないサイトは、後ろへ寄せて線を短くする
  const indeg = new Map(members.map((m) => [m.key, 0]));
  for (const [, tos] of dag) {
    for (const t of tos) {
      indeg.set(t, indeg.get(t) + 1);
    }
  }
  const rank = new Map(members.map((m) => [m.key, 0]));
  const queue = members.filter((m) => indeg.get(m.key) === 0).map((m) => m.key);
  const topo = [];
  for (let h = 0; h < queue.length; h += 1) {
    const k = queue[h];
    topo.push(k);
    for (const t of dag.get(k)) {
      rank.set(t, Math.max(rank.get(t), rank.get(k) + 1));
      indeg.set(t, indeg.get(t) - 1);
      if (indeg.get(t) === 0) {
        queue.push(t);
      }
    }
  }
  const dagIn = new Map(members.map((m) => [m.key, 0]));
  for (const [, tos] of dag) {
    for (const t of tos) {
      dagIn.set(t, dagIn.get(t) + 1);
    }
  }
  for (const k of [...topo].reverse()) {
    if (dagIn.get(k) === 0 && dag.get(k).size > 0) {
      rank.set(k, Math.min(...[...dag.get(k)].map((t) => rank.get(t))) - 1);
    }
  }
  const minRank = Math.min(...rank.values());
  for (const [k, r] of rank) {
    rank.set(k, r - minRank);
  }
  const layerCount = Math.max(...rank.values()) + 1;
  const layers = Array.from({ length: layerCount }, () => []);
  for (const m of members) {
    layers[rank.get(m.key)].push(m.key);
  }

  // 3. 層内の順序: 重心法を、右へ・左へ交互に
  const neighbors = new Map(members.map((m) => [m.key, new Set()]));
  for (const [from, tos] of out) {
    for (const t of tos) {
      neighbors.get(from).add(t);
      neighbors.get(t).add(from);
    }
  }
  const pos = new Map();
  const refresh = () => {
    for (const layer of layers) {
      layer.forEach((k, i) => pos.set(k, (i + 0.5) / layer.length));
    }
  };
  refresh();
  const sweep = (r, towards) => {
    const bary = new Map();
    for (const k of layers[r]) {
      const ps = [...neighbors.get(k)].filter((n) => (towards < 0 ? rank.get(n) < r : rank.get(n) > r)).map((n) => pos.get(n));
      bary.set(k, ps.length > 0 ? ps.reduce((a, b) => a + b, 0) / ps.length : pos.get(k));
    }
    layers[r].sort((a, b) => bary.get(a) - bary.get(b) || order.get(a) - order.get(b));
    refresh();
  };
  for (let i = 0; i < 6; i += 1) {
    for (let r = 1; r < layerCount; r += 1) {
      sweep(r, -1);
    }
    for (let r = layerCount - 2; r >= 0; r -= 1) {
      sweep(r, 1);
    }
  }

  // 4. 座標。x は層ごと。y は、層を縦に積んでから、近傍の中心へ寄せる（重ならない範囲で）
  const xs = [];
  let x = 0;
  for (let r = 0; r < layerCount; r += 1) {
    xs.push(x);
    x += opt.w + opt.gapX;
  }
  const heightOf = (layer) => layer.reduce((s, k) => s + index.get(k).h, 0) + Math.max(0, layer.length - 1) * opt.gapY;
  const tallest = Math.max(...layers.map(heightOf));
  layers.forEach((layer, r) => {
    let y = (tallest - heightOf(layer)) / 2;
    for (const k of layer) {
      const p = index.get(k);
      p.x = xs[r];
      p.y = y;
      p.rank = r;
      y += p.h + opt.gapY;
    }
  });
  const relax = (r, towards) => {
    const layer = layers[r];
    const want = layer.map((k) => {
      const p = index.get(k);
      const cs = [...neighbors.get(k)].filter((n) => (towards < 0 ? rank.get(n) < r : rank.get(n) > r)).map((n) => index.get(n).y + index.get(n).h / 2);
      return cs.length > 0 ? cs.reduce((a, b) => a + b, 0) / cs.length - p.h / 2 : p.y;
    });
    const ys = [...want];
    for (let i = 1; i < layer.length; i += 1) {
      ys[i] = Math.max(ys[i], ys[i - 1] + index.get(layer[i - 1]).h + opt.gapY);
    }
    // 一様にずらしても間隔は保たれる。希望との差の平均を引いて、下へ流れないようにする
    const shift = ys.reduce((s, y, i) => s + (y - want[i]), 0) / Math.max(1, ys.length);
    layer.forEach((k, i) => {
      index.get(k).y = ys[i] - shift;
    });
  };
  for (let i = 0; i < 4; i += 1) {
    for (let r = 1; r < layerCount; r += 1) {
      relax(r, -1);
    }
    for (let r = layerCount - 2; r >= 0; r -= 1) {
      relax(r, 1);
    }
  }
  // 成分の左上を原点に
  const minY = Math.min(...members.map((m) => index.get(m.key).y));
  let width = 0;
  let height = 0;
  for (const m of members) {
    const p = index.get(m.key);
    p.y -= minY;
    width = Math.max(width, p.x + p.w);
    height = Math.max(height, p.y + p.h);
  }
  return { members, width, height };
}

/** 成分を、行折り返しで敷き詰める（つながりのない表が、縦一列に伸びないように）。 */
function packComponents(laid, opt) {
  const area = laid.reduce((s, c) => s + c.width * c.height, 0);
  const maxRow = Math.max(...laid.map((c) => c.width), Math.sqrt(area) * 1.6, 1200);
  let x = 0;
  let y = 0;
  let rowH = 0;
  let width = 0;
  for (const c of laid) {
    if (x > 0 && x + c.width > maxRow) {
      x = 0;
      y += rowH + opt.gapComp;
      rowH = 0;
    }
    for (const m of c.members) {
      m.x += x;
      m.y += y;
    }
    x += c.width + opt.gapComp;
    rowH = Math.max(rowH, c.height);
    width = Math.max(width, x - opt.gapComp);
  }
  return { width, height: y + rowH };
}

// ---- 線 ----------------------------------------------------------------

/**
 * 線を結ぶ。サイトの左右の辺に、つなぐ位置を散らす。
 * 向き: 右の層へ（右辺 → 左辺）・左の層へ（左辺 → 右辺）・同じ層（右辺どうし）・自己参照（右辺の輪）。
 */
function routeEdges(edges, index, opt) {
  const ports = new Map(); // `${key}|${side}` → [{ edge, end, otherY }]
  const side = (e) => {
    const a = index.get(e.from);
    const b = index.get(e.to);
    if (e.from === e.to) {
      return { s: 'R', t: 'R' };
    }
    if (a.rank < b.rank || (a.rank === b.rank && a.x < b.x)) {
      return { s: 'R', t: 'L' };
    }
    if (a.rank > b.rank) {
      return { s: 'L', t: 'R' };
    }
    return { s: 'R', t: 'R' };
  };
  const sides = new Map();
  for (const e of edges) {
    const a = index.get(e.from);
    const b = index.get(e.to);
    if (!a || !b) {
      continue;
    }
    const s = side(e);
    sides.set(e.key, s);
    if (e.self) {
      continue;
    }
    for (const [k, sd, end, other] of [[e.from, s.s, 's', b], [e.to, s.t, 't', a]]) {
      const id = `${k}|${sd}`;
      (ports.get(id) ?? ports.set(id, []).get(id)).push({ e, end, otherY: other.y + other.h / 2 });
    }
  }
  const at = new Map(); // `${edgeKey}|${end}` → y
  for (const [id, list] of ports) {
    const p = index.get(id.split('|')[0]);
    list.sort((a, b) => a.otherY - b.otherY || a.e.key.localeCompare(b.e.key));
    const top = p.y + opt.headerH * 0.5;
    const span = Math.max(p.h - opt.headerH * 0.5 - 10, 10);
    list.forEach((it, i) => at.set(`${it.e.key}|${it.end}`, list.length === 1 ? p.y + Math.min(p.h / 2, opt.headerH / 2 + 8) : top + (span * (i + 1)) / (list.length + 1)));
  }

  const labels = [];
  return edges.filter((e) => index.has(e.from) && index.has(e.to)).map((e) => {
    const a = index.get(e.from);
    const b = index.get(e.to);
    const s = sides.get(e.key);
    let geo;
    if (e.self) {
      geo = selfLoop(a);
    } else {
      const x1 = s.s === 'R' ? a.x + a.w : a.x;
      const x2 = s.t === 'R' ? b.x + b.w : b.x;
      const y1 = at.get(`${e.key}|s`);
      const y2 = at.get(`${e.key}|t`);
      const d1 = s.s === 'R' ? 1 : -1;
      const d2 = s.t === 'R' ? 1 : -1;
      const dx = Math.max(48, Math.abs(x2 - x1) * 0.45);
      const c1 = { x: x1 + d1 * dx, y: y1 };
      const c2 = { x: x2 + d2 * dx, y: y2 };
      geo = {
        start: { x: x1, y: y1, dir: d1 },
        end: { x: x2, y: y2, dir: d2 },
        path: `M${round(x1)} ${round(y1)}C${round(c1.x)} ${round(c1.y)} ${round(c2.x)} ${round(c2.y)} ${round(x2)} ${round(y2)}`,
        mid: { x: (x1 + 3 * c1.x + 3 * c2.x + x2) / 8, y: (y1 + 3 * c1.y + 3 * c2.y + y2) / 8 },
        bbox: bboxOf([{ x: x1, y: y1 }, c1, c2, { x: x2, y: y2 }]),
      };
    }
    const label = placeLabel(e, geo, labels);
    return { ...e, ...geo, label, bbox: unionBox(geo.bbox, label.box) };
  });
}

function selfLoop(a) {
  const x = a.x + a.w;
  const y1 = a.y + a.h * 0.3;
  const y2 = a.y + a.h * 0.7;
  const bulge = 56;
  return {
    start: { x, y: y1, dir: 1 },
    end: { x, y: y2, dir: 1 },
    path: `M${round(x)} ${round(y1)}C${round(x + bulge)} ${round(y1 - 14)} ${round(x + bulge)} ${round(y2 + 14)} ${round(x)} ${round(y2)}`,
    mid: { x: x + bulge * 0.75, y: (y1 + y2) / 2 },
    bbox: { x1: x, y1: y1 - 14, x2: x + bulge, y2: y2 + 14 },
  };
}

/** 線の注記（列名と、ルックアップ・リンク切れの 2 行目）の位置。重ならないよう、下へずらす。 */
function placeLabel(e, geo, placed) {
  const first = e.column;
  const second = e.broken ? `リンク切れ（${reasonLabel(e.reason)}）` : e.lookups.length > 0 ? lookupSummary(e.lookups) : null;
  const w = Math.min(190, Math.max(estimate(first, 11) + 22, second ? estimate(second, 10) * 1.1 + 34 : 0, 40));
  const h = second ? 34 : 20;
  let x = geo.mid.x;
  let y = geo.mid.y;
  if (e.self) {
    x = geo.mid.x + w / 2 + 4;
  }
  for (let i = 0; i < 8 && placed.some((b) => overlaps({ x1: x - w / 2, y1: y - h / 2, x2: x + w / 2, y2: y + h / 2 }, b)); i += 1) {
    y += h + 4;
  }
  const box = { x1: x - w / 2, y1: y - h / 2, x2: x + w / 2, y2: y + h / 2 };
  placed.push(box);
  return { x, y, w, h, first, second, box };
}

function lookupSummary(lookups) {
  const l = lookups[0];
  const one = `${l.from}${l.type === 'DisplayName' ? '（表示名）' : ''} → ${l.to}`;
  return lookups.length > 1 ? `${one} ほか ${lookups.length - 1}` : one;
}

const estimate = (text, size) => {
  let em = 0;
  for (const ch of text) {
    em += /[\u0000-\u007f｡-ﾟ]/.test(ch) ? 0.55 : 1;
  }
  return em * size;
};

const overlaps = (a, b) => a.x1 < b.x2 && a.x2 > b.x1 && a.y1 < b.y2 && a.y2 > b.y1;
const bboxOf = (pts) => ({ x1: Math.min(...pts.map((p) => p.x)), y1: Math.min(...pts.map((p) => p.y)), x2: Math.max(...pts.map((p) => p.x)), y2: Math.max(...pts.map((p) => p.y)) });
const unionBox = (a, b) => ({ x1: Math.min(a.x1, b.x1), y1: Math.min(a.y1, b.y1), x2: Math.max(a.x2, b.x2), y2: Math.max(a.y2, b.y2) });

/** 表示範囲（ワールド座標）と交わるサイト・線だけ（遅延描画）。 */
export function cullEr(layout, view, margin = 0) {
  const l = view.x - margin;
  const t = view.y - margin;
  const r = view.x + view.w + margin;
  const b = view.y + view.h + margin;
  return {
    nodes: layout.nodes.filter((p) => p.x + p.w >= l && p.x <= r && p.y + p.h + 12 >= t && p.y - 12 <= b),
    edges: layout.edges.filter((e) => e.bbox.x2 >= l && e.bbox.x1 <= r && e.bbox.y2 >= t && e.bbox.y1 <= b),
  };
}

/** 全体の外接矩形に、線の注記・輪のはみ出しを含めた、描く範囲の幅と高さ。 */
export function contentBounds(layout) {
  let x2 = layout.width;
  let y2 = layout.height;
  let x1 = 0;
  let y1 = 0;
  for (const e of layout.edges) {
    x1 = Math.min(x1, e.bbox.x1);
    y1 = Math.min(y1, e.bbox.y1);
    x2 = Math.max(x2, e.bbox.x2);
    y2 = Math.max(y2, e.bbox.y2);
  }
  return { x: x1 - 16, y: y1 - 16, width: x2 - x1 + 32, height: y2 - y1 + 32 };
}
