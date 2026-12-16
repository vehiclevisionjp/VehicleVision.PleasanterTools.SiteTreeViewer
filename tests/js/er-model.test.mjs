import test from 'node:test';
import assert from 'node:assert/strict';
import { buildTree } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/tree-layout.mjs';
import { buildErModel, erFolderOptions, erScopeSuggestions, erSummaryText, lookupText, ER_LAZY_THRESHOLD } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/er-model.mjs';

const site = (siteId, parentId, title, referenceType = 'Results') => ({ siteId, parentId, title, referenceType });
const rel = (s, column, t, lookups = []) => ({ sourceSiteId: s, columnName: column, targetSiteId: t, origin: 'Links', lookups, lookupCount: lookups.length });

// 1 営業(2 受注(5) 顧客(6) 2 サブ(7 明細(8))) 3 経理(9 請求(10))
const tree = buildTree([
  site(1, 0, '営業', 'Sites'), site(5, 1, '受注'), site(6, 1, '顧客'), site(2, 1, 'サブ', 'Sites'), site(8, 2, '明細'),
  site(3, 0, '経理', 'Sites'), site(10, 3, '請求'), site(11, 3, '孤立'),
]);
const report = {
  relations: [
    rel(5, 'ClassA', 6, [{ from: 'Title', to: 'ClassB', type: 'Value', overwrite: true }]),
    rel(8, 'ClassA', 5),
    rel(8, 'ClassB', 999),
    rel(10, 'ClassA', 5),
    rel(5, 'ClassC', 5), // 自己参照
  ],
  broken: [{ sourceSiteId: 8, columnName: 'ClassB', targetSiteId: 999, reason: 'Deleted' }],
  unreadable: [],
};

test('すべて: サイトと線、自己参照、リンク切れの仮のサイト、多重度', () => {
  const m = buildErModel({ tree, report });
  assert.deepEqual(m.nodes.map((n) => n.key), ['5', '6', '8', '10', 'm999']);
  assert.equal(m.edges.length, 5);
  const self = m.edges.find((e) => e.column === 'ClassC');
  assert.equal(self.self, true);
  const broken = m.edges.find((e) => e.broken);
  assert.equal(broken.to, 'm999');
  assert.equal(broken.reason, 'Deleted');
  assert.deepEqual(broken.multiplicity, { source: 'N', target: '1' });
  const ghost = m.nodes.find((n) => n.key === 'm999');
  assert.equal(ghost.kind, 'missing');
  assert.equal(ghost.title, 'ゴミ箱のサイト');
  assert.equal(m.stats.broken, 1);
  assert.equal(m.stats.lookups, 1);
});

test('サイトの中の行: リンク列とルックアップで埋まる列', () => {
  const m = buildErModel({ tree, report });
  const order = m.nodes.find((n) => n.key === '5');
  assert.deepEqual(order.rows.map((r) => `${r.kind}:${r.column}`), ['link:ClassA', 'link:ClassC', 'lookup:ClassB']);
  const lookup = order.rows.find((r) => r.kind === 'lookup');
  assert.equal(lookup.from, 'Title');
  assert.equal(lookup.targetTitle, '顧客');
  assert.equal(order.inCount, 3); // 明細・請求・自己参照
  assert.equal(order.path, '営業 / 受注');
});

test('フォルダの範囲: 範囲外のリンク先は淡いサイト（external）。切ると出さない', () => {
  const m = buildErModel({ tree, report, scope: { kind: 'subtree', id: 2 } });
  assert.deepEqual(m.nodes.map((n) => `${n.key}:${n.kind}`), ['5:external', '8:table', 'm999:missing']);
  assert.equal(m.edges.length, 2);
  const off = buildErModel({ tree, report, scope: { kind: 'subtree', id: 2 }, includeExternal: false });
  assert.deepEqual(off.nodes.map((n) => n.key), ['8', 'm999']);
  assert.equal(off.edges.length, 1);
});

