// 一覧（サイトごとの承継元・権限の中身）の書き出し。CSV と JSON の整形だけで、DOM にも通信にも触れない純粋な関数。
// 元のデータは GET /api/export/sites の本文（{ sites: [...] }）。範囲の絞り込みは、サイト ID の一覧で行う。
// 形式の決め（文字コード・区切り・改行・数式の無害化・列）は _documents/書き出しの形式.md。

// 版 2: 先頭に tenantId（書き出したときのテナント。絞っていなければ null）を足した。スナップショット（Issue #10）が、読み込み時にテナントを照らすため。版 1 のファイルも読める
export const SCHEMA = { name: 'sitetreeviewer.sites', version: 2 };

/** UTF-8 の BOM。Excel が文字コードを UTF-8 と判定して、日本語が文字化けしないようにする。 */
export const CSV_BOM = '﻿';
export const CSV_NEWLINE = '\r\n';
export const CSV_DELIMITER = ',';

// 承継元・親が、ゴミ箱にある（trash。ゴミ箱から戻せる）のと、見つからない（missing。物理的に削除済み、または存在しない）のを区別する
export const INHERITANCE_LABEL = { own: '独自設定', inherited: '承継', trash: '承継元がゴミ箱にある', missing: '承継元が見つからない' };
export const RELATION_LABEL = {
  top: '最上位',
  parentTrash: '親がゴミ箱にある',
  parentMissing: '親が見つからない',
  cut: '親の承継を切っている',
  kept: '親の承継を続けている',
  elsewhere: '親とは別のサイトから承継',
  holderTrash: '承継元がゴミ箱にある',
  unknown: '承継元が見つからない',
};
export const PRINCIPAL_LABEL = { all: '全ユーザー', dept: '組織', group: 'グループ', user: 'ユーザー' };
export const STATUS_LABEL = { active: '有効', disabled: '無効', unknown: '不明' };
/** 権限種別のビット（Core の PermissionBits と同じ。キーは JSON の permissions の値）。 */
export const PERMISSION_COLUMNS = [
  { key: 'Read', header: '読み取り' },
  { key: 'Create', header: '作成' },
  { key: 'Update', header: '更新' },
  { key: 'Delete', header: '削除' },
  { key: 'SendMail', header: 'メール送信' },
  { key: 'Export', header: 'エクスポート' },
  { key: 'Import', header: 'インポート' },
  { key: 'ManageSite', header: 'サイト管理' },
  { key: 'ManagePermission', header: '権限管理' },
];
const MARK = '○';

/**
 * CSV の列。値が number のセルは数値として（そのまま）、string のセルは文字列として出す（数式の無害化の対象）。
 * @type {{header:string,get:(site:object,perm:object|null,typeLabel:(t:string)=>string)=>string|number|null}[]}
 */
export const CSV_COLUMNS = [
  { header: 'サイトID', get: (s) => s.siteId },
  { header: 'サイト名', get: (s) => s.title },
  { header: '種別', get: (s, p, typeLabel) => typeLabel(s.siteType) },
  { header: 'パス', get: (s) => s.path.join(' / ') },
  { header: '階層', get: (s) => s.depth },
  { header: '親サイトID', get: (s) => s.parentSiteId },
  { header: '承継状態', get: (s) => INHERITANCE_LABEL[s.inheritanceState] ?? s.inheritanceState },
  { header: '承継元サイトID', get: (s) => s.inheritFromSiteId },
  { header: '承継元サイト名', get: (s) => s.inheritFromTitle ?? '' },
  { header: '親との関係', get: (s) => RELATION_LABEL[s.parentRelation] ?? s.parentRelation },
  { header: '権限の相手', get: (s, p) => (p ? PRINCIPAL_LABEL[p.principalType] ?? p.principalType : '') },
  { header: '相手ID', get: (s, p) => (p ? p.principalId : null) },
  { header: '相手の名前', get: (s, p) => (p ? p.principalName : '') },
  { header: 'ログインID', get: (s, p) => p?.loginId ?? '' },
  { header: '相手の状態', get: (s, p) => (p ? STATUS_LABEL[p.status] ?? p.status : '') },
  { header: '権限種別値', get: (s, p) => (p ? p.permissionType : null) },
  { header: '権限パターン', get: (s, p) => p?.pattern ?? '' },
  ...PERMISSION_COLUMNS.map((c) => ({ header: c.header, get: (s, p) => (p?.permissions.includes(c.key) ? MARK : '') })),
];

