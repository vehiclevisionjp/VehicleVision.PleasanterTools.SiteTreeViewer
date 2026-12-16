import assert from 'node:assert/strict';
import { test } from 'node:test';
import { addOptions, buildRequest, diffRows, emptyRows, isUnchanged, nameOf, renderPlan, renderRows, sumBits } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/permissions-edit.mjs';

const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const candidates = {
  users: [{ userId: 2, name: '山田', loginId: 'yamada', disabled: false }, { userId: 3, name: '<b>鈴木</b>', loginId: 'suzuki', disabled: true }],
  groups: [{ groupId: 5, groupName: '管理', disabled: false }],
  depts: [{ deptId: 7, deptName: '営業', disabled: false }],
};
const original = [{ type: 'user', id: 2, bits: 511 }, { type: 'group', id: 5, bits: 1 }];

test('差分は、追加・削除・変更に分かれる', () => {
  const draft = [{ type: 'user', id: 2, bits: 511 }, { type: 'dept', id: 7, bits: 5 }, { type: 'group', id: 5, bits: 31 }];
  assert.deepEqual(diffRows(original, draft), { add: [{ type: 'dept', id: 7, bits: 5 }], remove: [], change: [{ type: 'group', id: 5, bits: 31 }] });
  assert.deepEqual(diffRows(original, [original[0]]).remove, [{ type: 'group', id: 5 }]);
});

test('変更がなければ、差分は空', () => {
  assert.equal(isUnchanged(diffRows(original, original.map((r) => ({ ...r })))), true);
});

test('要求は、サイト ID と差分を持つ', () => {
  assert.deepEqual(buildRequest(12, original, [original[0]]), { siteId: 12, add: [], remove: [{ type: 'group', id: 5 }], change: [] });
});

test('権限の種類が空の行を見つける', () => {
  assert.equal(emptyRows([{ type: 'user', id: 1, bits: 0 }, original[0]]).length, 1);
  assert.equal(sumBits([1, 4, 128]), 133);
});

test('相手の名前を引く（全ユーザー・不明を含む）', () => {
  assert.equal(nameOf({ type: 'user', id: -1 }, candidates), 'すべてのユーザー');
  assert.equal(nameOf({ type: 'user', id: 2 }, candidates), '山田（yamada）');
  assert.match(nameOf({ type: 'user', id: 3 }, candidates), /\[無効\]/);
  assert.equal(nameOf({ type: 'group', id: 99 }, candidates), '不明なグループ（ID 99）');
  assert.equal(nameOf({ type: 'dept', id: 7 }, candidates), '営業');
});

test('追加の選択肢は、すでに行がある相手を除く', () => {
  assert.deepEqual(addOptions('user', candidates, original).map((o) => o.id), [-1, 3]);
  assert.deepEqual(addOptions('group', candidates, original), []);
});

test('表は、名前を HTML として解釈させない。追加・変更の印を付ける', () => {
  const html = renderRows([{ type: 'user', id: 3, bits: 1 }, { type: 'group', id: 5, bits: 31 }], original, candidates, esc);
  assert.ok(!html.includes('<b>鈴木'));
  assert.match(html, /&lt;b&gt;鈴木/);
  assert.match(html, /追加/);
  assert.match(html, /変更/);
  assert.equal((html.match(/data-perm-bit="1" data-perm-row="0" aria-label="読み取り" checked/g) ?? []).length, 1);
});

test('プレビューは、変更・注意・実行を止める理由を出す', () => {
  const html = renderPlan({
    summary: 'サイト「<S>」の権限を変更する',
    changes: [{ field: '権限 ユーザー: a', before: null, after: '読み取りのみ [1]' }, { field: '権限 グループ: g', before: '[1]', after: null }],
    notices: ['読み取りができなくなる利用者: 1 人'],
    blockers: ['権限の行が 1 つも残らない'],
  }, esc);
  assert.match(html, /サイト「&lt;S&gt;」/);
  assert.match(html, /（なし）/);
  assert.match(html, /実行できない理由/);
  assert.match(html, /読み取りができなくなる/);
});
