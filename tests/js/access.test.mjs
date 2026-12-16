import assert from 'node:assert/strict';
import { test } from 'node:test';
import { filterSites, kindView, permissionView, readReasons, renderReverse, renderScope, summarize, withTenant } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/access.mjs';

const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

const reason = (kind, label, permissions = ['Read']) => ({ kind, icon: 'x', label, bits: 1, permissions });
const site = (siteId, path, state, reasons, extra = {}) => ({ siteId, title: path.split(' / ').at(-1), path, referenceType: 'Results', state, bits: 1, permissions: ['Read'], reasons, unresolved: [], ...extra });
const result = (sites, extra = {}) => ({
  target: { type: 'user', id: 1, name: 'アリス', status: 'active', loginId: 'alice' },
  total: 10,
  sites,
  notes: ['全ユーザーの行も含む'],
  unverified: [],
  ...extra,
});

test('テナントの指定は、経路へ付ける（なければ付けない）', () => {
  assert.equal(withTenant('api/tree', '2'), 'api/tree?tenantId=2');
  assert.equal(withTenant('api/layers/access?userId=3', 2), 'api/layers/access?userId=3&tenantId=2');
  assert.equal(withTenant('api/tree', null), 'api/tree');
  assert.equal(withTenant('api/tree', ''), 'api/tree');
  assert.equal(withTenant('api/tree', 'a&b'), 'api/tree?tenantId=a%26b');
});

test('権限と理由の種類は、アイコンと文言を返す。知らないものも落ちない', () => {
  assert.deepEqual(permissionView('Read'), { icon: 'visibility', label: '読み取り' });
  assert.equal(permissionView('ManagePermission').label, '権限管理');
  assert.equal(permissionView('Whatever').label, 'Whatever');
  assert.equal(kindView('nested').icon, 'account_tree');
  assert.equal(kindView('all').label, '全ユーザー');
  assert.equal(kindView('zzz').label, 'zzz');
});

test('集計は、読み取りのある理由の種類ごとに数え、判定できないサイトを分ける', () => {
  const r = result([
    site(1, '総務', 'ok', [reason('all', '全ユーザー'), reason('dept', '組織 営業部')]),
    site(2, '総務 / 営業', 'ok', [reason('self', '利用者本人'), reason('dept', '組織 営業部', ['Create'])]),
    site(3, '他', 'unknown', [], { unresolved: ['不明なグループ'] }),
  ]);
  const sum = summarize(r);
  assert.equal(sum.ok, 2);
  assert.equal(sum.unknown, 1);
  assert.deepEqual(sum.byKind, { all: 1, dept: 1, self: 1 }); // 2 の組織は、読み取りがないので数えない
  assert.equal(readReasons(r.sites[1]).length, 1);
});

test('絞り込みは、理由の種類（読み取りのあるもの）と、サイト名・経路・ID', () => {
  const sites = [
    site(1, '総務', 'ok', [reason('all', '全ユーザー')]),
    site(2, '総務 / 営業', 'ok', [reason('nested', '入れ子')]),
    site(3, '秘密', 'unknown', [reason('group', 'G')]),
  ];
  assert.deepEqual(filterSites(sites, { kind: 'nested' }).map((s) => s.siteId), [2]);
  assert.deepEqual(filterSites(sites, { kind: 'group' }), []); // 判定できないサイトは、「可」の理由の絞り込みに入れない
  assert.deepEqual(filterSites(sites, { query: '営業' }).map((s) => s.siteId), [2]);
  assert.deepEqual(filterSites(sites, { query: '3' }).map((s) => s.siteId), [3]);
  assert.equal(filterSites(sites).length, 3);
});

test('一覧は、サイト名のボタン・結果・理由・権限を、アイコンと文言つきで出し、値をエスケープする', () => {
  const html = renderReverse(result([
    site(7, '総務 / <b>営業</b>', 'ok', [reason('nested', 'グループ 開発（入れ子: 子グループの構成員）', ['Read', 'Update'])], { permissions: ['Read', 'Update'] }),
    site(8, '他', 'unknown', [], { unresolved: ['不明なグループ（ID 99）'] }),
  ]), esc);
  assert.match(html, /data-open="7"/);
  assert.match(html, /&lt;b&gt;営業&lt;\/b&gt;/);
  assert.doesNotMatch(html, /<b>営業<\/b>/);
  assert.match(html, /アクセス可/);
  assert.match(html, /判定できない/);
  assert.match(html, /入れ子: 子グループの構成員/);
  assert.match(html, /未確認: 不明なグループ（ID 99）/);
  assert.match(html, /アクセスできるサイト <strong>1<\/strong> 件、判定できないサイト <strong>1<\/strong> 件/);
  assert.match(html, /<th scope="col">理由<\/th>/);
});

test('何もなければ、空の理由を出す。無効な対象は印を付ける', () => {
  const empty = renderReverse(result([], { target: { type: 'group', id: 4, name: '無効G', status: 'disabled', loginId: null } }), esc);
  assert.match(empty, /アクセスできるサイトはありません/);
  assert.match(empty, /無効/);
  const filtered = renderReverse(result([site(1, 'a', 'ok', [reason('all', '全')])]), esc, { query: 'zzz' });
  assert.match(filtered, /絞り込みに合うサイトはありません/);
});

test('未確認の範囲と評価の前提は、常に出る', () => {
  const html = renderScope({ rules: ['前提 1'], unverified: ['特権ユーザー', 'レコード単位'] }, esc);
  assert.match(html, /<details class="stv-scope" open>/);
  assert.match(html, /未確認の範囲/);
  assert.match(html, /特権ユーザー/);
  assert.match(html, /前提 1/);
});
