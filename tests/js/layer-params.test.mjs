import test from 'node:test';
import assert from 'node:assert/strict';
import { isOptionalLayer, siteOptions } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/layer-params.mjs';
import { permissionDiffLegend } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/permission-diff-layer.mjs';
import { getLayerUi } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/layers.mjs';

test('引数がすべて任意のレイヤーだけが、選ばなくても読み込まれる', () => {
  assert.equal(isOptionalLayer({ parameters: [{ name: 'against', kind: 'site', required: false }] }), true);
  assert.equal(isOptionalLayer({ parameters: [{ name: 'userId', kind: 'user', required: true }] }), false);
  assert.equal(isOptionalLayer({ parameters: [{ name: 'userId', kind: 'user' }] }), false, 'required が無ければ必須');
  assert.equal(isOptionalLayer({ parameters: [] }), false);
  assert.equal(isOptionalLayer(undefined), false);
});

test('サイトの選択肢は、仮想のノードを除き、ID 順で、名前と ID を出す', () => {
  const options = siteOptions([
    { id: 9, title: '後', virtual: false },
    { id: 0, title: 'サイトトップ', virtual: true },
    { id: 3, title: '先', virtual: false },
  ]);
  assert.deepEqual(options, [{ id: 3, text: '先（ID 3）' }, { id: 9, text: '後（ID 9）' }]);
});

test('権限の差分のレイヤーの凡例は、登録され、すべてアイコンと文言を持つ', () => {
  const ui = getLayerUi('permissiondiff');
  assert.equal(ui.legend, permissionDiffLegend);
  assert.ok(ui.legend.length >= 3);
  for (const item of ui.legend) {
    assert.ok(item.icon && item.text);
  }
});
