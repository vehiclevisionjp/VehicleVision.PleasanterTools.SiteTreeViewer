// 2 つのスナップショットの差分（Issue #10）。DOM にも通信にも触れない純粋な関数。定義は _documents/スナップショットと差分.md。
// 入力は snapshot.mjs の normalizeSnapshot を通ったスナップショット（前 = 基準、後 = 比較先）。

import { PERMISSION_BITS } from './snapshot.mjs';

/** 変更の種類の識別子。 */
export const CHANGE = {
  inheritCut: 'inheritCut',
  inheritRestored: 'inheritRestored',
  inheritRetargeted: 'inheritRetargeted',
  inheritBroken: 'inheritBroken',
  inheritOther: 'inheritOther',
  permissionAdded: 'permissionAdded',
  permissionRemoved: 'permissionRemoved',
  permissionChanged: 'permissionChanged',
  renamed: 'renamed',
  moved: 'moved',
  typeChanged: 'typeChanged',
};

export const CHANGE_LABEL = {
  inheritCut: '承継の切断',
  inheritRestored: '承継の復活',
  inheritRetargeted: '承継元の付け替え',
  inheritBroken: '承継元が不明になった',
  inheritOther: '承継の変更',
  permissionAdded: '権限の追加（相手ごと）',
  permissionRemoved: '権限の削除（相手ごと）',
  permissionChanged: '権限の種類の増減',
  renamed: 'サイト名の変更',
  moved: '親の変更',
  typeChanged: '種別の変更',
};

const PRINCIPAL_LABEL = { all: '全ユーザー', dept: '組織', group: 'グループ', user: 'ユーザー' };
const BIT_LABEL = {
  Read: '読み取り', Create: '作成', Update: '更新', Delete: '削除', SendMail: 'メール送信',
  Export: 'エクスポート', Import: 'インポート', ManageSite: 'サイト管理', ManagePermission: '権限管理', Other: 'その他',
};

export const principalLabel = (type) => PRINCIPAL_LABEL[type] ?? type;
export const bitLabel = (key) => BIT_LABEL[key] ?? key;

/** 権限種別値のビットを、識別子の並びにする（未知のビットは「その他」へまとめる）。 */
export function bitNames(value) {
  const v = BigInt(value);
  const names = PERMISSION_BITS.filter((p) => (v & p.bit) !== 0n).map((p) => p.key);
  const known = PERMISSION_BITS.reduce((a, p) => a | p.bit, 0n);
  if ((v & ~known) !== 0n) {
    names.push('Other');
  }
  return names;
}

const principalKey = (p) => `${p.principalType}:${p.principalId}`;

function permissionMap(site) {
  const map = new Map();
  for (const p of site.permissions) {
    const key = principalKey(p);
    const previous = map.get(key);
    // 同じ相手の行が重なっているときは、種類を合わせる（実効の権限は OR）
    map.set(key, previous ? { ...previous, permissionType: Number(BigInt(previous.permissionType) | BigInt(p.permissionType)) } : p);
  }
  return map;
}

const principalOf = (p) => ({ principalType: p.principalType, principalId: p.principalId, principalName: p.principalName, loginId: p.loginId ?? null });

function inheritanceChange(b, a) {
  const x = b.inheritance;
  const y = a.inheritance;
  if (x.state === y.state && x.fromSiteId === y.fromSiteId) {
    return null;
  }
  const from = { state: x.state, fromSiteId: x.fromSiteId, fromTitle: x.fromTitle };
  const to = { state: y.state, fromSiteId: y.fromSiteId, fromTitle: y.fromTitle };
  let type = CHANGE.inheritOther;
  if (x.state === 'inherited' && y.state === 'own') {
    type = CHANGE.inheritCut;
  } else if ((x.state === 'own' || x.state === 'missing' || x.state === 'trash') && y.state === 'inherited') {
    type = CHANGE.inheritRestored;
  } else if (x.state === 'inherited' && y.state === 'inherited') {
    type = CHANGE.inheritRetargeted;
  } else if ((y.state === 'missing' || y.state === 'trash') && x.state !== 'missing' && x.state !== 'trash') {
    type = CHANGE.inheritBroken;
  }
  return { type, from, to };
}

