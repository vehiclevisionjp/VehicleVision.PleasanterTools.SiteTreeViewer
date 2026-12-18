import test from 'node:test';
import assert from 'node:assert/strict';
import { treePreferences } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/tree-preferences.mjs';

test('方向とカード位置をテナントごとに復元し、自動配置に戻した方向だけを消す', () => {
  const values = new Map();
  const getStorage = () => ({
    getItem: (key) => values.get(key) ?? null,
    setItem: (key, value) => values.set(key, value),
  });
  const first = treePreferences(1, getStorage);
  first.saveDirection('right');
  first.savePosition('right', 0, { x: -123.5, y: 23 });
  first.savePosition('down', 1, { x: 24, y: 72 });
  treePreferences(1, getStorage).savePosition('right', 2, { x: 0, y: -36 });

  const restored = treePreferences(1, getStorage);
  assert.equal(restored.readDirection(), 'right');
  assert.deepEqual([...restored.readPositions('right')], [[0, { x: -123.5, y: 23 }], [2, { x: 0, y: -36 }]]);
  restored.resetPositions('right');
  assert.equal(first.readPositions('right').size, 0);
  assert.deepEqual(first.readPositions('down').get(1), { x: 24, y: 72 });

  const otherTenant = treePreferences(2, getStorage);
  assert.equal(otherTenant.readDirection(), 'down');
  assert.equal(otherTenant.readPositions('down').size, 0);
});

test('不正な保存データや保存領域の利用不可でツリーの既定値を失わない', () => {
  const malformed = treePreferences(null, () => ({
    getItem: (key) => key.endsWith(':direction') ? '{' : '[[0,{"x":0,"y":10}],[1,null],[2,{"x":"1","y":0}]]',
  }));
  assert.equal(malformed.readDirection(), 'down');
  assert.deepEqual([...malformed.readPositions('down')], [[0, { x: 0, y: 10 }]]);

  const blocked = treePreferences(null, () => { throw new Error('Storage unavailable'); });
  assert.equal(blocked.readDirection(), 'down');
  assert.equal(blocked.readPositions('down').size, 0);
  assert.doesNotThrow(() => blocked.saveDirection('right'));
  assert.doesNotThrow(() => blocked.savePosition('right', 0, { x: 0, y: 0 }));
  assert.doesNotThrow(() => blocked.resetPositions('right'));
});
