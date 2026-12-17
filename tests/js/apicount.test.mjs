import assert from 'node:assert/strict';
import { test } from 'node:test';
import { API_COUNT_LAYER_ID, apiCountLayer } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/apicount.mjs';
import { getLayerUi } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/layers.mjs';

test('サーバーと同じ ID で、レイヤーの画面側の定義が登録されている', () => {
  assert.equal(API_COUNT_LAYER_ID, 'apicount');
  assert.deepEqual(getLayerUi('apicount').legend, apiCountLayer.legend);
});

test('凡例は、アイコンと文言を持ち、口語と「箱」を使わない', () => {
  for (const item of apiCountLayer.legend) {
    assert.ok(item.icon && item.text, '各項目にアイコンと文言がある');
    assert.doesNotMatch(item.text, /箱|ですよ|だよ|ちゃう|じゃない/);
  }
});
