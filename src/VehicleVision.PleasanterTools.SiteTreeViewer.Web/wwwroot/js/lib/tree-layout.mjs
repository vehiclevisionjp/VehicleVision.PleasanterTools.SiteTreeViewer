// サイトツリーの組み立てと座標計算（画面から切り離した純粋な関数。ブラウザにも Node にも依存しない）。
// 葉を等間隔に並べ、親は子の中央に置く。

/** 最上位の仮想ノード「サイトトップ」の ID。Pleasanter の最上位サイトの ParentId も 0。 */
export const ROOT_ID = 0;

/**
 * サイトの一覧から木を組み立てる。
 * 親が存在しないサイトと、親をたどると輪になるサイトは、サイトトップの直下へ置き、orphan の印を付ける。
 * 親が存在しないときは、gone（GET /api/tree の gone）から、親がゴミ箱にあるか・見つからないかを parentGone に入れる。輪のときは parentCycle。
 * @param {{siteId:number,parentId:number,title:string,referenceType:string}[]} sites
 * @param {{siteId:number,state:string,description?:string}[]} [gone]
 */
export function buildTree(sites, gone = []) {
  const goneById = new Map(gone.map((g) => [g.siteId, g]));
  const nodes = new Map();
  const root = { id: ROOT_ID, parentId: null, title: 'サイトトップ', type: 'Root', children: [], depth: 0, virtual: true, orphan: false };
  nodes.set(ROOT_ID, root);
  for (const s of sites) {
    nodes.set(s.siteId, { id: s.siteId, parentId: s.parentId, title: s.title, type: s.referenceType, children: [], depth: 0, virtual: false, orphan: false });
  }
  for (const node of nodes.values()) {
    if (node.virtual) {
      continue;
    }
    const parent = nodes.get(node.parentId);
    if (parent && parent !== node) {
      parent.children.push(node);
    } else {
      node.orphan = node.parentId !== ROOT_ID;
      if (node.orphan) {
        if (parent === node) {
          node.parentCycle = true; // 自分自身を親にしている
        } else {
          node.parentGone = goneById.get(node.parentId) ?? { siteId: node.parentId, state: 'missing' };
        }
      }
      root.children.push(node);
    }
  }
  // 根からたどれないサイト（親子が輪になっている）を、サイトトップの直下へ
  const reached = new Set();
  const walk = (start) => {
    const stack = [start];
    while (stack.length > 0) {
      const n = stack.pop();
      if (reached.has(n.id)) {
        continue;
      }
      reached.add(n.id);
      stack.push(...n.children);
    }
  };
  walk(root);
  for (const node of nodes.values()) {
    if (!reached.has(node.id)) {
      const parent = nodes.get(node.parentId);
      parent.children = parent.children.filter((c) => c !== node);
      node.orphan = true;
      node.parentCycle = true;
      root.children.push(node);
      walk(node);
    }
  }
  const assignDepth = (n, d) => {
    n.depth = d;
    n.children.sort((a, b) => a.id - b.id);
    for (const c of n.children) {
      c.parentNode = n;
      assignDepth(c, d + 1);
    }
  };
  assignDepth(root, 0);
  return { root, nodes };
}

/** 深さが depth より深い所を閉じた状態（閉じているノードの ID の集合）。 */
export function defaultCollapsed(tree, depth = 2) {
  const collapsed = new Set();
  for (const n of tree.nodes.values()) {
    if (n.depth >= depth && n.children.length > 0) {
      collapsed.add(n.id);
    }
  }
  return collapsed;
}

/**
 * 座標を計算する。x・y はカードの左上。
 * @param {object} tree buildTree の結果
 * @param {Set<number>} collapsed 閉じているノード
 * @param {{nodeW:number,nodeH:number,gapX:number,gapY:number,direction?:'down'|'right',positions?:Map<number,{x:number,y:number}>}} opt
 */
