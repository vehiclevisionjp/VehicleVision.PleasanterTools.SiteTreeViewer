// ER ビューのデータの組み立て（画面から切り離した純粋な関数。DOM に触れない）。
// 入力は、サイトツリー（buildTree の結果）と、GET /api/links の結果（リンクの取り出し）。
// 出力は、サイト（テーブルサイト）・線（リンク列）・件数。配置は er-layout.mjs、描画は er-render.mjs。
//
// 用語:
//  - サイトの種類 kind: table（範囲内のテーブルサイト）・external（範囲の外のサイト。淡く描く）・missing（リンク先が存在しない／削除済み）
//  - 線の向きは、リンク列を持つ側（N）から、リンク先（1）。リンク列は、1 件の記録が 1 件の記録を指す。

import { goneState, reasonLabel, reasonState } from './gone.mjs';

export const ER_TABLE_TYPES = new Set(['Issues', 'Results']);

/** サイトがこの数を超える範囲は、自動では描かず、絞り込みを案内する。 */
export const ER_LAZY_THRESHOLD = 150;

/** 線 1 本の多重度（リンクを持つ側 N・リンク先 1）。 */
export const ER_MULTIPLICITY = Object.freeze({ source: 'N', target: '1' });

/** リンク先が見つからない理由の呼び方。Deleted = ゴミ箱にある、Missing = 見つからない（物理的に削除済み・存在しない）。 */
export const missingLabel = (reason) => reasonLabel(reason);

/** リンク先のアイコンと種別の呼び方（ゴミ箱にある / 見つからない）。 */
export const missingInfo = (reason) => ({ icon: goneState(reasonState(reason)).icon, label: reason === 'Deleted' ? 'ゴミ箱' : 'リンク先なし' });

/** ゴミ箱にあるリンク先の、削除前のタイトルを使った名前。見つからないものは、名前が分からない。 */
export const missingTitle = (reason, trashTitle) =>
  reason === 'Deleted' ? (trashTitle ? `${trashTitle}（ゴミ箱）` : 'ゴミ箱のサイト') : '見つからないサイト';

/** 存在しないサイトのキー（存在するサイトは String(siteId)）。 */
export const missingKey = (siteId) => `m${siteId}`;

/** 選んだ範囲のサイト ID の集合（subtree: その下すべて・site: そのサイトだけ）。all は null（すべて）。 */
function scopeIds(tree, scope) {
  if (!scope || scope.kind === 'all') {
    return null;
  }
  const start = tree.nodes.get(scope.id);
  if (!start) {
    return new Set();
  }
  const ids = new Set();
  const stack = [start];
  while (stack.length > 0) {
    const n = stack.pop();
    ids.add(n.id);
    if (scope.kind === 'subtree') {
      stack.push(...n.children);
    }
  }
  return ids;
}

const byKey = (a, b) => {
  const na = Number(a.id ?? a);
  const nb = Number(b.id ?? b);
  return na - nb;
};

/**
 * ER のサイトと線を作る。
 * @param {object} p
 * @param {{nodes:Map<number,object>}} p.tree buildTree の結果
 * @param {{relations:object[],broken:object[],unreadable:object[]}} p.report GET /api/links の結果（キャメルケース）
 * @param {{kind:'all'}|{kind:'subtree',id:number}|{kind:'site',id:number}} [p.scope]
 *   subtree: そのサイトの下のテーブル。site: そのサイトと、直接リンクでつながるサイト
 * @param {boolean} [p.includeExternal] 範囲の外とのリンクを、淡いサイトで出す（既定 true）
 * @param {boolean} [p.showIsolated] リンクのないテーブルサイトも出す（既定 false）
 */
