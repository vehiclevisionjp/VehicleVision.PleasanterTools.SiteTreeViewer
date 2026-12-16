// 書き出す範囲の決め方（純粋な関数。画面の状態を引数で受け取る）。
// 範囲は 4 つ: view（表示中のツリー。開閉は画面のまま）・all（すべて開いた全体）・subtree（選んだサイトとその下）・filter（検索の一致と、その祖先）。
import { ROOT_ID } from './tree-layout.mjs';

export const SCOPES = ['view', 'all', 'subtree', 'filter'];

/** 閉じている所の下を除いた、画面に出ているサイト（サイトトップを除く）の ID。 */
export function visibleIds(tree, collapsed) {
  const ids = new Set();
  const walk = (n) => {
    if (!n.virtual) {
      ids.add(n.id);
    }
    if (!collapsed.has(n.id)) {
      n.children.forEach(walk);
    }
  };
  walk(tree.root);
  return ids;
}

function descendantsOf(node) {
  const ids = new Set();
  const walk = (n) => {
    ids.add(n.id);
    n.children.forEach(walk);
  };
  walk(node);
  return ids;
}

function ancestorsOf(node) {
  const ids = [];
  for (let p = node.parentNode; p; p = p.parentNode) {
    ids.push(p.id);
  }
  return ids;
}

/** keep に含まれるノードだけを残した木の写し。深さは根から数え直す（layoutTree が深さで y を決める）。 */
function cloneTree(root, keep) {
  const nodes = new Map();
  const copy = (n, depth, parentNode) => {
    const c = { ...n, children: [], depth, parentNode };
    nodes.set(c.id, c);
    for (const child of n.children) {
      if (keep.has(child.id)) {
        c.children.push(copy(child, depth + 1, c));
      }
    }
    return c;
  };
  return { root: copy(root, 0, undefined), nodes };
}

/**
 * 範囲ごとの、描くツリー・開閉・薄くするサイト・一覧に出すサイトの ID を返す。
 * 選んだサイトが無い（またはサイトトップ）subtree と、一致が 0 件の filter は、使えない（available=false）。
 * @param {{root:object,nodes:Map<number,object>}} tree buildTree の結果
 * @param {Set<number>} collapsed 画面で閉じているノード
 * @param {'view'|'all'|'subtree'|'filter'} scope
 * @param {{selected:number|null,matches:number[]}} ctx
 */
export function resolveScope(tree, collapsed, scope, ctx) {
  const real = (ids) => [...ids].filter((id) => id !== ROOT_ID && tree.nodes.has(id));
  if (scope === 'view') {
    return { available: true, tree, collapsed, dimIds: new Set(), siteIds: real(visibleIds(tree, collapsed)) };
  }
  if (scope === 'all') {
    return { available: true, tree, collapsed: new Set(), dimIds: new Set(), siteIds: real(visibleIds(tree, new Set())) };
  }
  if (scope === 'subtree') {
    const selected = ctx.selected == null ? null : tree.nodes.get(ctx.selected);
    if (!selected || selected.virtual) {
      return { available: false, tree, collapsed: new Set(), dimIds: new Set(), siteIds: [] };
    }
    const keep = descendantsOf(selected);
    return { available: true, tree: cloneTree(selected, keep), collapsed: new Set(), dimIds: new Set(), siteIds: real(keep) };
  }
  if (scope === 'filter') {
    const matches = (ctx.matches ?? []).filter((id) => tree.nodes.has(id));
    if (matches.length === 0) {
      return { available: false, tree, collapsed: new Set(), dimIds: new Set(), siteIds: [] };
    }
    const keep = new Set([ROOT_ID, ...matches]);
    for (const id of matches) {
      ancestorsOf(tree.nodes.get(id)).forEach((a) => keep.add(a));
    }
    const dim = new Set([...keep].filter((id) => id !== ROOT_ID && !matches.includes(id)));
    return { available: true, tree: cloneTree(tree.root, keep), collapsed: new Set(), dimIds: dim, siteIds: real(matches) };
  }
  throw new Error(`unknown scope: ${scope}`);
}

/** 範囲の見出し（画像の先頭の 1 行・JSON の scope に使う）。 */
export function scopeLabel(scope, tree, ctx) {
  if (scope === 'subtree') {
    const n = tree.nodes.get(ctx.selected);
    return `選択したサイトとその下: ${n?.title ?? ''}（ID ${ctx.selected}）`;
  }
  if (scope === 'filter') {
    return `絞り込みの結果${ctx.query ? `: ${ctx.query}` : ''}`;
  }
  return scope === 'all' ? 'すべてのサイト' : '表示中のツリー';
}
