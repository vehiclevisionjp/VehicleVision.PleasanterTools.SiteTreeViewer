import assert from 'node:assert/strict';
import { test } from 'node:test';
import { deptNodeHtml, deptUsersHtml, detailHtml, groupChildrenHtml, groupNodeHtml, isLoop, nodeKey, rootHtml } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/org.mjs';

const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

const group = (groupId, name, extra = {}) => ({ groupId, name, disabled: false, directUsers: 1, directDepts: 0, childGroups: 0, parentGroups: 0, nestedCopies: 0, nestedGroups: 0, nestedUsers: 1, copiesStale: false, admins: 0, inCycle: false, missing: false, ...extra });
const expansion = (extra = {}) => ({
  group: group(10, '全社'), users: [], usersTotal: 0, depts: [], deptsTotal: 0, children: [], childrenTotal: 0, copyUsers: [], copyUsersTotal: 0, copyDepts: [], copyDeptsTotal: 0, ...extra,
});

test('経路に同じグループが現れたら、循環として開かない。識別子は出現ごとに一意', () => {
  assert.equal(isLoop('/g1/g2/g3', 2), true);
  assert.equal(isLoop('/g1/g2/g3', 4), false);
  assert.equal(isLoop('/g1/g22', 2), false);
  assert.equal(isLoop('', 1), false);
  assert.equal(nodeKey('', 'g', 5), '/g5');
  assert.equal(nodeKey('/g5', 'u', 7), '/g5/u7');
});

test('同じ利用者・同じ子グループが 2 つの親の下に出ても、識別子が重ならず、どちらも同じ ID を持つ', () => {
  const user = { userId: 1, name: 'アリス', loginId: 'alice', disabled: false, deptName: '', admin: false, missing: false };
  const under = (id) => groupChildrenHtml(expansion({ group: group(id, `親${id}`), users: [user], usersTotal: 1, children: [group(30, '共有の子')], childrenTotal: 1 }), esc);
  const a = under(10);
  const b = under(20);
  const nodes = (html) => [...html.matchAll(/data-node="([^"]+)"/g)].map((m) => m[1]);
  assert.deepEqual(nodes(a), ['/g10/g30', '/g10/u1']);
  assert.deepEqual(nodes(b), ['/g20/g30', '/g20/u1']);
  assert.equal(new Set([...nodes(a), ...nodes(b)]).size, 4);
  for (const html of [a, b]) {
    assert.match(html, /data-type="user" data-id="1"/);
    assert.match(html, /data-type="group" data-id="30"/);
  }
});

test('入れ子を含む構成員の件数を、直接の件数とは別に出す', () => {
  const html = groupNodeHtml(group(10, '全社', { directUsers: 2, nestedUsers: 5, nestedGroups: 3, childGroups: 1 }), esc, '');
  assert.match(html, /直接 2/);
  assert.match(html, /入れ子を含む 5/);
  assert.doesNotMatch(groupNodeHtml(group(11, '単独', { nestedGroups: 0 }), esc, ''), /入れ子を含む/);
  assert.match(groupNodeHtml(group(12, 'x', { nestedGroups: 1, copiesStale: true }), esc, ''), /複製が不一致/);
});

test('組織は、所属なし・見つからないに文言を付け、無効は薄く記号を付け、利用者がいなければ開けない', () => {
  const none = deptNodeHtml({ kind: 'none', id: 0, name: '', code: null, disabled: false, users: 2, activeUsers: 2 }, esc);
  assert.match(none, /組織なし/);
  assert.match(deptNodeHtml({ kind: 'missing', id: -1, name: '', code: null, disabled: false, users: 1, activeUsers: 1 }, esc), /所属の組織が見つからない/);
  const disabled = deptNodeHtml({ kind: 'dept', id: 2, name: '開発', code: 'd2', disabled: true, users: 0, activeUsers: 0 }, esc);
  assert.match(disabled, /is-disabled/);
  assert.match(disabled, /無効/);
  assert.doesNotMatch(disabled, /data-toggle/);
  assert.match(none, /data-toggle/);
});