export function layoutTree(tree, collapsed, opt) {
  const { nodeW, nodeH, gapX, gapY, direction = 'down', positions } = opt;
  const horizontal = direction === 'right';
  const depthAxis = horizontal ? 'x' : 'y';
  const leafAxis = horizontal ? 'y' : 'x';
  const depthStep = horizontal ? nodeW + gapY : nodeH + gapY;
  const leafStep = horizontal ? nodeH + gapX : nodeW + gapX;
  const placed = [];
  const edges = [];
  const index = new Map();
  let leaf = 0;
  const place = (n, parentPlaced) => {
    const kids = collapsed.has(n.id) ? [] : n.children;
    const p = { id: n.id, node: n, x: 0, y: 0, w: nodeW, h: nodeH, hiddenChildren: collapsed.has(n.id) ? n.children.length : 0 };
    p[depthAxis] = n.depth * depthStep;
    placed.push(p);
    index.set(n.id, p);
    const childPlaced = kids.map((k) => place(k, p));
    if (childPlaced.length === 0) {
      p[leafAxis] = leaf * leafStep;
      leaf += 1;
    } else {
      p[leafAxis] = (childPlaced[0][leafAxis] + childPlaced[childPlaced.length - 1][leafAxis]) / 2;
    }
    if (parentPlaced) {
      edges.push({ from: parentPlaced.id, to: n.id });
    }
    return p;
  };
  place(tree.root, null);
  let left = Infinity;
  let top = Infinity;
  let right = -Infinity;
  let bottom = -Infinity;
  for (const p of placed) {
    const position = positions?.get(p.id);
    if (position) {
      p.x = position.x;
      p.y = position.y;
    }
    left = Math.min(left, p.x);
    top = Math.min(top, p.y);
    right = Math.max(right, p.x + p.w);
    bottom = Math.max(bottom, p.y + p.h);
  }
  const edgeList = edges.map((e) => {
    const a = index.get(e.from);
    const b = index.get(e.to);
    return { ...e, ...edgeGeometry(a, b, 8, direction) };
  });
  return { nodes: placed, index, edges: edgeList, left, top, width: right - left, height: bottom - top };
}

/** 配置方向の軸で、互いに向き合う辺の中央を結ぶ曲線（終点は矢印の分だけ手前）。 */
export function edgeGeometry(a, b, arrow = 8, direction = 'down') {
  const horizontal = direction === 'right';
  const axis = horizontal ? 'x' : 'y';
  const size = horizontal ? 'w' : 'h';
  const forward = a[axis] + a[size] / 2 <= b[axis] + b[size] / 2;
  const start = { x: a.x + a.w / 2, y: a.y + a.h / 2 };
  const end = { x: b.x + b.w / 2, y: b.y + b.h / 2 };
  start[axis] = a[axis] + (forward ? a[size] : 0);
  end[axis] = b[axis] + (forward ? -arrow : b[size] + arrow);
  const { x: x1, y: y1 } = start;
  const { x: x2, y: y2 } = end;
  // t = 0.5 のベジェ上の点（枝の印を置く所）
  const mid = { x: (x1 + x2) / 2, y: (y1 + y2) / 2 };
  const control1 = { ...start, [axis]: mid[axis] };
  const control2 = { ...end, [axis]: mid[axis] };
  const point = ({ x, y }) => `${round(x)} ${round(y)}`;
  const path = `M${point(start)}C${point(control1)} ${point(control2)} ${point(end)}`;
  return { path, mid, x1, y1, x2, y2 };
}

/** 表示範囲（ワールド座標）と交わるノードだけを返す（遅延描画）。 */
export function cullNodes(placed, view, margin = 0) {
  const left = view.x - margin;
  const top = view.y - margin;
  const right = view.x + view.w + margin;
  const bottom = view.y + view.h + margin;
  return placed.filter((p) => p.x + p.w >= left && p.x <= right && p.y + p.h >= top && p.y <= bottom);
}

/** 検索。タイトルまたは ID に含まれるノード（全角・半角・大文字小文字を同一視）。サイトトップは対象外。 */
export function findMatches(tree, query) {
  const q = normalize(query);
  if (q === '') {
    return [];
  }
  const hits = [];
  for (const n of tree.nodes.values()) {
    if (!n.virtual && (normalize(n.title).includes(q) || String(n.id) === q)) {
      hits.push(n.id);
    }
  }
  return hits.sort((a, b) => a - b);
}

/** 指定したノードの祖先をすべて開いた状態（collapsed のコピー）を返す。 */
export function expandAncestors(tree, collapsed, ids) {
  const next = new Set(collapsed);
  for (const id of ids) {
    let p = tree.nodes.get(id)?.parentNode;
    while (p) {
      next.delete(p.id);
      p = p.parentNode;
    }
  }
  return next;
}

/** 全体が収まる拡大率と位置（拡大はしない。読めなくなるほど縮めない: 下限 minK。収まらない時は中央を見せる）。 */
export function fitTransform(content, viewport, padding = 24, minK = 0.55) {
  const fitK = Math.min(1, (viewport.w - padding * 2) / content.width, (viewport.h - padding * 2) / content.height);
  const k = Math.max(minK, fitK);
  return { k, x: (viewport.w - content.width * k) / 2 - (content.left ?? 0) * k, y: padding - (content.top ?? 0) * k };
}

function normalize(text) {
  return String(text).normalize('NFKC').toLowerCase().trim();
}

function round(v) {
  return Math.round(v * 10) / 10;
}
