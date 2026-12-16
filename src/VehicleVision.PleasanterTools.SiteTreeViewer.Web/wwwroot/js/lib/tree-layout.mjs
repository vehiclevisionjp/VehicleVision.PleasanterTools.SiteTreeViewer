// サイトツリーの組み立てと座標計算（画面から切り離した純粋な関数。ブラウザにも Node にも依存しない）。
// 配置は、葉を左から等間隔に並べ、親は子の中央に置く（上から下へ広がる樹形図）。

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
 * @param {{nodeW:number,nodeH:number,gapX:number,gapY:number}} opt
 */
export function layoutTree(tree, collapsed, opt) {
  const { nodeW, nodeH, gapX, gapY } = opt;
  const placed = [];
  const edges = [];
  const index = new Map();
  let leaf = 0;
  const place = (n, parentPlaced) => {
    const kids = collapsed.has(n.id) ? [] : n.children;
    const p = { id: n.id, node: n, x: 0, y: n.depth * (nodeH + gapY), w: nodeW, h: nodeH, hiddenChildren: collapsed.has(n.id) ? n.children.length : 0 };
    placed.push(p);
    index.set(n.id, p);
    const childPlaced = kids.map((k) => place(k, p));
    if (childPlaced.length === 0) {
      p.x = leaf * (nodeW + gapX);
      leaf += 1;
    } else {
      p.x = (childPlaced[0].x + childPlaced[childPlaced.length - 1].x) / 2;
    }
    if (parentPlaced) {
      edges.push({ from: parentPlaced.id, to: n.id });
    }
    return p;
  };
  place(tree.root, null);
  const edgeList = edges.map((e) => {
    const a = index.get(e.from);
    const b = index.get(e.to);
    return { ...e, ...edgeGeometry(a, b) };
  });
  const width = Math.max(leaf, 1) * (nodeW + gapX) - gapX;
  const height = Math.max(...placed.map((p) => p.y + p.h));
  return { nodes: placed, index, edges: edgeList, width, height };
}

/** 親の下辺の中央から、子の上辺の中央へのベジェ曲線（終点は矢印の分だけ手前）。 */
export function edgeGeometry(a, b, arrow = 8) {
  const x1 = a.x + a.w / 2;
  const y1 = a.y + a.h;
  const x2 = b.x + b.w / 2;
  const y2 = b.y - arrow;
  const ym = (y1 + y2) / 2;
  const path = `M${round(x1)} ${round(y1)}C${round(x1)} ${round(ym)} ${round(x2)} ${round(ym)} ${round(x2)} ${round(y2)}`;
  // t = 0.5 のベジェ上の点（枝の印を置く所）
  const mid = { x: (x1 + x2) / 2, y: ym };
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
  return { k, x: (viewport.w - content.width * k) / 2, y: padding };
}

function normalize(text) {
  return String(text).normalize('NFKC').toLowerCase().trim();
}

function round(v) {
  return Math.round(v * 10) / 10;
}
