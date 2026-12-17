import assert from 'node:assert/strict';
import { test } from 'node:test';
import { COLUMN_ACCESS_LAYER_ID, columnAccessLayer } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/columnaccess.mjs';
import { getLayerUi } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/layers.mjs';

test('サーバーと同じ ID で、レイヤーの画面側の定義が登録されている', () => {
  assert.equal(COLUMN_ACCESS_LAYER_ID, 'columnaccess');
  assert.deepEqual(getLayerUi('columnaccess').legend, columnAccessLayer.legend);
});

test('凡例は、アイコンと文言を持ち、口語と「箱」を使わない（色だけに頼らない）', () => {
  for (const item of columnAccessLayer.legend) {
    assert.ok(item.icon && item.text, '各項目にアイコンと文言がある');
    assert.doesNotMatch(item.text, /箱|ですよ|だよ|ちゃう|じゃない/);
  }
});
