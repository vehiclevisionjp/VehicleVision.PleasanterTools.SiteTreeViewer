import assert from 'node:assert/strict';
import { test } from 'node:test';
import { GONE_STATES, goneState, orphanParentItem, orphanSuffix, reasonLabel, reasonState } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/gone.mjs';
import { buildTree } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/tree-layout.mjs';
import { INHERITANCE_LABEL, RELATION_LABEL } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/export-list.mjs';

const sites = [
  { siteId: 1, parentId: 0, title: '営業', referenceType: 'Sites' },
  { siteId: 2, parentId: 7, title: '親がゴミ箱', referenceType: 'Sites' },
  { siteId: 3, parentId: 99, title: '親が不明', referenceType: 'Sites' },
  { siteId: 4, parentId: 4, title: '自分が親', referenceType: 'Sites' },
];
const gone = [{ siteId: 7, state: 'trash', description: 'ゴミ箱にある（ID 7。タイトル「請求書」）' }];

test('ゴミ箱にあると見つからないは、アイコンと文言の両方で区別する（色だけに頼らない）', () => {
  assert.notEqual(GONE_STATES.trash.icon, GONE_STATES.missing.icon);
  assert.equal(GONE_STATES.trash.label, 'ゴミ箱にある');
  assert.equal(GONE_STATES.missing.label, '見つからない');
  assert.equal(goneState('unknown').icon, 'search_off');
});

test('点検の理由の符号を、状態へ。Deleted はゴミ箱、それ以外は見つからない', () => {
  assert.equal(reasonState('Deleted'), 'trash');
  assert.equal(reasonState('Missing'), 'missing');
  assert.equal(reasonLabel('Deleted'), 'ゴミ箱にある');
  assert.equal(reasonLabel('Missing'), '見つからない');
});

test('親が見つからないサイトは、gone から親の状態を引く。引けなければ見つからない', () => {
  const tree = buildTree(sites, gone);
  const byId = (id) => tree.nodes.get(id);
  assert.equal(byId(2).orphan, true);
  assert.equal(byId(2).parentGone.state, 'trash');
  assert.equal(byId(3).parentGone.state, 'missing');
  assert.equal(byId(1).orphan, false);
  assert.equal(byId(1).parentGone, undefined);
  assert.equal(byId(4).parentCycle, true);
  assert.equal(byId(4).parentGone, undefined);
  // 従来の呼び方（gone なし）でも落ちない
  assert.equal(buildTree(sites).nodes.get(2).parentGone.state, 'missing');
});

test('カードのサブ行と詳細の「親」は、親の状態で出し分ける', () => {
  const tree = buildTree(sites, gone);
  const node = (id) => tree.nodes.get(id);
  assert.equal(orphanSuffix(node(2)), '・親がゴミ箱にある');
  assert.equal(orphanSuffix(node(3)), '・親が見つからない');
  assert.equal(orphanSuffix(node(4)), '・親子が輪になっている');
  assert.equal(orphanSuffix(node(1)), '');
  assert.deepEqual(orphanParentItem(node(2)), { label: '親', value: 'ゴミ箱にある（ID 7。タイトル「請求書」）', icon: 'delete' });
  assert.equal(orphanParentItem(node(3)).icon, 'search_off');
  assert.match(orphanParentItem(node(3)).value, /^見つからない（ID 99。物理的に削除済み、または存在しない）$/);
  assert.equal(orphanParentItem(node(4)).icon, 'sync_problem');
  assert.equal(orphanParentItem(node(1)), null);
});

test('書き出しの一覧の文言は、ゴミ箱と見つからないを分ける', () => {
  assert.equal(INHERITANCE_LABEL.trash, '承継元がゴミ箱にある');
  assert.equal(INHERITANCE_LABEL.missing, '承継元が見つからない');
  assert.ok(RELATION_LABEL.parentTrash.includes('ゴミ箱'));
  assert.ok(RELATION_LABEL.holderTrash.includes('ゴミ箱'));
  assert.ok(RELATION_LABEL.parentMissing.includes('見つからない'));
});
