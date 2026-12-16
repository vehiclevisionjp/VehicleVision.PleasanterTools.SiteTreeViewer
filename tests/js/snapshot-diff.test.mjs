import test from 'node:test';
import assert from 'node:assert/strict';
import { diffSnapshots, diffLayerResult, isEmptyDiff, bitNames, describeChange, CHANGE } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/snapshot-diff.mjs';
import { normalizeSnapshot } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/snapshot.mjs';
import { perm, site, snapshot, inherited } from './snapshot-fixtures.mjs';

const snap = (sites) => normalizeSnapshot(snapshot(sites));
const child = (id, over = {}) => site({ siteId: id, title: `子 ${id}`, path: ['営業部門', `子 ${id}`], depth: 1, parentSiteId: 1, parentTitle: '営業部門', parentRelation: 'kept', inheritance: inherited(id, 1), ...over });
const typesOf = (diff, id) => diff.bySite.get(id).changes.map((c) => c.type);

test('同じスナップショットの差分は空', () => {
  const s = snap([site(), child(2)]);
  assert.equal(isEmptyDiff(diffSnapshots(s, s)), true);
});

test('追加・削除されたサイト', () => {
  const diff = diffSnapshots(snap([site(), child(2)]), snap([site(), child(3)]));
  assert.deepEqual(diff.added.map((s) => s.siteId), [3]);
  assert.deepEqual(diff.removed.map((s) => s.siteId), [2]);
  assert.equal(diff.changed.length, 0);
  assert.equal(diff.summary.added, 1);
  assert.equal(diff.summary.removed, 1);
});

test('承継の切断（承継 → 独自設定）と復活（独自設定 → 承継）', () => {
  const own = (id) => child(id, { inheritance: { state: 'own', fromSiteId: id, fromTitle: `子 ${id}` }, parentRelation: 'cut' });
  const before = snap([site(), child(2), own(3)]);
  const after = snap([site(), own(2), child(3)]);
  const diff = diffSnapshots(before, after);
  assert.deepEqual(typesOf(diff, 2).filter((t) => t.startsWith('inherit')), [CHANGE.inheritCut]);
  assert.deepEqual(typesOf(diff, 3).filter((t) => t.startsWith('inherit')), [CHANGE.inheritRestored]);
  assert.equal(diff.summary.inheritCut, 1);
  assert.equal(diff.summary.inheritRestored, 1);
});

test('承継元の付け替えと、承継元が見つからなくなった場合', () => {
  const before = snap([site(), site({ siteId: 5, title: '別', path: ['別'] }), child(2), child(3)]);
  const after = snap([
    site(), site({ siteId: 5, title: '別', path: ['別'] }),
    child(2, { inheritance: inherited(2, 5, '別') }),
    child(3, { inheritance: { state: 'missing', fromSiteId: 99, fromTitle: null } }),
  ]);
  const diff = diffSnapshots(before, after);
  assert.ok(typesOf(diff, 2).includes(CHANGE.inheritRetargeted));
  assert.ok(typesOf(diff, 3).includes(CHANGE.inheritBroken));
});

test('権限の増減: 相手の追加・削除・種類のビットの増減', () => {
  const tanaka = perm();
  const suzuki = perm({ principalId: 3, principalName: '鈴木 花子', loginId: 'suzuki', permissionType: 1, permissions: ['Read'] });
  const all = perm({ principalType: 'all', principalId: -1, principalName: 'すべてのユーザー', loginId: null, permissionType: 1, permissions: ['Read'] });
  const before = snap([site({ permissions: [tanaka, suzuki] })]);
  const after = snap([site({ permissions: [perm({ permissionType: 3, permissions: ['Read', 'Create'] }), all] })]);
  // 田中: 31 → 3（Update・Delete・メール送信が減る）。鈴木: 削除。全ユーザー: 追加
  const diff = diffSnapshots(before, after);
  const changes = diff.bySite.get(1).changes;
  const byType = Object.fromEntries(changes.map((c) => [c.type, c]));
  assert.deepEqual(byType[CHANGE.permissionChanged].lost, ['Update', 'Delete', 'SendMail']);
  assert.deepEqual(byType[CHANGE.permissionChanged].gained, []);
  assert.equal(byType[CHANGE.permissionRemoved].principalName, '鈴木 花子');
  assert.deepEqual(byType[CHANGE.permissionRemoved].lost, ['Read']);
  assert.equal(byType[CHANGE.permissionAdded].principalType, 'all');
  assert.deepEqual(byType[CHANGE.permissionAdded].gained, ['Read']);
  assert.equal(diff.summary.permissionSites, 1);
  assert.equal(diff.summary.permissionTypesLost, 4);
});

