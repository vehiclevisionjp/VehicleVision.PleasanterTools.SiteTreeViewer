import assert from 'node:assert/strict';
import { test } from 'node:test';
import { dateText, filterUsers, matchesFilter, percent, renderDepts, renderMetrics, renderUsers } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/usage.mjs';

const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

const user = (userId, extra = {}) => ({
  userId, loginId: `u${userId}`, name: `利用者${userId}`, deptId: 10, deptName: '営業部', disabled: false, locked: false, lockoutCounter: 0,
  numberOfDenial: 0, lastLoginTime: '2026-06-01T09:30:00', numberOfLogins: 3, passwordExpirationTime: null, passwordExpired: false,
  secondaryAuthentication: true, neverLoggedIn: false, recentLogin: true, longLogin: true, ...extra,
});

test('割合は小数 1 桁で、分母が 0 なら null', () => {
  assert.equal(percent(1, 3), 33.3);
  assert.equal(percent(0, 0), null);
});

test('日時は、変換せずに分まで出す', () => {
  assert.equal(dateText('2026-06-01T09:30:15'), '2026-06-01 09:30');
  assert.equal(dateText(null), '');
});

test('絞り込みは、無効な利用者を、無効以外の条件から除く', () => {
  const never = user(1, { neverLoggedIn: true, lastLoginTime: null, longLogin: false, recentLogin: false });
  const dormant = user(2, { longLogin: false, recentLogin: false });
  const disabledNever = user(3, { disabled: true, neverLoggedIn: true, lastLoginTime: null });
  assert.equal(matchesFilter(never, 'never'), true);
  assert.equal(matchesFilter(disabledNever, 'never'), false);
  assert.equal(matchesFilter(dormant, 'dormant'), true);
  assert.equal(matchesFilter(never, 'dormant'), false);
  assert.equal(matchesFilter(disabledNever, 'disabled'), true);
  assert.equal(matchesFilter(user(4, { secondaryAuthentication: false }), 'no2fa'), true);
});

test('並べ替えと検索と組織', () => {
  const users = [
    user(1, { lastLoginTime: null, neverLoggedIn: true }),
    user(2, { lastLoginTime: '2026-05-01T00:00:00' }),
    user(3, { deptId: 20, name: 'アリス' }),
  ];
  assert.deepEqual(filterUsers(users, { sort: 'recent' }).map((u) => u.userId), [3, 2, 1]);
  assert.deepEqual(filterUsers(users, { sort: 'oldest' }).map((u) => u.userId), [1, 2, 3]);
  assert.deepEqual(filterUsers(users, { deptId: '20' }).map((u) => u.userId), [3]);
  assert.deepEqual(filterUsers(users, { query: 'アリ' }).map((u) => u.userId), [3]);
});

test('表示は、ログインの記録がない旨を文言で示し、値をエスケープする', () => {
  const html = renderUsers([user(1, { name: '<b>x</b>', lastLoginTime: null, neverLoggedIn: true, locked: true })], esc);
  assert.match(html, /ログインの記録がない/);
  assert.match(html, /ロック中/);
  assert.doesNotMatch(html, /<b>x/);
  assert.match(renderUsers([], esc), /vv-empty/);
});

test('指標と組織別を出す', () => {
  const report = {
    recentDays: 30, longDays: 90,
    metrics: { total: 5, active: 4, disabled: 1, recentLogins: 2, longLogins: 3, neverLoggedIn: 1, locked: 0, passwordExpired: 0, secondaryAuthentication: 2 },
    depts: [{ deptId: 10, deptName: '営業部', active: 4, recentLogins: 2, longLogins: 3, neverLoggedIn: 1 }],
  };
  assert.match(renderMetrics(report, esc), /50%/);
  assert.match(renderDepts(report, esc), /data-dept="10"/);
});