export function buildErModel({ tree, report, scope = { kind: 'all' }, includeExternal = true, showIsolated = false }) {
  const exists = (id) => tree.nodes.has(id) && !tree.nodes.get(id).virtual;
  const brokenBy = new Map((report.broken ?? []).map((b) => [`${b.sourceSiteId}:${b.columnName}:${b.targetSiteId}`, b]));
  const relations = (report.relations ?? []).filter((r) => exists(r.sourceSiteId));

  // 範囲の中のサイト。site は、リンクでつながる隣まで広げる
  let inScope = scopeIds(tree, scope);
  if (scope?.kind === 'site' && inScope) {
    for (const r of relations) {
      if (r.sourceSiteId === scope.id && exists(r.targetSiteId)) {
        inScope.add(r.targetSiteId);
      }
      if (r.targetSiteId === scope.id) {
        inScope.add(r.sourceSiteId);
      }
    }
  }
  const isIn = (id) => inScope === null || inScope.has(id);
  const externalAllowed = includeExternal && scope?.kind !== 'site';

  // 範囲に関わる線: どちらかの端が範囲内。範囲外の端は、externalAllowed のときだけ。存在しない先は、出元が範囲内なら常に出す
  const edges = [];
  for (const r of relations) {
    const targetExists = exists(r.targetSiteId);
    const sourceIn = isIn(r.sourceSiteId);
    const targetIn = targetExists && isIn(r.targetSiteId);
    if (!sourceIn && !targetIn) {
      continue;
    }
    if (targetExists && sourceIn !== targetIn && !externalAllowed) {
      continue;
    }
    if (!targetExists && !sourceIn) {
      continue;
    }
    const b = brokenBy.get(`${r.sourceSiteId}:${r.columnName}:${r.targetSiteId}`);
    const to = targetExists ? String(r.targetSiteId) : missingKey(r.targetSiteId);
    edges.push({
      key: `${r.sourceSiteId}:${r.columnName}:${r.targetSiteId}`,
      from: String(r.sourceSiteId),
      to,
      column: r.columnName,
      origin: r.origin,
      lookups: (r.lookups ?? []).map((l) => ({ from: l.from, to: l.to, type: l.type ?? 'Value', overwrite: l.overwrite !== false })),
      broken: !targetExists,
      reason: !targetExists ? (b?.reason ?? 'Missing') : null,
      gone: !targetExists && b?.reason === 'Deleted' ? { title: b.targetTitle ?? null, deletedAt: b.deletedAt ?? null, deletedBy: b.deletedBy ?? null } : null,
      self: String(r.sourceSiteId) === to,
      multiplicity: ER_MULTIPLICITY,
    });
  }

  // サイト
  const nodes = new Map();
  const addTable = (id, kind) => {
    const key = String(id);
    if (nodes.has(key)) {
      return nodes.get(key);
    }
    const t = tree.nodes.get(id);
    const node = { key, id, title: t.title, type: t.type, kind, path: pathOf(t), rows: [], outCount: 0, inCount: 0, unreadable: null, missing: false, reason: null };
    nodes.set(key, node);
    return node;
  };
  for (const e of edges) {
    for (const key of [e.from, e.to]) {
      if (key.startsWith('m')) {
        if (!nodes.has(key)) {
          const id = Number(key.slice(1));
          nodes.set(key, { key, id, title: missingTitle(e.reason, e.gone?.title), type: 'Missing', kind: 'missing', path: '', rows: [], outCount: 0, inCount: 0, unreadable: null, missing: true, reason: e.reason, gone: e.gone });
        }
        continue;
      }
      const id = Number(key);
      addTable(id, isIn(id) ? 'table' : 'external');
    }
  }
  // 設定の JSON を読めないテーブルは、範囲内なら、異常として出す
  const unreadable = new Map((report.unreadable ?? []).map((u) => [u.siteId, u.reason]));
  for (const [id, reason] of unreadable) {
    if (exists(id) && isIn(id)) {
      addTable(id, 'table').unreadable = reason;
    }
  }
  if (showIsolated) {
    for (const t of tree.nodes.values()) {
      if (!t.virtual && ER_TABLE_TYPES.has(t.type) && isIn(t.id)) {
        addTable(t.id, 'table');
      }
    }
  }

  // サイトの中の行: リンク列（→ 先）と、ルックアップで埋まる列（← 先.列）
  for (const e of edges) {
    const src = nodes.get(e.from);
    const dst = nodes.get(e.to);
    src.outCount += 1;
    dst.inCount += 1;
    src.rows.push({ kind: 'link', column: e.column, targetKey: e.to, targetTitle: dst.title, targetMissing: e.broken, edgeKey: e.key });
  }
  for (const e of edges) {
    const src = nodes.get(e.from);
    const dst = nodes.get(e.to);
    for (const l of e.lookups) {
      src.rows.push({ kind: 'lookup', column: l.to, from: l.from, via: e.column, targetKey: e.to, targetTitle: dst.title, lookupType: l.type, edgeKey: e.key });
    }
  }

  const list = [...nodes.values()].sort((a, b) => (a.missing - b.missing) || byKey(a, b));
  const stats = {
    tables: list.filter((n) => n.kind === 'table').length,
    external: list.filter((n) => n.kind === 'external').length,
    missing: list.filter((n) => n.kind === 'missing').length,
    relations: edges.length,
    broken: edges.filter((e) => e.broken).length,
    lookups: edges.reduce((s, e) => s + e.lookups.length, 0),
    isolated: list.filter((n) => n.kind === 'table' && n.outCount + n.inCount === 0).length,
    unreadable: list.filter((n) => n.unreadable).length,
  };
  return {
    nodes: list,
    edges: edges.sort((a, b) => a.key.localeCompare(b.key, 'en', { numeric: true })),
    stats,
    scope,
    boxCount: list.length,
  };
}