function permissionChanges(b, a) {
  const before = permissionMap(b);
  const after = permissionMap(a);
  const out = [];
  for (const [key, p] of after) {
    const old = before.get(key);
    if (!old) {
      out.push({ type: CHANGE.permissionAdded, ...principalOf(p), permissionType: p.permissionType, gained: bitNames(p.permissionType), lost: [] });
      continue;
    }
    const was = BigInt(old.permissionType);
    const now = BigInt(p.permissionType);
    if (was !== now) {
      out.push({ type: CHANGE.permissionChanged, ...principalOf(p), before: old.permissionType, after: p.permissionType, gained: bitNames(now & ~was), lost: bitNames(was & ~now) });
    }
  }
  for (const [key, old] of before) {
    if (!after.has(key)) {
      out.push({ type: CHANGE.permissionRemoved, ...principalOf(old), permissionType: old.permissionType, gained: [], lost: bitNames(old.permissionType) });
    }
  }
  return out;
}

/** 権限の変更が、承継元の変更に由来するか（前後とも、同じサイトから承継している）。 */
const derivedFromSource = (b, a) =>
  b.inheritance.state === 'inherited' && a.inheritance.state === 'inherited'
  && b.inheritance.fromSiteId === a.inheritance.fromSiteId && a.inheritance.fromSiteId !== a.siteId;

/**
 * 2 つのスナップショットの差分。
 * @param {object} before 基準（前）
 * @param {object} after 比較先（後）
 * @returns {{
 *   added: object[], removed: object[], changed: object[], bySite: Map<number,object>,
 *   summary: Record<string,number>
 * }}
 *   added / removed: { siteId, title, path, siteType }。changed: { siteId, title, path, derived, changes[] }。
 *   changed の並びは後のスナップショットの順（ツリーの順）。removed は前の順。
 */
export function diffSnapshots(before, after) {
  const beforeById = new Map(before.sites.map((s) => [s.siteId, s]));
  const afterById = new Map(after.sites.map((s) => [s.siteId, s]));
  const brief = (s) => ({ siteId: s.siteId, title: s.title, path: [...s.path], siteType: s.siteType });
  const added = after.sites.filter((s) => !beforeById.has(s.siteId)).map(brief);
  const removed = before.sites.filter((s) => !afterById.has(s.siteId)).map(brief);
  const changed = [];
  const bySite = new Map();
  for (const a of after.sites) {
    const b = beforeById.get(a.siteId);
    if (!b) {
      continue;
    }
    const changes = [];
    const inherit = inheritanceChange(b, a);
    if (inherit) {
      changes.push(inherit);
    }
    changes.push(...permissionChanges(b, a));
    if (b.title !== a.title) {
      changes.push({ type: CHANGE.renamed, from: b.title, to: a.title });
    }
    if (b.parentSiteId !== a.parentSiteId) {
      changes.push({ type: CHANGE.moved, from: { siteId: b.parentSiteId, title: b.parentTitle }, to: { siteId: a.parentSiteId, title: a.parentTitle } });
    }
    if (b.siteType !== a.siteType) {
      changes.push({ type: CHANGE.typeChanged, from: b.siteType, to: a.siteType });
    }
    if (changes.length > 0) {
      const entry = { ...brief(a), derived: derivedFromSource(b, a) && !inherit, derivedFromSiteId: a.inheritance.fromSiteId, changes };
      changed.push(entry);
      bySite.set(a.siteId, entry);
    }
  }
  for (const s of added) {
    bySite.set(s.siteId, { ...s, added: true, changes: [] });
  }
  return { added, removed, changed, bySite, summary: summarize(added, removed, changed) };
}