// 数式として解釈される先頭の文字（= + - @、タブ、CR と、その全角）。空白だけを挟んでいても同じ
const FORMULA_START = /^[\s\u0000-\u001f]*[=+\-@\t\r＝＋－＠]/u;

/** 数式として解釈される文字で始まる文字列には、先頭に ' を足して、ただの文字列にする（CSV インジェクションの対策）。 */
export function neutralizeFormula(text) {
  return FORMULA_START.test(text) ? `'${text}` : text;
}

/** 1 つのセルを CSV の文字列にする（number はそのまま・null は空・string は無害化して、必要なときだけ " で囲む）。 */
export function csvCell(value) {
  if (value == null) {
    return '';
  }
  if (typeof value === 'number') {
    return Number.isFinite(value) ? String(value) : '';
  }
  const text = neutralizeFormula(String(value));
  return /[",\r\n]|^\s|\s$/.test(text) ? `"${text.replaceAll('"', '""')}"` : text;
}

function pick(data, siteIds) {
  const wanted = siteIds == null ? null : new Set(siteIds);
  return data.sites.filter((s) => wanted == null || wanted.has(s.siteId));
}

/**
 * CSV の本文（BOM は含めない。保存するときに CSV_BOM を先頭へ付ける）。1 行 = サイト × 権限の行（権限の行が無いサイトも 1 行）。
 * @param {{sites:object[]}} data GET /api/export/sites の本文
 * @param {Iterable<number>|null} siteIds 出すサイト（null なら全部）
 * @param {(type:string)=>string} typeLabel サイトの種別の名前
 */
export function buildCsv(data, siteIds, typeLabel = (t) => t) {
  const lines = [CSV_COLUMNS.map((c) => csvCell(c.header)).join(CSV_DELIMITER)];
  for (const site of pick(data, siteIds)) {
    const perms = site.permissions.length > 0 ? site.permissions : [null];
    for (const perm of perms) {
      lines.push(CSV_COLUMNS.map((c) => csvCell(c.get(site, perm, typeLabel))).join(CSV_DELIMITER));
    }
  }
  return lines.join(CSV_NEWLINE) + CSV_NEWLINE;
}

/** JSON の 1 サイト。項目を明示して写す（将来 API に項目が増えても、書き出しへ漏れない）。 */
export function siteToJson(site) {
  return {
    siteId: site.siteId,
    title: site.title,
    siteType: site.siteType,
    path: [...site.path],
    depth: site.depth,
    parentSiteId: site.parentSiteId,
    parentTitle: site.parentTitle ?? null,
    parentRelation: site.parentRelation,
    inheritance: {
      state: site.inheritanceState,
      fromSiteId: site.inheritFromSiteId,
      fromTitle: site.inheritFromTitle ?? null,
    },
    permissions: site.permissions.map((p) => ({
      principalType: p.principalType,
      principalId: p.principalId,
      principalName: p.principalName,
      loginId: p.loginId ?? null,
      status: p.status,
      permissionType: p.permissionType,
      permissions: [...p.permissions],
      pattern: p.pattern ?? null,
    })),
  };
}

/**
 * JSON の文書。
 * @param {{kind:string,label:string,rootSiteId?:number|null}} scope 範囲
 * @param {string} exportedAt ISO 8601（ローカルの時差つき）
 * @param {number|null} [tenantId] 書き出したときのテナント ID（絞っていなければ null）
 */
export function buildJson(data, siteIds, scope, exportedAt, tenantId = null) {
  const sites = pick(data, siteIds).map(siteToJson);
  return {
    schema: { ...SCHEMA },
    exportedAt,
    tenantId: tenantId ?? null,
    scope: { kind: scope.kind, label: scope.label, rootSiteId: scope.rootSiteId ?? null, siteCount: sites.length },
    sites,
  };
}

/** JSON の本文（UTF-8・BOM なし・2 スペースのインデント・末尾に改行）。 */
export function stringifyJson(document) {
  return `${JSON.stringify(document, null, 2)}\n`;
}
