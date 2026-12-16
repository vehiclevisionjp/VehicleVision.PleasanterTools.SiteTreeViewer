// 点検の結果の書き出し。CSV と JSON の整形だけで、DOM にも通信にも触れない純粋な関数。
// 元のデータは GET /api/inspection の本文（{ items: [{ kind, name, findings: [...] }], summary }）。範囲の絞り込みは、サイト ID の一覧で行う。
// 形式の決め（文字コード・区切り・改行・数式の無害化・列）は _documents/書き出しの形式.md。CSV の規則は一覧（export-list.mjs）と同じ。
import { CSV_BOM, CSV_NEWLINE, CSV_DELIMITER, csvCell, stringifyJson } from './export-list.mjs';

export { CSV_BOM, stringifyJson };

export const SCHEMA = { name: 'sitetreeviewer.inspection', version: 1 };

/** 理由の符号ごとの文言（点検ビューと同じ。Core の InspectionReasons の値）。 */
export const REASON_LABEL = {
  Empty: '権限なし',
  Missing: '見つからない',
  Deleted: 'ゴミ箱にある',
  ParentCycle: '親子の輪',
  InheritCycle: '承継元の輪',
  Disabled: '無効',
  NoTarget: '対象なし',
  Unreadable: '設定を読めない',
};

/**
 * CSV の列。number は数値のまま、string は文字列として出す（数式の無害化の対象）。
 * @type {{header:string,get:(f:object)=>string|number|null}[]}
 */
export const CSV_COLUMNS = [
  { header: '項目', get: (f) => f.kindName },
  { header: '項目ID', get: (f) => f.kind },
  { header: 'サイトID', get: (f) => f.siteId },
  { header: 'サイト名', get: (f) => f.title },
  { header: '理由', get: (f) => REASON_LABEL[f.reason] ?? f.reason },
  { header: '理由の符号', get: (f) => f.reason },
  { header: '内容', get: (f) => f.detail },
  { header: '関連サイトID', get: (f) => f.relatedSiteId },
];

/**
 * 範囲のサイトの所見だけを、項目の順（項目の中は API の順）の平らな配列にする。項目を明示して写す（API に項目が増えても、書き出しへ漏れない）。
 * @param {{items:{kind:string,name:string,findings:object[]}[]}} report GET /api/inspection の本文
 * @param {Iterable<number>|null} siteIds 出すサイト（null なら全部）
 */
export function flattenFindings(report, siteIds) {
  const wanted = siteIds == null ? null : new Set(siteIds);
  const rows = [];
  for (const item of report.items ?? []) {
    for (const f of item.findings ?? []) {
      if (wanted != null && !wanted.has(f.siteId)) {
        continue;
      }
      rows.push({
        kind: item.kind,
        kindName: item.name,
        siteId: f.siteId,
        title: f.title ?? null,
        reason: f.reason,
        detail: f.detail,
        relatedSiteId: f.relatedSiteId ?? null,
      });
    }
  }
  return rows;
}

/** CSV の本文（BOM は含めない。保存するときに CSV_BOM を先頭へ付ける）。1 行 = 所見 1 件。所見が 0 件でもヘッダーは出す。 */
export function buildCsv(report, siteIds) {
  const lines = [CSV_COLUMNS.map((c) => csvCell(c.header)).join(CSV_DELIMITER)];
  for (const row of flattenFindings(report, siteIds)) {
    lines.push(CSV_COLUMNS.map((c) => csvCell(c.get(row))).join(CSV_DELIMITER));
  }
  return lines.join(CSV_NEWLINE) + CSV_NEWLINE;
}

/**
 * JSON の文書。
 * @param {{kind:string,label:string,rootSiteId?:number|null}} scope 範囲
 * @param {string} exportedAt ISO 8601（ローカルの時差つき）
 */
export function buildJson(report, siteIds, scope, exportedAt) {
  const findings = flattenFindings(report, siteIds);
  const count = siteIds == null ? null : new Set(siteIds).size;
  return {
    schema: { ...SCHEMA },
    exportedAt,
    scope: { kind: scope.kind, label: scope.label, rootSiteId: scope.rootSiteId ?? null, siteCount: count, findingCount: findings.length },
    findings,
  };
}
