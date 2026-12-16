import assert from 'node:assert/strict';
import { test } from 'node:test';
import { buildTree } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/tree-layout.mjs';
import { candidateLabel, moveCandidates, moveOffered, moveRequest, renderMovePlan } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/move.mjs';

// トップ ─ 1 A ─ 2 B ─ 4 D(記録)
//        │     └ 3 C(記録)
//        └ 5 E
const tree = buildTree([
  { siteId: 1, parentId: 0, title: 'A', referenceType: 'Sites' },
  { siteId: 2, parentId: 1, title: 'B', referenceType: 'Sites' },
  { siteId: 3, parentId: 1, title: 'C', referenceType: 'Results' },
  { siteId: 4, parentId: 2, title: 'D', referenceType: 'Results' },
  { siteId: 5, parentId: 0, title: 'E', referenceType: 'Sites' },
]);

test('移動先の候補は、自身・子孫・フォルダ以外を除き、トップを含む', () => {
  assert.deepEqual(moveCandidates(tree, 2).map((c) => c.id), [0, 1, 5]);
  assert.deepEqual(moveCandidates(tree, 1).map((c) => c.id), [0, 5]);
  assert.deepEqual(moveCandidates(tree, 3).map((c) => c.id), [0, 1, 2, 5]);
});

test('現在の親には印を付ける', () => {
  const cands = moveCandidates(tree, 3);
  assert.deepEqual(cands.filter((c) => c.current).map((c) => c.id), [1]);
  assert.equal(moveCandidates(tree, 5).find((c) => c.current).id, 0);
  assert.match(candidateLabel(cands.find((c) => c.id === 1)), /現在の親/);
});

test('トップ・存在しないサイトの候補は空', () => {
  assert.deepEqual(moveCandidates(tree, 0), []);
  assert.deepEqual(moveCandidates(tree, 99), []);
});

test('要求は数値にそろえる', () => assert.deepEqual(moveRequest('3', '0'), { siteId: 3, parentId: 0 }));

test('移動の操作は、書き込みが有効で、操作が登録されているときだけ出す', () => {
  assert.equal(moveOffered({ enabled: false, operations: [] }), false);
  assert.equal(moveOffered(null), false);
  assert.equal(moveOffered({ enabled: true, operations: [{ key: 'other' }] }), false);
  assert.equal(moveOffered({ enabled: true, operations: [{ key: 'move-site' }] }), true);
});

test('プレビューは、変更・注意・実行できない理由を、エスケープして出す', () => {
  const esc = (s) => String(s).replace(/</g, '&lt;');
  const html = renderMovePlan({
    summary: 'S<1>', changes: [{ target: 't', field: '親', before: 'a', after: null }], notices: ['権限は変わらない<'], blockers: ['循環'], executable: false,
  }, esc);
  assert.match(html, /S&lt;1>/);
  assert.match(html, /実行できない/);
  assert.match(html, /権限は変わらない&lt;/);
  assert.match(html, /（なし）/);
  assert.doesNotMatch(renderMovePlan({ summary: 's', changes: [], notices: [], blockers: [], executable: true }, esc), /vv-alert/);
});
