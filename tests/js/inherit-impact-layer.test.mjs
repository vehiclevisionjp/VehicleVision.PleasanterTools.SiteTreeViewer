import assert from 'node:assert/strict';
import { test } from 'node:test';
import { getLayerUi } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/layers.mjs';
import { inheritImpactLegend } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/inherit-impact-layer.mjs';

test('承継の影響範囲の凡例が登録され、アイコンと文言を持つ', () => {
  const ui = getLayerUi('inheritimpact');
  assert.equal(ui.legend, inheritImpactLegend);
  assert.ok(ui.legend.length >= 2);
  for (const item of ui.legend) {
    assert.ok(item.icon);
    assert.ok(item.text);
  }
});

test('凡例は、削除不可を、アイコンと文言で示す（色だけに頼らない）', () => {
  const block = getLayerUi('inheritimpact').legend.find((l) => l.icon === 'block');
  assert.match(block.text, /削除不可/);
});
