import test from 'node:test';
import assert from 'node:assert/strict';
import { buildCsv, buildJson, flattenFindings, stringifyJson, CSV_COLUMNS, CSV_BOM, SCHEMA, REASON_LABEL } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/export-inspection.mjs';
import { reasonView } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/inspection.mjs';

const finding = (over = {}) => ({ siteId: 3, title: '案件一覧', reason: 'Empty', detail: '権限の行が 1 件もない', relatedSiteId: null, ...over });
const report = {
  items: [
    { kind: 'noPermission', name: '誰にも権限がないサイト', shortName: '権限なし', icon: 'lock_open', description: '説明', findings: [finding(), finding({ siteId: 7, title: '=SUM(A1)' })] },
    { kind: 'inheritMissing', name: '承継元が存在しない', shortName: '承継元なし', icon: 'link_off', description: '説明', findings: [] },
    { kind: 'inheritCycle', name: '承継の循環', shortName: '循環', icon: 'sync_problem', description: '説明', findings: [finding({ siteId: 9, title: 'A, "B"', reason: 'ParentCycle', detail: '親子が輪になっている: A → B → A', relatedSiteId: 10 })] },
  ],
  summary: { sites: 12, links: 4, findings: 3 },
};

test('平らにする: 範囲のサイトの所見だけを、項目の順に出す', () => {
  assert.deepEqual(flattenFindings(report, [7, 9]).map((r) => r.siteId), [7, 9]);
  assert.deepEqual(flattenFindings(report, null).map((r) => r.siteId), [3, 7, 9]);
  assert.deepEqual(flattenFindings(report, []), []);
});

test('平らにする: 項目を明示して写す（API に項目が増えても漏れない）', () => {
  const extra = { items: [{ kind: 'k', name: 'n', findings: [{ ...finding(), connectionString: 'Host=x;Password=secret', token: 't' }] }] };
  const [row] = flattenFindings(extra, null);
  assert.deepEqual(Object.keys(row).sort(), ['detail', 'kind', 'kindName', 'reason', 'relatedSiteId', 'siteId', 'title']);
  assert.ok(!JSON.stringify(buildJson(extra, null, { kind: 'all', label: 'x' }, 'now')).includes('secret'));
});

test('CSV: ヘッダー・CRLF・末尾の改行・引用・数式の無害化・数値のまま', () => {
  const csv = buildCsv(report, null);
  const lines = csv.split('\r\n');
  assert.equal(lines.at(-1), '');
  assert.equal(lines[0], '項目,項目ID,サイトID,サイト名,理由,理由の符号,内容,関連サイトID');
  assert.equal(lines[1], '誰にも権限がないサイト,noPermission,3,案件一覧,権限なし,Empty,権限の行が 1 件もない,');
  assert.equal(lines[2].split(',')[3], "'=SUM(A1)");
  assert.equal(lines[3], '承継の循環,inheritCycle,9,"A, ""B""",親子の輪,ParentCycle,親子が輪になっている: A → B → A,10');
  assert.equal(lines.length, 5);
  assert.equal(csv.includes('\n') && !csv.replaceAll('\r\n', '').includes('\n'), true);
  assert.equal(CSV_BOM, '﻿');
});

test('CSV: 所見が 0 件でもヘッダーは出す', () => {
  assert.equal(buildCsv(report, []), `${CSV_COLUMNS.map((c) => c.header).join(',')}\r\n`);
});

test('CSV: 全角の記号・タブ・CR で始まる内容も無害化する', () => {
  const r = { items: [{ kind: 'k', name: '＝名', findings: [finding({ title: '＋a', detail: '\t=1' }), finding({ title: '－b', detail: '＠c' })] }] };
  const text = buildCsv(r, null);
  assert.ok(text.includes("'＝名"));
  assert.ok(text.includes("'＋a"));
  assert.ok(text.includes("'－b"));
  assert.ok(text.includes("\"'\t=1\"") || text.includes("'\t=1"));
  assert.ok(text.includes("'＠c"));
});

test('JSON: スキーマ・範囲・所見（null を省略しない）', () => {
  const doc = buildJson(report, [3, 9], { kind: 'filter', label: '絞り込みの結果: 案件' }, '2026-12-16T15:30:45+09:00');
  assert.deepEqual(doc.schema, { name: 'sitetreeviewer.inspection', version: 1 });
  assert.deepEqual(SCHEMA, doc.schema);
  assert.equal(doc.exportedAt, '2026-12-16T15:30:45+09:00');
  assert.deepEqual(doc.scope, { kind: 'filter', label: '絞り込みの結果: 案件', rootSiteId: null, siteCount: 2, findingCount: 2 });
  assert.deepEqual(doc.findings[0], { kind: 'noPermission', kindName: '誰にも権限がないサイト', siteId: 3, title: '案件一覧', reason: 'Empty', detail: '権限の行が 1 件もない', relatedSiteId: null });
  assert.equal(doc.findings[1].relatedSiteId, 10);
  assert.deepEqual(Object.keys(doc), ['schema', 'exportedAt', 'scope', 'findings']);
});

test('JSON: 本文は 2 スペース・BOM なし・末尾に改行・日本語はそのまま', () => {
  const text = stringifyJson(buildJson(report, null, { kind: 'all', label: 'すべてのサイト' }, 'x'));
  assert.ok(text.endsWith('}\n'));
  assert.ok(!text.startsWith('﻿'));
  assert.ok(text.includes('"label": "すべてのサイト"'));
  assert.ok(text.includes('誰にも権限がないサイト'));
});

test('理由の文言は、点検ビューと同じ（ずれたらテストで気づく）', () => {
  for (const [code, label] of Object.entries(REASON_LABEL)) {
    assert.equal(reasonView(code).label, label, code);
  }
});

test('範囲外のサイトの所見は含めない', () => {
  assert.equal(buildJson(report, [999], { kind: 'subtree', label: 'x', rootSiteId: 999 }, 'x').findings.length, 0);
});