function summarize(added, removed, changed) {
  const count = (type) => changed.filter((c) => c.changes.some((x) => x.type === type)).length;
  const rows = (type) => changed.reduce((n, c) => n + c.changes.filter((x) => x.type === type).length, 0);
  const gained = changed.flatMap((c) => c.changes).reduce((n, x) => n + (x.gained?.length ?? 0), 0);
  const lost = changed.flatMap((c) => c.changes).reduce((n, x) => n + (x.lost?.length ?? 0), 0);
  return {
    added: added.length,
    removed: removed.length,
    changed: changed.length,
    inheritCut: count(CHANGE.inheritCut),
    inheritRestored: count(CHANGE.inheritRestored),
    inheritOther: count(CHANGE.inheritRetargeted) + count(CHANGE.inheritBroken) + count(CHANGE.inheritOther),
    permissionSites: changed.filter((c) => c.changes.some((x) => x.gained || x.lost)).length,
    permissionPrincipalsAdded: rows(CHANGE.permissionAdded),
    permissionPrincipalsRemoved: rows(CHANGE.permissionRemoved),
    permissionTypesGained: gained,
    permissionTypesLost: lost,
    other: changed.filter((c) => c.changes.some((x) => [CHANGE.renamed, CHANGE.moved, CHANGE.typeChanged].includes(x.type))).length,
  };
}

/** 変更が 1 つも無いか。 */
export const isEmptyDiff = (diff) => diff.added.length === 0 && diff.removed.length === 0 && diff.changed.length === 0;

const names = (keys) => keys.map(bitLabel).join('・');
const who = (c) => `${principalLabel(c.principalType)}「${c.principalName}」`;

/** 変更 1 件の説明（1 行の文）。 */
export function describeChange(c) {
  switch (c.type) {
    case CHANGE.inheritCut:
      return `承継を切断した（承継元: ${c.from.fromTitle ?? '不明'}（ID ${c.from.fromSiteId}）→ 独自設定）`;
    case CHANGE.inheritRestored:
      return `承継を復活した（独自設定 → 承継元: ${c.to.fromTitle ?? '不明'}（ID ${c.to.fromSiteId}））`;
    case CHANGE.inheritRetargeted:
      return `承継元を付け替えた（ID ${c.from.fromSiteId} → ID ${c.to.fromSiteId}）`;
    case CHANGE.inheritBroken:
      return `承継元が見つからなくなった（承継元 ID ${c.to.fromSiteId}）`;
    case CHANGE.inheritOther:
      return `承継の状態が変わった（${c.from.state} → ${c.to.state}）`;
    case CHANGE.permissionAdded:
      return `${who(c)}に権限を追加した（${names(c.gained) || '種類なし'}）`;
    case CHANGE.permissionRemoved:
      return `${who(c)}の権限を削除した（${names(c.lost) || '種類なし'}）`;
    case CHANGE.permissionChanged:
      return `${who(c)}の権限が変わった${c.gained.length ? `（増: ${names(c.gained)}）` : ''}${c.lost.length ? `（減: ${names(c.lost)}）` : ''}`;
    case CHANGE.renamed:
      return `サイト名を変更した（${c.from} → ${c.to}）`;
    case CHANGE.moved:
      return `親を変更した（ID ${c.from.siteId} → ID ${c.to.siteId}）`;
    case CHANGE.typeChanged:
      return `種別を変更した（${c.from} → ${c.to}）`;
    default:
      return c.type;
  }
}

/**
 * ツリー上のレイヤー（画面側のレイヤー `diff`）の結果。サーバーのレイヤーの結果（LayerResult）と同じ形で、そのまま既存の合成・描画に乗る。
 * ツリーは現在の状態なので、印を付けるのは「ツリーにあるサイト」だけ。変更のないサイトは薄くする。
 * @param {ReturnType<typeof diffSnapshots>} diff
 * @param {Iterable<number>} treeSiteIds 現在のツリーにあるサイト ID
 */
