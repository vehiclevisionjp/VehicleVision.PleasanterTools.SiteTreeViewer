import assert from 'node:assert/strict';
import { test } from 'node:test';
import { VOLUME_LAYER_ID, volumeLayer } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/volume.mjs';
import { getLayerUi } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/layers.mjs';

test('サーバーと同じ ID で、レイヤーの画面側の定義が登録されている', () => {
  assert.equal(VOLUME_LAYER_ID, 'volume');
  assert.deepEqual(getLayerUi('volume').legend, volumeLayer.legend);
});

test('凡例は、アイコンと文言を持ち、色だけに頼らず記号を示し、口語と「箱」を使わない', () => {
  for (const item of volumeLayer.legend) {
    assert.ok(item.icon && item.text, '各項目にアイコンと文言がある');
    assert.doesNotMatch(item.text, /箱|ですよ|だよ|ちゃう|じゃない/);
  }
  const text = volumeLayer.legend.map((i) => i.text).join('');
  assert.match(text, /⌛/);
  assert.match(text, /▲/);
});
