import assert from 'node:assert/strict';
import { test } from 'node:test';
import { AGGREGATE_LAYER_ID, aggregateLayer } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/aggregate.mjs';
import { getLayerUi } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/layers.mjs';

test('サーバーと同じ ID で、レイヤーの画面側の定義が登録されている', () => {
  assert.equal(AGGREGATE_LAYER_ID, 'aggregate');
  assert.deepEqual(getLayerUi('aggregate').legend, aggregateLayer.legend);
});

test('凡例は、アイコンと文言を持ち、口語と「箱」を使わない', () => {
  for (const item of aggregateLayer.legend) {
    assert.ok(item.icon && item.text, '各項目にアイコンと文言がある');
    assert.doesNotMatch(item.text, /(?<!ゴミ)箱|ですよ|だよ|ちゃう|じゃない/);
  }
});
