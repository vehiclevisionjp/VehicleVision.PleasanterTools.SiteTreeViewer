import assert from 'node:assert/strict';
import { test } from 'node:test';
import { EXPOSURE_LAYER_ID, exposureLayer } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/exposure.mjs';
import { getLayerUi } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/layers.mjs';

test('サーバーと同じ ID で、レイヤーの画面側の定義が登録されている', () => {
  assert.equal(EXPOSURE_LAYER_ID, 'exposure');
  assert.deepEqual(getLayerUi('exposure').legend, exposureLayer.legend);
});

test('凡例は、権限の強さごとのアイコンと文言を持つ（色だけに頼らない）', () => {
  const icons = exposureLayer.legend.map((l) => l.icon);
  for (const icon of ['admin_panel_settings', 'edit', 'public', 'groups']) {
    assert.ok(icons.includes(icon), icon);
  }
  for (const item of exposureLayer.legend) {
    assert.ok(item.icon && item.text, '各項目にアイコンと文言がある');
  }
});

test('凡例の文言に、口語と「箱」を使わない', () => {
  for (const item of exposureLayer.legend) {
    assert.doesNotMatch(item.text, /箱|ですよ|だよ|ちゃう|じゃない/);
  }
});
