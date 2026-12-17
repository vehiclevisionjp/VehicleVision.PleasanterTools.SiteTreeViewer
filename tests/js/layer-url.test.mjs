import test from 'node:test';
import assert from 'node:assert/strict';
import { encodeLayers, decodeLayers, replaceLayersInSearch } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/layer-url.mjs';

const defs = [
  { id: 'inheritance', parameters: [] },
  { id: 'access', parameters: [{ name: 'userId', kind: 'user', required: true }] },
  { id: 'diff', local: true, parameters: [] },
];

test('有効なレイヤーと引数を、クエリにして、同じ内容へ戻せる', () => {
  const active = [{ id: 'inheritance', params: {} }, { id: 'access', params: { userId: '5' } }];
  const encoded = encodeLayers(active, defs);
  assert.equal(encoded, 'layers=inheritance%2Caccess&p.access.userId=5');
  assert.deepEqual(decodeLayers(encoded, defs), [{ id: 'inheritance', params: {} }, { id: 'access', params: { userId: '5' } }]);
});

test('ローカルのレイヤー（差分）は保存せず、レイヤーが無ければクエリも空', () => {
  assert.equal(encodeLayers([{ id: 'diff', params: {} }], defs), '');
  assert.equal(encodeLayers([], defs), '');
});

test('復元では、未知・ローカル・重複・定義にない引数・整数でない値を捨てる', () => {
  const search = '?layers=nope,diff,access,access,inheritance&p.access.userId=abc&p.inheritance.x=1';
  assert.deepEqual(decodeLayers(search, defs), [{ id: 'access', params: {} }, { id: 'inheritance', params: {} }]);
  assert.deepEqual(decodeLayers('', defs), []);
});

test('search の置き換えは、レイヤー以外のクエリを残し、古いレイヤーのキーを消す', () => {
  assert.equal(replaceLayersInSearch('?x=1&layers=a&p.a.b=2', 'layers=access'), '?x=1&layers=access');
  assert.equal(replaceLayersInSearch('?layers=a&p.a.b=2', ''), '');
});