test('範囲の外から範囲の中へのリンクも、範囲外のサイトとして出す', () => {
  const m = buildErModel({ tree, report, scope: { kind: 'subtree', id: 1 } });
  assert.equal(m.nodes.find((n) => n.key === '10').kind, 'external');
  assert.equal(m.nodes.find((n) => n.key === '5').kind, 'table');
});

test('サイトの範囲: そのサイトと、直接つながる隣を範囲内として出す', () => {
  const m = buildErModel({ tree, report, scope: { kind: 'site', id: 5 } });
  assert.deepEqual(m.nodes.map((n) => `${n.key}:${n.kind}`), ['5:table', '6:table', '8:table', '10:table', 'm999:missing']);
  assert.equal(m.stats.external, 0);
});

test('リンクのないテーブルは、指定したときだけ出す', () => {
  assert.equal(buildErModel({ tree, report }).nodes.some((n) => n.key === '11'), false);
  const m = buildErModel({ tree, report, showIsolated: true });
  assert.equal(m.nodes.find((n) => n.key === '11').kind, 'table');
  assert.equal(m.stats.isolated, 1);
  const scoped = buildErModel({ tree, report, scope: { kind: 'subtree', id: 1 }, showIsolated: true });
  assert.equal(scoped.nodes.some((n) => n.key === '11'), false);
});

test('設定を読めないテーブルは、範囲内なら警告つきで出す', () => {
  const m = buildErModel({ tree, report: { ...report, unreadable: [{ siteId: 11, title: '孤立', reason: 'JSON を解釈できない' }] } });
  const n = m.nodes.find((x) => x.key === '11');
  assert.equal(n.unreadable, 'JSON を解釈できない');
  assert.equal(m.stats.unreadable, 1);
});

test('存在しない範囲・空のレポートは、空の図（例外にしない）', () => {
  assert.equal(buildErModel({ tree, report, scope: { kind: 'subtree', id: 12345 } }).boxCount, 0);
  const empty = buildErModel({ tree, report: { relations: [], broken: [], unreadable: [] } });
  assert.equal(empty.boxCount, 0);
  assert.equal(erSummaryText(empty.stats), 'テーブル 0 件・リンク 0 本');
});

test('存在しないサイトを出元とする線は無視する', () => {
  const m = buildErModel({ tree, report: { relations: [rel(777, 'ClassA', 5)], broken: [], unreadable: [] } });
  assert.equal(m.boxCount, 0);
});

test('フォルダの選択肢と、絞り込みの候補', () => {
  assert.deepEqual(erFolderOptions(tree).map((o) => `${o.depth}:${o.title}:${o.tables}`), ['0:営業:3', '1:サブ:1', '0:経理:2']);
  const sites = [site(1, 0, 'A', 'Sites')];
  const relations = [];
  for (let i = 0; i < 200; i += 1) {
    sites.push(site(100 + i, i < 120 ? 1 : 2, `t${i}`));
    relations.push(rel(100 + i, 'ClassA', 100 + ((i + 1) % 200)));
  }
  sites.push(site(2, 1, 'B', 'Sites'));
  const big = buildTree(sites);
  const s = erScopeSuggestions(big, { relations }, { threshold: ER_LAZY_THRESHOLD });
  assert.deepEqual(s.map((x) => [x.title, x.boxes]), [['B', 80]]);
  assert.ok(s.every((x) => x.boxes <= ER_LAZY_THRESHOLD));
});

test('要約とルックアップの表記', () => {
  const m = buildErModel({ tree, report });
  assert.match(erSummaryText(m.stats), /リンク切れ 1 本・ルックアップ 1 件/);
  assert.equal(lookupText({ from: 'Title', to: 'ClassB', type: 'Value' }), 'Title → ClassB');
  assert.equal(lookupText({ from: 'Title', to: 'ClassB', type: 'DisplayName' }), 'Title（表示名） → ClassB');
});
