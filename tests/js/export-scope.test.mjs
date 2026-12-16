import test from 'node:test';
import assert from 'node:assert/strict';
import { buildTree, defaultCollapsed, findMatches, layoutTree } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/tree-layout.mjs';
import { resolveScope, visibleIds, scopeLabel } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/export-scope.mjs';

const site = (siteId, parentId, title = `s${siteId}`) => ({ siteId, parentId, title, referenceType: 'Sites' });
// 1(2(4(6),5),3) と 7
const tree = buildTree([site(1, 0), site(2, 1), site(3, 1), site(4, 2), site(5, 2), site(6, 4), site(7, 0, '経理')]);
const opt = { nodeW: 100, nodeH: 40, gapX: 20, gapY: 30 };

test('view: 閉じている所の下は含めない', () => {
  const collapsed = defaultCollapsed(tree, 2);
  const r = resolveScope(tree, collapsed, 'view', { selected: null, matches: [] });
  assert.deepEqual([...r.siteIds].sort((a, b) => a - b), [1, 2, 3, 7]);
  assert.equal(r.tree, tree);
  assert.equal(r.collapsed, collapsed);
  assert.deepEqual([...visibleIds(tree, new Set())].sort((a, b) => a - b), [1, 2, 3, 4, 5, 6, 7]);
});

test('all: すべて開いた全体（サイトトップを含めない）', () => {
  const r = resolveScope(tree, defaultCollapsed(tree, 1), 'all', { selected: null, matches: [] });
  assert.deepEqual([...r.siteIds].sort((a, b) => a - b), [1, 2, 3, 4, 5, 6, 7]);
  assert.equal(r.collapsed.size, 0);
});

test('subtree: 選んだサイトを根にして、その下だけを組み直す（元の木は変えない）', () => {
  const r = resolveScope(tree, new Set(), 'subtree', { selected: 2, matches: [] });
  assert.equal(r.available, true);
  assert.deepEqual([...r.siteIds].sort((a, b) => a - b), [2, 4, 5, 6]);
  assert.equal(r.tree.root.id, 2);
  assert.equal(r.tree.root.depth, 0);
  assert.equal(r.tree.root.virtual, false);
  assert.equal(r.tree.nodes.get(6).depth, 2);
  assert.equal(tree.nodes.get(2).depth, 2, '元の木の深さは変わらない');
  assert.equal(tree.nodes.get(2).children.length, 2);
  const layout = layoutTree(r.tree, r.collapsed, opt);
  assert.deepEqual(layout.nodes.map((p) => p.id).sort((a, b) => a - b), [2, 4, 5, 6]);
  assert.equal(layout.index.get(2).y, 0);
});

test('subtree: 選んでいない・サイトトップを選んだときは使えない', () => {
  assert.equal(resolveScope(tree, new Set(), 'subtree', { selected: null, matches: [] }).available, false);
  assert.equal(resolveScope(tree, new Set(), 'subtree', { selected: 0, matches: [] }).available, false);
  assert.equal(resolveScope(tree, new Set(), 'subtree', { selected: 999, matches: [] }).available, false);
});

test('filter: 一致したサイトと祖先を描き、祖先は薄く。一覧は一致だけ', () => {
  const matches = findMatches(tree, 's6');
  const r = resolveScope(tree, new Set(), 'filter', { selected: null, matches });
  assert.equal(r.available, true);
  assert.deepEqual(r.siteIds, [6]);
  assert.deepEqual([...r.dimIds].sort((a, b) => a - b), [1, 2, 4]);
  assert.equal(r.tree.root.virtual, true);
  assert.deepEqual([...r.tree.nodes.keys()].sort((a, b) => a - b), [0, 1, 2, 4, 6]);
  assert.equal(r.tree.nodes.get(1).children.length, 1, '一致に関わらない枝は落とす');
  assert.equal(tree.nodes.get(1).children.length, 2);
});

test('filter: 一致が 0 件なら使えない', () => {
  assert.equal(resolveScope(tree, new Set(), 'filter', { selected: null, matches: [] }).available, false);
});

test('不明な範囲は例外', () => {
  assert.throws(() => resolveScope(tree, new Set(), 'x', {}), /unknown scope/);
});

test('範囲の見出し', () => {
  assert.equal(scopeLabel('view', tree, {}), '表示中のツリー');
  assert.equal(scopeLabel('all', tree, {}), 'すべてのサイト');
  assert.equal(scopeLabel('subtree', tree, { selected: 7 }), '選択したサイトとその下: 経理（ID 7）');
  assert.equal(scopeLabel('filter', tree, { query: '経理' }), '絞り込みの結果: 経理');
});