test('権限の相手は種類と ID で照らす（同じ ID でも種類が違えば別の相手）', () => {
  const user = perm({ principalType: 'user', principalId: 5, permissionType: 1, permissions: ['Read'] });
  const dept = perm({ principalType: 'dept', principalId: 5, principalName: '営業部', loginId: null, permissionType: 1, permissions: ['Read'] });
  const diff = diffSnapshots(snap([site({ permissions: [user] })]), snap([site({ permissions: [dept] })]));
  assert.deepEqual(typesOf(diff, 1).sort(), [CHANGE.permissionAdded, CHANGE.permissionRemoved].sort());
});

test('同じ承継元から承継している間の権限の変更は、承継元に由来する印を付ける', () => {
  const before = snap([site(), child(2)]);
  const after = snap([site({ permissions: [] }), child(2, { permissions: [] })]);
  const diff = diffSnapshots(before, after);
  assert.equal(diff.bySite.get(1).derived, false);
  assert.equal(diff.bySite.get(2).derived, true);
  assert.equal(diff.bySite.get(2).derivedFromSiteId, 1);
});

test('名前・親・種別の変更', () => {
  const before = snap([site(), child(2)]);
  const after = snap([site({ title: '営業本部' }), child(2, { parentSiteId: 9, siteType: 'Issues' })]);
  const diff = diffSnapshots(before, after);
  assert.deepEqual(typesOf(diff, 1), [CHANGE.renamed]);
  assert.deepEqual(typesOf(diff, 2).sort(), [CHANGE.moved, CHANGE.typeChanged].sort());
  assert.equal(diff.summary.other, 2);
});

test('ビットの分解（未知のビットは「その他」）', () => {
  assert.deepEqual(bitNames(0), []);
  assert.deepEqual(bitNames(3), ['Read', 'Create']);
  assert.deepEqual(bitNames(511), ['Read', 'Create', 'Update', 'Delete', 'SendMail', 'Export', 'Import', 'ManageSite', 'ManagePermission']);
  assert.deepEqual(bitNames(1024 + 1), ['Read', 'Other']);
});

test('レイヤーの結果: 印・薄く・注記。ツリーにない変更は印にしない', () => {
  const before = snap([site(), child(2), child(3), child(4)]);
  const after = snap([
    site(), child(2, { inheritance: { state: 'own', fromSiteId: 2, fromTitle: '子 2' } }), child(3), child(5),
  ]);
  const diff = diffSnapshots(before, after);
  const result = diffLayerResult(diff, [1, 2, 3, 5]);
  assert.equal(result.layerId, 'diff');
  assert.equal(result.nodes[2].corner.icon, 'content_cut');
  assert.match(result.nodes[2].subLabel, /承継を切断/);
  assert.equal(result.nodes[5].corner.state, 'ok');
  assert.equal(result.nodes[1].dim, true);
  assert.equal(result.nodes[3].dim, true);
  assert.equal(result.nodes[4], undefined);
  assert.ok(result.notes.some((n) => n.includes('削除されたサイト 1 件')));
  // 色だけに頼らない: 印にはアイコンと文言がある
  for (const id of [2, 5]) {
    assert.ok(result.nodes[id].corner.icon && result.nodes[id].corner.label && result.nodes[id].subLabel);
  }
  assert.equal(result.details[2][0].items[0].label, '承継の切断');
  assert.ok(describeChange(diff.bySite.get(2).changes[0]).includes('承継を切断'));
});

test('サイトや権限の行の並びが入れ替わっても、差分の内容は同じ（ID と主体で比べる）', () => {
  const tanaka = perm();
  const suzuki = perm({ principalId: 3, principalName: '鈴木 花子', loginId: 'suzuki', permissionType: 1, permissions: ['Read'] });
  const before = snap([site(), child(2, { permissions: [tanaka] }), child(3, { permissions: [tanaka, suzuki] })]);
  const after = snap([site(), child(2, { permissions: [tanaka, suzuki] }), child(3, { permissions: [tanaka] }), child(4)]);
  const shuffledBefore = snap([child(3, { permissions: [suzuki, tanaka] }), child(2, { permissions: [tanaka] }), site()]);
  const shuffledAfter = snap([child(4), child(3, { permissions: [tanaka] }), child(2, { permissions: [suzuki, tanaka] }), site()]);
  const a = diffSnapshots(before, after);
  const b = diffSnapshots(shuffledBefore, shuffledAfter);
  assert.deepEqual(b.summary, a.summary);
  const norm = (d) => d.changed.map((c) => [c.siteId, c.changes.map((x) => `${x.type}:${x.principalId}`).sort()]).sort((x, y) => x[0] - y[0]);
  assert.deepEqual(norm(b), norm(a));
  assert.deepEqual(b.added.map((s) => s.siteId), [4]);
});
