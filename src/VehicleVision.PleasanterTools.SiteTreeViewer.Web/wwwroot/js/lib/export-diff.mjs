// 差分（スナップショット同士の比較）の書き出し。CSV と JSON の整形だけで、DOM にも通信にも触れない純粋な関数。
// 文字コード・区切り・改行・引用・数式の無害化は一覧の CSV と同じ規則（_documents/書き出しの形式.md）。

import { CSV_BOM, CSV_DELIMITER, CSV_NEWLINE, csvCell, stringifyJson } from './export-list.mjs';
import { CHANGE_LABEL, bitLabel, describeChange } from './snapshot-diff.mjs';

export { CSV_BOM, stringifyJson };

export const DIFF_SCHEMA = { name: 'sitetreeviewer.snapshotdiff', version: 1 };

/** 行の区分。 */
const ROW_LABEL = { added: '追加', removed: '削除', changed: '変更' };

const COLUMNS = [
  { header: '区分', get: (r) => ROW_LABEL[r.row] },
  { header: 'サイトID', get: (r) => r.site.siteId },
  { header: 'サイト名', get: (r) => r.site.title },
  { header: 'パス', get: (r) => r.site.path.join(' / ') },
  { header: '変更の種類', get: (r) => (r.change ? CHANGE_LABEL[r.change.type] : '') },
  { header: '変更の種類ID', get: (r) => r.change?.type ?? '' },
  { header: '内容', get: (r) => (r.change ? describeChange(r.change) : '') },
  { header: '権限の相手', get: (r) => r.change?.principalType ?? '' },
  { header: '相手ID', get: (r) => r.change?.principalId ?? null },
  { header: '相手の名前', get: (r) => r.change?.principalName ?? '' },
  { header: '増えた権限', get: (r) => (r.change?.gained ?? []).map(bitLabel).join('・') },
  { header: '減った権限', get: (r) => (r.change?.lost ?? []).map(bitLabel).join('・') },
  { header: '承継元の変更に由来', get: (r) => (r.derived ? '○' : '') },
];

/** 差分を、1 行 1 件（追加・削除は 1 サイト 1 行、変更は 1 変更 1 行）に開く。並びは 追加 → 削除 → 変更。 */
export function diffRows(diff) {
  const rows = [];
  for (const s of diff.added) {
    rows.push({ row: 'added', site: s, change: null, derived: false });
  }
  for (const s of diff.removed) {
    rows.push({ row: 'removed', site: s, change: null, derived: false });
  }
  for (const c of diff.changed) {
    for (const change of c.changes) {
      rows.push({ row: 'changed', site: c, change, derived: c.derived && change.type.startsWith('permission') });
    }
  }
  return rows;
}

/** CSV の本文（BOM は含めない。保存するときに CSV_BOM を先頭へ付ける）。差分が 0 件でもヘッダーは出す。 */
export function buildDiffCsv(diff) {
  const lines = [COLUMNS.map((c) => csvCell(c.header)).join(CSV_DELIMITER)];
  for (const row of diffRows(diff)) {
    lines.push(COLUMNS.map((c) => csvCell(c.get(row))).join(CSV_DELIMITER));
  }
  return lines.join(CSV_NEWLINE) + CSV_NEWLINE;
}

const meta = (snapshot, label) => ({ label, exportedAt: snapshot.exportedAt, tenantId: snapshot.tenantId ?? null, siteCount: snapshot.sites.length });
const brief = (s) => ({ siteId: s.siteId, title: s.title, siteType: s.siteType, path: [...s.path] });

function changeToJson(c) {
  const out = { type: c.type };
  if (c.principalType) {
    Object.assign(out, { principalType: c.principalType, principalId: c.principalId, principalName: c.principalName, loginId: c.loginId ?? null, gained: [...c.gained], lost: [...c.lost] });
  } else if ('from' in c) {
    Object.assign(out, { from: c.from, to: c.to });
  }
  out.description = describeChange(c);
  return out;
}

/**
 * JSON の文書。項目を明示して写す。
 * @param {object} diff diffSnapshots の結果
 * @param {{before:object,after:object,beforeLabel:string,afterLabel:string}} sources
 * @param {string} exportedAt ISO 8601（ローカルの時差つき）
 */
export function buildDiffJson(diff, sources, exportedAt) {
  return {
    schema: { ...DIFF_SCHEMA },
    exportedAt,
    before: meta(sources.before, sources.beforeLabel),
    after: meta(sources.after, sources.afterLabel),
    summary: { ...diff.summary },
    added: diff.added.map(brief),
    removed: diff.removed.map(brief),
    changed: diff.changed.map((c) => ({ ...brief(c), derivedFromInheritanceSource: c.derived, changes: c.changes.map(changeToJson) })),
  };
}