test('名前は、HTML として解釈されない', () => {
  const html = deptNodeHtml({ kind: 'dept', id: 1, name: '<img onerror=x>', code: '"q"', disabled: false, users: 1, activeUsers: 1 }, esc);
  assert.doesNotMatch(html, /<img/);
  assert.match(html, /&lt;img/);
  assert.match(deptUsersHtml({ users: [{ userId: 1, name: '<b>', loginId: 'a&b', disabled: true }], total: 600 }, esc), /ほか 599 件/);
});

test('グループは、循環の経路にあるとき開けず、無効・循環に記号を付ける', () => {
  const looped = groupNodeHtml(group(2, '東日本', { childGroups: 1 }), esc, '/g1/g2');
  assert.doesNotMatch(looped, /data-toggle/);
  assert.match(looped, /上位と同じ/);
  const open = groupNodeHtml(group(3, 'A', { childGroups: 1, inCycle: true, disabled: true }), esc, '/g1');
  assert.match(open, /data-toggle/);
  assert.match(open, /data-node="\/g1\/g3"/);
  assert.match(open, /循環/);
  assert.match(open, /無効/);
  assert.match(groupNodeHtml(group(9, '', { missing: true }), esc, ''), /見つからないグループ/);
});

test('グループの中身は、直接の構成員と、入れ子から複製された構成員を、別の節にする', () => {
  const html = groupChildrenHtml(expansion({
    users: [{ userId: 1, name: 'アリス', loginId: 'alice', disabled: false, deptName: '営業', admin: true, missing: false }],
    usersTotal: 1,
    copyUsers: [{ userId: 2, name: 'ボブ', loginId: 'bob', disabled: true, deptName: '', admin: false, missing: false }],
    copyUsersTotal: 1,
    children: [group(11, '東日本')],
    childrenTotal: 1,
  }), esc, '');
  const direct = html.indexOf('直接の構成員');
  const copies = html.indexOf('入れ子から複製された構成員');
  assert.ok(direct >= 0 && copies > direct);
  assert.ok(html.indexOf('アリス') > direct && html.indexOf('アリス') < copies);
  assert.ok(html.indexOf('ボブ') > copies);
  assert.match(html, /管理者/);
  assert.match(html, /data-node="\/g10\/g11"/);
  assert.equal(groupChildrenHtml(expansion(), esc, ''), '');
});

test('詳細は、サイトの権限に効かない注記と、アクセスのビューへの導線を出す', () => {
  const html = detailHtml({
    type: 'group', id: 10, name: '全社', disabled: false, code: null, loginId: null, deptName: null, users: null, activeUsers: null,
    group: group(10, '全社', { admins: 1 }), parentGroups: [], memberships: [], permissionSites: 3, notes: ['「管理者」は、グループを編集できる権限だけで、サイトの権限には効かない'],
  }, esc);
  assert.match(html, /サイトの権限には効かない/);
  assert.match(html, /権限の行があるサイト <strong>3<\/strong> 件/);
  assert.match(html, /data-access data-type="group" data-id="10"/);
  assert.doesNotMatch(detailHtml({ type: 'none', id: 0, name: '', disabled: false, users: 1, activeUsers: 1, group: null, parentGroups: [], memberships: [], permissionSites: 0, notes: [] }, esc), /data-access/);
});

test('1 段目は、テナントの下に並べる', () => {
  const html = rootHtml('dept', { nodes: [{ kind: 'dept', id: 1, name: '営業', code: null, disabled: false, users: 1, activeUsers: 1 }], depts: 1, users: 1 }, esc, '本社（ID 1）');
  assert.match(html, /role="tree"/);
  assert.match(html, /本社（ID 1）/);
  assert.match(rootHtml('group', { roots: [group(1, 'G')], groups: 1 }, esc), /data-kind="group"/);
});
