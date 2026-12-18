import test from 'node:test';
import assert from 'node:assert/strict';
import { buildTree, defaultCollapsed, layoutTree, cullNodes, findMatches, expandAncestors, fitTransform, edgeGeometry, ROOT_ID } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/tree-layout.mjs';

const site = (siteId, parentId, title = `s${siteId}`, referenceType = 'Sites') => ({ siteId, parentId, title, referenceType });
const opt = { nodeW: 100, nodeH: 40, gapX: 20, gapY: 30 };

// 1(2(4,5),3)
const sample = [site(1, 0), site(2, 1), site(3, 1), site(4, 2), site(5, 2)];

test('木を組み立て、最上位はサイトトップの直下へ置く', () => {
  const tree = buildTree(sample);
  assert.equal(tree.root.id, ROOT_ID);
  assert.deepEqual(tree.root.children.map((c) => c.id), [1]);
  assert.equal(tree.nodes.get(4).depth, 3);
  assert.equal(tree.nodes.get(4).parentNode.id, 2);
});

test('親が存在しないサイトと、親子が輪になっているサイトは、サイトトップの直下に orphan として置く', () => {
  const tree = buildTree([site(1, 0), site(2, 99), site(3, 4), site(4, 3)]);
  const top = tree.root.children.map((c) => c.id).sort();
  assert.ok(top.includes(1) && top.includes(2));
  assert.equal(tree.nodes.get(2).orphan, true);
  assert.ok(tree.nodes.get(3).depth >= 1 && tree.nodes.get(4).depth >= 1);
  assert.equal(tree.nodes.get(1).orphan, false);
  // 輪の 2 つは、どちらも根からたどれる
  let n = tree.nodes.get(4);
  let guard = 0;
  while (n.parentNode && guard++ < 10) {
    n = n.parentNode;
  }
  assert.equal(n.id, ROOT_ID);
});

test('葉を等間隔に並べ、親は子の中央に置く', () => {
  const tree = buildTree(sample);
  const l = layoutTree(tree, new Set(), opt);
  const x = (id) => l.index.get(id).x;
  // 葉は 4, 5, 3 の順に 0, 120, 240
  assert.equal(x(4), 0);
  assert.equal(x(5), 120);
  assert.equal(x(3), 240);
  assert.equal(x(2), 60);
  assert.equal(x(1), (60 + 240) / 2);
  assert.equal(x(ROOT_ID), x(1));
  assert.equal(l.index.get(4).y, 3 * (40 + 30));
  assert.equal(l.width, 3 * 120 - 20);
});

test('閉じたノードの子孫は配置せず、隠れた子の数を持つ', () => {
  const tree = buildTree(sample);
  const l = layoutTree(tree, new Set([2]), opt);
  assert.equal(l.index.has(4), false);
  assert.equal(l.index.get(2).hiddenChildren, 2);
  assert.equal(l.index.get(2).x, 0);
  assert.equal(l.edges.length, l.nodes.length - 1);
});

test('左から右へ配置し、カードの大きさと兄弟の順序を保つ', () => {
  const layout = layoutTree(buildTree(sample), new Set(), { ...opt, direction: 'right' });
  const root = layout.index.get(ROOT_ID);
  const child = layout.index.get(1);
  assert.deepEqual([root.x, child.x, root.w, root.h], [0, 130, 100, 40]);
  assert.deepEqual([4, 5, 3].map((id) => layout.index.get(id).y), [0, 60, 120]);
  assert.equal(root.y, child.y);
  const edge = layout.edges.find(({ from }) => from === ROOT_ID);
  assert.deepEqual([edge.x1, edge.y1, edge.x2, edge.y2], [100, root.y + 20, 122, child.y + 20]);
});

test('カードの移動を接続線と表示範囲に反映する', () => {
  const positions = new Map([[2, { x: -120, y: 0 }]]);
  const tree = buildTree(sample);
  const automatic = layoutTree(tree, new Set(), opt);
  const layout = layoutTree(tree, new Set(), { ...opt, positions });
  const card = layout.index.get(2);
  assert.deepEqual([card.x, card.y], [-120, 0]);
  assert.deepEqual(layout.index.get(1), automatic.index.get(1));
  assert.equal(card.node.parentNode.id, 1);
  assert.equal(layout.left, card.x);
  const edge = layout.edges.find(({ to }) => to === 2);
  assert.equal(edge.y2, card.y + card.h + 8);
  const transform = fitTransform(layout, { w: 1000, h: 600 }, 24);
  assert.ok(card.x * transform.k + transform.x >= 24);
  const collapsed = layoutTree(tree, new Set([2]), { ...opt, positions });
  assert.deepEqual([collapsed.index.get(2).x, collapsed.index.get(2).y], [card.x, card.y]);
});

test('既定は深さ 2 まで開く', () => {
  const tree = buildTree(sample);
  const collapsed = defaultCollapsed(tree, 2);
  assert.deepEqual([...collapsed], [2]);
});

test('枝は親の下辺中央から子の上辺中央へ（矢印の分だけ手前）', () => {
  const a = { x: 0, y: 0, w: 100, h: 40 };
  const b = { x: 200, y: 70, w: 100, h: 40 };
  const g = edgeGeometry(a, b, 8);
  assert.equal(g.x1, 50);
  assert.equal(g.y1, 40);
  assert.equal(g.x2, 250);
  assert.equal(g.y2, 62);
  assert.match(g.path, /^M50 40C/);
});

test('表示範囲と交わるノードだけを返す', () => {
  const placed = [{ x: 0, y: 0, w: 10, h: 10 }, { x: 500, y: 0, w: 10, h: 10 }, { x: 0, y: 500, w: 10, h: 10 }];
  assert.equal(cullNodes(placed, { x: 0, y: 0, w: 100, h: 100 }).length, 1);
  assert.equal(cullNodes(placed, { x: 0, y: 0, w: 100, h: 100 }, 600).length, 3);
});

test('検索は全角・半角・大文字小文字を同一視し、ID にも一致する', () => {
  const tree = buildTree([site(1, 0, '営業部門'), site(2, 1, 'Order１'), site(3, 1, 'メモ')]);
  assert.deepEqual(findMatches(tree, 'order1'), [2]);
  assert.deepEqual(findMatches(tree, '営業'), [1]);
  assert.deepEqual(findMatches(tree, '3'), [3]);
  assert.deepEqual(findMatches(tree, ''), []);
  assert.deepEqual(findMatches(tree, 'サイトトップ'), []);
});

test('検索で見つけたノードの祖先を開く', () => {
  const tree = buildTree(sample);
  const next = expandAncestors(tree, new Set([1, 2]), [4]);
  assert.equal(next.has(2), false);
  assert.equal(next.has(1), false);
});

test('全体が収まる拡大率（拡大はしない）', () => {
  const t = fitTransform({ width: 2000, height: 400 }, { w: 1000, h: 600 }, 0, 0.1);
  assert.equal(t.k, 0.5);
  const floored = fitTransform({ width: 20000, height: 400 }, { w: 1000, h: 600 }, 0, 0.55);
  assert.equal(floored.k, 0.55);
  assert.ok(floored.x < 0);
  const small = fitTransform({ width: 100, height: 100 }, { w: 1000, h: 600 }, 0);
  assert.equal(small.k, 1);
});
