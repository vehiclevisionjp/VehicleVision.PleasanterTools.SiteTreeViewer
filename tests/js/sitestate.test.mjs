import assert from 'node:assert/strict';
import { test } from 'node:test';
import { SITE_STATE_LAYER_ID, siteStateLayer } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/sitestate.mjs';
import { getLayerUi } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/layers.mjs';

test('サーバーと同じ ID で、レイヤーの画面側の定義が登録されている', () => {
  assert.equal(SITE_STATE_LAYER_ID, 'sitestate');
  assert.deepEqual(getLayerUi('sitestate').legend, siteStateLayer.legend);
});

test('凡例は、アイコンと文言を持ち、口語と「箱」を使わない', () => {
  for (const item of siteStateLayer.legend) {
    assert.ok(item.icon && item.text, '各項目にアイコンと文言がある');
    assert.doesNotMatch(item.text, /箱|ですよ|だよ|ちゃう|じゃない/);
  }
});
