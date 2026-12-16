import assert from 'node:assert/strict';
import { test } from 'node:test';
import { INVALID_LAYER_ID, editButtonHtml, isOwnSection } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/invalid.mjs';
import { getLayerUi } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/layers.mjs';

test('自身の行の節は、権限の編集を開ける。承継している節（各行が承継元へのリンク）は開けない', () => {
  assert.equal(isOwnSection({ title: 't', items: [{ label: 'a', value: 'b' }] }), true);
  assert.equal(isOwnSection({ title: 't', items: [{ label: 'a', value: 'b', siteId: 7 }] }), false);
  assert.equal(isOwnSection({ title: 't', items: [] }), false);
  assert.equal(isOwnSection(undefined), false);
});

test('ボタンは、アイコンと文言を持ち、識別の属性がある', () => {
  const html = editButtonHtml();
  assert.match(html, /data-invalid-edit/);
  assert.match(html, /aria-hidden="true">edit</);
  assert.match(html, /権限の編集を開く/);
});

test('レイヤーの凡例は、サーバーと同じ ID で登録され、アイコンと文言を持つ', () => {
  assert.equal(INVALID_LAYER_ID, 'invalidprincipal');
  const ui = getLayerUi(INVALID_LAYER_ID);
  assert.ok(ui.legend.length >= 2);
  for (const entry of ui.legend) {
    assert.ok(entry.icon && entry.text);
  }
});