export function diffLayerResult(diff, treeSiteIds) {
  const nodes = {};
  const details = {};
  const inTree = new Set(treeSiteIds);
  for (const id of inTree) {
    const entry = diff.bySite.get(id);
    if (!entry) {
      nodes[id] = { dim: true };
      continue;
    }
    nodes[id] = entry.added ? addedMark() : changedMark(entry);
    details[id] = [detailSection(entry)];
  }
  const hidden = [...diff.bySite.keys()].filter((id) => !inTree.has(id)).length;
  const notes = [];
  if (diff.removed.length > 0) {
    notes.push(`削除されたサイト ${diff.removed.length} 件はツリーにない。「スナップショット」ビューの一覧で見る`);
  }
  if (hidden > 0) {
    notes.push(`現在のツリーにない変更のサイト ${hidden} 件は、一覧のみで見る`);
  }
  return { layerId: 'diff', nodes, details, groups: [], notes };
}

function addedMark() {
  return { subLabel: '追加されたサイト', corner: { state: 'ok', icon: 'check', label: '追加されたサイト' } };
}

function changedMark(entry) {
  const types = new Set(entry.changes.map((c) => c.type));
  const gained = entry.changes.reduce((n, c) => n + (c.gained?.length ?? 0), 0);
  const lost = entry.changes.reduce((n, c) => n + (c.lost?.length ?? 0), 0);
  const parts = [];
  if (types.has(CHANGE.inheritCut)) {
    parts.push('承継を切断');
  }
  if (types.has(CHANGE.inheritRestored)) {
    parts.push('承継を復活');
  }
  if (types.has(CHANGE.inheritRetargeted) || types.has(CHANGE.inheritBroken) || types.has(CHANGE.inheritOther)) {
    parts.push('承継を変更');
  }
  if (gained > 0 || lost > 0) {
    parts.push(`権限 ${gained > 0 ? `増${gained}` : ''}${gained > 0 && lost > 0 ? '・' : ''}${lost > 0 ? `減${lost}` : ''}`);
  }
  if (types.has(CHANGE.renamed) || types.has(CHANGE.moved) || types.has(CHANGE.typeChanged)) {
    parts.push('名前・親・種別');
  }
  const label = parts.join('・');
  // 丸印は、いちばん重い変更 1 つ（切断 > 復活 > 付け替え > 権限 > その他）。文言はサブ行と詳細欄にも出す（色だけに頼らない）
  let corner;
  if (types.has(CHANGE.inheritCut)) {
    corner = { state: 'deny', icon: 'content_cut', label: '承継を切断した' };
  } else if (types.has(CHANGE.inheritRestored)) {
    corner = { state: 'ok', icon: 'link', label: '承継を復活した' };
  } else if (types.has(CHANGE.inheritRetargeted) || types.has(CHANGE.inheritBroken) || types.has(CHANGE.inheritOther)) {
    corner = { state: 'warn', icon: 'link_off', label: '承継を変更した' };
  } else if (gained > 0 || lost > 0) {
    corner = { state: 'warn', icon: 'key', label: '権限が変わった' };
  } else {
    corner = { state: 'unknown', icon: 'info', label: '名前・親・種別が変わった' };
  }
  return { subLabel: label, corner };
}

function detailSection(entry) {
  if (entry.added) {
    return { title: '差分', items: [{ label: '追加されたサイト', value: '基準にはなく、比較先にある', icon: 'check' }] };
  }
  const items = entry.changes.map((c) => ({ label: CHANGE_LABEL[c.type], value: describeChange(c), icon: iconOf(c.type) }));
  return {
    title: '差分',
    items,
    note: entry.derived ? `権限の変更は、承継元（ID ${entry.derivedFromSiteId}）の変更に由来する` : undefined,
  };
}

function iconOf(type) {
  if (type === CHANGE.inheritCut) {
    return 'content_cut';
  }
  if (type === CHANGE.inheritRestored) {
    return 'link';
  }
  if (type.startsWith('inherit')) {
    return 'link_off';
  }
  return type.startsWith('permission') ? 'key' : 'info';
}