function pathOf(treeNode) {
  const names = [];
  for (let n = treeNode; n && !n.virtual; n = n.parentNode) {
    names.unshift(n.title);
  }
  return names.join(' / ');
}

/** ツリーのフォルダ（種別 Sites）を、範囲の選択肢として並べる（ツリーの順。depth はインデント用）。 */
export function erFolderOptions(tree) {
  const out = [];
  const walk = (n, depth) => {
    for (const c of n.children) {
      if (c.type === 'Sites') {
        out.push({ id: c.id, title: c.title, depth, tables: countTables(c) });
        walk(c, depth + 1);
      }
    }
  };
  walk(tree.root, 0);
  return out;
}

function countTables(node) {
  let n = ER_TABLE_TYPES.has(node.type) ? 1 : 0;
  for (const c of node.children) {
    n += countTables(c);
  }
  return n;
}

/**
 * サイトが多すぎるときの、絞り込みの候補。サイトの数がしきい値以内に収まる、最も大きいフォルダを、数の多い順に返す。
 * 数えるのは、リンクに関わるテーブルサイト（線の出元か先）。
 * @returns {{id:number,title:string,boxes:number}[]}
 */
export function erScopeSuggestions(tree, report, { threshold = ER_LAZY_THRESHOLD, max = 8 } = {}) {
  const linked = new Set();
  for (const r of report.relations ?? []) {
    linked.add(r.sourceSiteId);
    if (tree.nodes.has(r.targetSiteId)) {
      linked.add(r.targetSiteId);
    }
  }
  const counts = new Map();
  const count = (n) => {
    let c = linked.has(n.id) && !n.virtual ? 1 : 0;
    for (const child of n.children) {
      c += count(child);
    }
    counts.set(n.id, c);
    return c;
  };
  count(tree.root);
  const picked = [];
  const visit = (n) => {
    for (const c of n.children) {
      if (c.type !== 'Sites') {
        continue;
      }
      const boxes = counts.get(c.id);
      if (boxes === 0) {
        continue;
      }
      if (boxes <= threshold) {
        picked.push({ id: c.id, title: c.title, boxes });
      } else {
        visit(c);
      }
    }
  };
  visit(tree.root);
  return picked.sort((a, b) => b.boxes - a.boxes || a.id - b.id).slice(0, max);
}

/** 画面の見出し（件数の要約）。 */
export function erSummaryText(stats) {
  const parts = [`テーブル ${stats.tables} 件`, `リンク ${stats.relations} 本`];
  if (stats.external > 0) {
    parts.push(`範囲外 ${stats.external} 件`);
  }
  if (stats.broken > 0) {
    parts.push(`リンク切れ ${stats.broken} 本`);
  }
  if (stats.lookups > 0) {
    parts.push(`ルックアップ ${stats.lookups} 件`);
  }
  if (stats.unreadable > 0) {
    parts.push(`設定を読めない ${stats.unreadable} 件`);
  }
  return parts.join('・');
}

/** ルックアップ 1 件の短い表記。例: `Title → ClassB`（表示名なら `Title（表示名）→ ClassB`）。 */
export function lookupText(l) {
  return `${l.from}${l.type === 'DisplayName' ? '（表示名）' : ''} → ${l.to}`;
}
