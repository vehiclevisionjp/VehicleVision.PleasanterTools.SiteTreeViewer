import test from 'node:test';
import assert from 'node:assert/strict';
import { layoutEr, boxHeight, cullEr, contentBounds, ER_BOX } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/er-layout.mjs';

const node = (id, rows = 0, kind = 'table') => ({ key: String(id), id, title: `t${id}`, kind, rows: Array.from({ length: rows }, (_, i) => ({ kind: 'link', column: `C${i}` })) });
const edge = (from, to, column = 'ClassA', extra = {}) => ({ key: `${from}:${column}:${to}`, from: String(from), to: String(to), column, lookups: [], broken: false, self: from === to, ...extra });
const overlap = (a, b) => a.x < b.x + b.w && a.x + a.w > b.x && a.y < b.y + b.h && a.y + a.h > b.y;

function check(model) {
  const l = layoutEr(model);
  for (let i = 0; i < l.nodes.length; i += 1) {
    for (let j = i + 1; j < l.nodes.length; j += 1) {
      assert.equal(overlap(l.nodes[i], l.nodes[j]), false, `${l.nodes[i].key} と ${l.nodes[j].key} が重なる`);
    }
  }
  for (const p of l.nodes) {
    assert.ok(Number.isFinite(p.x) && Number.isFinite(p.y) && p.x >= 0 && p.y >= 0);
  }
  return l;
}

test('サイトの高さ: 行が増えると高くなり、上限を超えると「ほか」の 1 行', () => {
  assert.ok(boxHeight(node(1, 3)) > boxHeight(node(1, 0)));
  assert.equal(boxHeight(node(1, 20)), boxHeight(node(1, ER_BOX.maxRows + 1)));
  assert.equal(boxHeight(node(1, 20)) - boxHeight(node(1, ER_BOX.maxRows)), ER_BOX.rowH);
});

test('線の向き（リンクを持つ側 → リンク先）が、左から右へ層になる', () => {
  const l = check({ nodes: [node(1), node(2), node(3)], edges: [edge(1, 2), edge(2, 3)] });
  const r = (k) => l.index.get(k).rank;
  assert.deepEqual([r('1'), r('2'), r('3')], [0, 1, 2]);
  assert.ok(l.index.get('1').x < l.index.get('2').x && l.index.get('2').x < l.index.get('3').x);
});

test('多対一: 2 つの明細が 1 つのマスターを指す。同じ層に重ならず並ぶ', () => {
  const l = check({ nodes: [node(1), node(2), node(3)], edges: [edge(1, 3), edge(2, 3)] });
  assert.equal(l.index.get('1').rank, l.index.get('2').rank);
  assert.equal(l.index.get('3').rank, 1);
});

test('相互参照・循環・自己参照でも止まらず、重ならない', () => {
  const l = check({
    nodes: [node(1), node(2), node(3)],
    edges: [edge(1, 2), edge(2, 1, 'ClassB'), edge(2, 3), edge(3, 1), edge(3, 3, 'ClassC', { self: true })],
  });
  assert.equal(l.edges.length, 5);
  for (const e of l.edges) {
    assert.match(e.path, /^M[-\d.]+ [-\d.]+C/);
  }
  const self = l.edges.find((e) => e.self);
  assert.ok(self.start.x === self.end.x && self.mid.x > self.start.x);
});

test('同じ入力なら同じ配置（決定的）', () => {
  const m = { nodes: [1, 2, 3, 4, 5].map((i) => node(i, i)), edges: [edge(1, 3), edge(2, 3), edge(3, 4), edge(5, 4), edge(1, 5)] };
  assert.deepEqual(JSON.stringify(layoutEr(m).nodes.map((p) => [p.key, p.x, p.y])), JSON.stringify(layoutEr(m).nodes.map((p) => [p.key, p.x, p.y])));
});

test('つながりのないサイトは、行を折り返して敷き詰める（縦一列にならない）', () => {
  const nodes = Array.from({ length: 40 }, (_, i) => node(i + 1, 2));
  const l = check({ nodes, edges: [] });
  assert.ok(l.width > ER_BOX.w * 3);
  assert.ok(l.height < 40 * boxHeight(nodes[0]));
});

test('同じサイトどうしを結ぶ複数の線は、別々の位置に結び、注記は重ならない', () => {
  const l = check({ nodes: [node(1), node(2)], edges: [edge(1, 2, 'ClassA'), edge(1, 2, 'ClassB'), edge(1, 2, 'ClassC')] });
  assert.equal(new Set(l.edges.map((e) => e.start.y)).size, 3);
  const boxes = l.edges.map((e) => e.label.box);
  for (let i = 0; i < boxes.length; i += 1) {
    for (let j = i + 1; j < boxes.length; j += 1) {
      const a = boxes[i];
      const b = boxes[j];
      assert.equal(a.x1 < b.x2 && a.x2 > b.x1 && a.y1 < b.y2 && a.y2 > b.y1, false);
    }
  }
});

test('注記の 2 行目: ルックアップ・リンク切れ', () => {
  const l = layoutEr({
    nodes: [node(1), node(2, 0, 'missing')],
    edges: [edge(1, 2, 'ClassA', { lookups: [{ from: 'Title', to: 'ClassB', type: 'Value' }, { from: 'X', to: 'Y', type: 'Value' }] }), edge(1, 2, 'ClassB', { broken: true, reason: 'Deleted' })],
  });
  assert.equal(l.edges[0].label.second, 'Title → ClassB ほか 1');
  assert.equal(l.edges[1].label.second, 'リンク切れ（ゴミ箱にある）');
});

test('遅延描画: 表示範囲と交わるサイト・線だけ', () => {
  const nodes = Array.from({ length: 30 }, (_, i) => node(i + 1));
  const edges = nodes.slice(1).map((n, i) => edge(i + 1, n.id));
  const l = layoutEr({ nodes, edges });
  const all = cullEr(l, { x: -10000, y: -10000, w: 40000, h: 40000 });
  assert.equal(all.nodes.length, 30);
  const some = cullEr(l, { x: 0, y: 0, w: 300, h: 300 });
  assert.ok(some.nodes.length < 30 && some.nodes.length > 0);
  assert.ok(some.edges.length < 29);
  const b = contentBounds(l);
  assert.ok(b.width >= l.width && b.height >= l.height);
});

test('1000 個のサイトでも、短い時間で配置できる', () => {
  const nodes = Array.from({ length: 1000 }, (_, i) => node(i + 1, 2));
  const edges = [];
  for (let i = 1; i < 1000; i += 1) {
    edges.push(edge(i + 1, Math.max(1, Math.floor(i / 3)), 'ClassA'));
  }
  const t = Date.now();
  const l = layoutEr({ nodes, edges: edges.filter((e) => e.from !== e.to) });
  assert.equal(l.nodes.length, 1000);
  assert.ok(Date.now() - t < 5000, `${Date.now() - t} ms`);
});
