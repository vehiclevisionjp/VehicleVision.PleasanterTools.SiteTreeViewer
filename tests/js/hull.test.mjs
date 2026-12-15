import test from 'node:test';
import assert from 'node:assert/strict';
import { convexHull, rectCorners, roundedPolygonPath, hullPathForRects } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/hull.mjs';
import { fitText, estimateWidth } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/text-fit.mjs';
import { mergeMarks } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/layers.mjs';

const area = (poly) => Math.abs(poly.reduce((s, p, i) => s + (p.x * poly[(i + 1) % poly.length].y - poly[(i + 1) % poly.length].x * p.y), 0)) / 2;

test('凸包は内側の点と同一直線上の点を除く', () => {
  const hull = convexHull([{ x: 0, y: 0 }, { x: 10, y: 0 }, { x: 10, y: 10 }, { x: 0, y: 10 }, { x: 5, y: 5 }, { x: 5, y: 0 }]);
  assert.equal(hull.length, 4);
  assert.equal(area(hull), 100);
});

test('同じ点の重複は 1 つにまとめ、2 点以下ならそのまま返す', () => {
  assert.equal(convexHull([{ x: 1, y: 1 }, { x: 1, y: 1 }]).length, 1);
  assert.equal(convexHull([{ x: 0, y: 0 }, { x: 1, y: 1 }]).length, 2);
});

test('矩形の四隅を pad だけ広げる', () => {
  const c = rectCorners([{ x: 0, y: 0, w: 10, h: 10 }], 2);
  assert.deepEqual(c[0], { x: -2, y: -2 });
  assert.deepEqual(c[2], { x: 12, y: 12 });
});

test('離れた 2 枚のカードを囲む凸包は、両方を含む', () => {
  const rects = [{ x: 0, y: 0, w: 100, h: 40 }, { x: 300, y: 200, w: 100, h: 40 }];
  const hull = convexHull(rectCorners(rects, 10));
  for (const r of rects) {
    for (const p of [{ x: r.x, y: r.y }, { x: r.x + r.w, y: r.y + r.h }]) {
      // 凸包（反時計回り）の全辺の左側にある
      const inside = hull.every((a, i) => {
        const b = hull[(i + 1) % hull.length];
        return (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x) >= 0;
      });
      assert.ok(inside);
    }
  }
});

test('角丸の輪郭は M で始まり Z で閉じ、頂点の数だけ Q を持つ', () => {
  const d = hullPathForRects([{ x: 0, y: 0, w: 100, h: 40 }], 12, 16);
  assert.match(d, /^M/);
  assert.match(d, /Z$/);
  assert.equal((d.match(/Q/g) ?? []).length, 4);
  assert.equal(hullPathForRects([]), '');
  assert.equal(roundedPolygonPath([{ x: 0, y: 0 }, { x: 1, y: 1 }], 4), '');
});

test('文字列の切り詰め（全角は 1em）', () => {
  assert.equal(estimateWidth('あい', 10), 20);
  assert.equal(fitText('短い', 13, 200), '短い');
  const cut = fitText('とても長いサイトの名前がここに入ります', 13, 80);
  assert.ok(cut.endsWith('…'));
  assert.ok(estimateWidth(cut, 13) <= 80);
});

test('複数レイヤーの印は、有効にした順に重ね、同じ項目は後のものが上書きする', () => {
  const merged = mergeMarks([
    { subLabel: '独自設定', group: '1', branch: 'dotted' },
    { badge: { label: '権限 3', icon: 'key' } },
    { corner: { state: 'deny' }, dim: true },
    null,
  ]);
  assert.deepEqual(merged.subLabels, ['独自設定']);
  assert.equal(merged.group, '1');
  assert.equal(merged.branch, 'dotted');
  assert.equal(merged.badges.length, 1);
  assert.equal(merged.corner.state, 'deny');
  assert.equal(merged.dim, true);
});
