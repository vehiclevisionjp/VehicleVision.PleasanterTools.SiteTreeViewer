import assert from 'node:assert/strict';
import { test } from 'node:test';
import { STAMP_LAYER_ID, stampLayer } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/stamp.mjs';
import { getLayerUi } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/layers.mjs';

test('サーバーと同じ ID で、レイヤーの画面側の定義が登録されている', () => {
  assert.equal(STAMP_LAYER_ID, 'stamp');
  assert.deepEqual(getLayerUi('stamp').legend, stampLayer.legend);
});

test('凡例は、アイコンと文言を持ち、口語と「箱」を使わない', () => {
  for (const item of stampLayer.legend) {
    assert.ok(item.icon && item.text, '各項目にアイコンと文言がある');
    assert.doesNotMatch(item.text, /箱|ですよ|だよ|ちゃう|じゃない/);
  }
});
