// 利用者の使用状況（Issue #94）の表示用の純粋な関数（DOM に依存しない。HTML の文字列を返す）。
// 集計と判定はサーバー側（Core の UserUsageBuilder）。ここは、返ってきた結果を、アイコンと文言つきで並べ、絞り込むだけ（色だけに頼らない）。
// 「使っていない」とは断定せず、「ログインの記録がない」と書く。

/** しきい値（日数）の選択肢。 */
export const DAY_CHOICES = [7, 14, 30, 60, 90, 180, 365];

/** 表の絞り込み。dormant は、有効な利用者のうち、ログインの記録はあるが、長い方のしきい値より前のもの。 */
export const USER_FILTERS = [
  { id: '', label: 'すべて' },
  { id: 'never', label: 'ログインの記録がない' },
  { id: 'dormant', label: '長く記録がない' },
  { id: 'locked', label: 'ロック中' },
  { id: 'disabled', label: '無効' },
  { id: 'expired', label: 'パスワード期限切れ' },
  { id: 'no2fa', label: '二要素認証が未設定' },
];

export const USER_SORTS = [
  { id: 'recent', label: '最終ログインが新しい順' },
  { id: 'oldest', label: '最終ログインが古い順（記録がない人が先）' },
  { id: 'name', label: '名前の順' },
];

const icon = (name, style = '') => `<span class="material-symbols-rounded" aria-hidden="true"${style ? ` style="${style}"` : ''}>${name}</span>`;

/** 割合（%）。分母が 0 なら null。小数 1 桁。 */
export function percent(count, total) {
  if (!total) {
    return null;
  }
  return Math.round((count / total) * 1000) / 10;
}

function percentText(count, total) {
  const p = percent(count, total);
  return p === null ? '—' : `${p}%`;
}

/** サーバーが返す日時（時間帯なしの ISO 文字列）を、変換せず、「2026-12-17 09:30」にする。 */
export function dateText(value) {
  if (!value) {
    return '';
  }
  return String(value).slice(0, 16).replace('T', ' ');
}

/** 無効でない利用者に当てはまるかを、フィルターごとに判定する。 */
export function matchesFilter(user, filter) {
  switch (filter) {
    case 'never':
      return !user.disabled && user.neverLoggedIn;
    case 'dormant':
      return !user.disabled && !user.neverLoggedIn && !user.longLogin;
    case 'locked':
      return !user.disabled && user.locked;
    case 'disabled':
      return user.disabled;
    case 'expired':
      return !user.disabled && user.passwordExpired;
    case 'no2fa':
      return !user.disabled && !user.secondaryAuthentication;
    default:
      return true;
  }
}

/** 絞り込みと並べ替え。query は名前・ログイン ID の部分一致。deptId が空でなければ、その組織だけ。 */
export function filterUsers(users, { filter = '', deptId = '', query = '', sort = 'recent' } = {}) {
  const q = query.trim().toLowerCase();
  const shown = users.filter((u) => matchesFilter(u, filter)
    && (deptId === '' || String(u.deptId) === String(deptId))
    && (q === '' || u.name.toLowerCase().includes(q) || u.loginId.toLowerCase().includes(q)));
  const byTime = (a, b) => String(a.lastLoginTime ?? '').localeCompare(String(b.lastLoginTime ?? ''));
  if (sort === 'oldest') {
    return shown.sort((a, b) => Number(!a.neverLoggedIn) - Number(!b.neverLoggedIn) || byTime(a, b) || a.userId - b.userId);
  }
  if (sort === 'name') {
    return shown.sort((a, b) => a.name.localeCompare(b.name, 'ja') || a.userId - b.userId);
  }
  return shown.sort((a, b) => Number(a.neverLoggedIn) - Number(b.neverLoggedIn) || byTime(b, a) || a.userId - b.userId);
}

function metricCard(iconName, label, value, sub = '') {
  return `<li class="stv-usage-card">${icon(iconName)}<span class="stv-usage-value">${value}</span><span class="stv-usage-label">${label}</span>${sub ? `<span class="stv-usage-sub">${sub}</span>` : ''}</li>`;
}

/** 全体の指標。割合の分母は、有効な利用者。 */
export function renderMetrics(report, esc) {
  const m = report.metrics;
  const cards = [
    metricCard('groups', '有効な利用者', m.active, `全体 ${m.total} 人（無効 ${m.disabled} 人）`),
    metricCard('login', `直近 ${Number(report.recentDays)} 日にログインの記録がある`, `${m.recentLogins} 人`, `${percentText(m.recentLogins, m.active)}`),
    metricCard('history', `直近 ${Number(report.longDays)} 日にログインの記録がある`, `${m.longLogins} 人`, `${percentText(m.longLogins, m.active)}`),
    metricCard('person_off', 'ログインの記録がない', `${m.neverLoggedIn} 人`, `${percentText(m.neverLoggedIn, m.active)}`),
    metricCard('lock', 'ロック中', `${m.locked} 人`),
    metricCard('block', '無効', `${m.disabled} 人`),
    metricCard('update', 'パスワード期限切れ', `${m.passwordExpired} 人`),
    metricCard('shield_lock', '二要素認証を設定している', `${m.secondaryAuthentication} 人`, `${percentText(m.secondaryAuthentication, m.active)}`),
  ];
  return `<ul class="stv-usage-cards" aria-label="全体の指標">${cards.join('')}</ul>`;
}

/** 組織別の集計。組織の名前を選ぶと、表をその組織に絞る。 */
export function renderDepts(report, esc, deptId = '') {
  if (report.depts.length === 0) {
    return '';
  }
  const rows = report.depts.map((d) => {
    const current = String(d.deptId) === String(deptId);
    return `<tr><td><button type="button" class="stv-link" data-dept="${Number(d.deptId)}" aria-pressed="${current}">${esc(d.deptName)}</button></td><td>${d.active}</td><td>${d.recentLogins}（${percentText(d.recentLogins, d.active)}）</td><td>${d.longLogins}（${percentText(d.longLogins, d.active)}）</td><td>${d.neverLoggedIn}</td></tr>`;
  }).join('');
  return `<h2>${icon('apartment', 'vertical-align:middle')} 組織別（有効な利用者）</h2><div class="vv-table-wrap"><table class="vv-table stv-usage-depts"><caption class="visually-hidden">組織別の使用状況</caption><thead><tr><th scope="col">組織</th><th scope="col">有効な人数</th><th scope="col">直近 ${Number(report.recentDays)} 日</th><th scope="col">直近 ${Number(report.longDays)} 日</th><th scope="col">記録がない</th></tr></thead><tbody>${rows}</tbody></table></div>`;
}

function stateBadges(user) {
  const badges = [];
  if (user.disabled) {
    badges.push(`<span class="vv-badge vv-badge-warning">${icon('block', 'font-size:16px;vertical-align:middle')} 無効</span>`);
  }
  if (user.locked) {
    badges.push(`<span class="vv-badge vv-badge-danger">${icon('lock', 'font-size:16px;vertical-align:middle')} ロック中</span>`);
  }
  if (user.passwordExpired) {
    badges.push(`<span class="vv-badge vv-badge-warning">${icon('update', 'font-size:16px;vertical-align:middle')} 期限切れ</span>`);
  }
  return badges.join(' ');
}

function userRow(user, esc, withAccess) {
  const last = user.neverLoggedIn
    ? `<span class="stv-usage-none">${icon('person_off', 'font-size:16px;vertical-align:middle')} ログインの記録がない</span>`
    : esc(dateText(user.lastLoginTime));
  const second = user.secondaryAuthentication
    ? `${icon('shield_lock', 'font-size:16px;vertical-align:middle')} 設定あり`
    : `${icon('remove_moderator', 'font-size:16px;vertical-align:middle')} 未設定`;
  const access = withAccess
    ? `<button type="button" class="stv-link" data-access-user="${Number(user.userId)}" title="アクセスできるサイトを見る">${icon('manage_search', 'font-size:16px;vertical-align:middle')} アクセス</button>`
    : '';
  return `<tr><td>${esc(user.name)}<div class="stv-path">${esc(user.loginId)}（ID ${Number(user.userId)}）</div></td><td>${esc(user.deptName)}</td><td>${last}</td><td>${Number(user.numberOfLogins)}</td><td>${stateBadges(user)}${user.lockoutCounter > 0 ? ` <span class="stv-chip" title="ロックの失敗の回数">失敗 ${Number(user.lockoutCounter)}</span>` : ''}</td><td>${second}</td><td>${esc(dateText(user.passwordExpirationTime) || '—')}</td><td>${access}</td></tr>`;
}

/** 利用者の表。 */
export function renderUsers(users, esc, { withAccess = true } = {}) {
  if (users.length === 0) {
    return `<div class="vv-empty">${icon('person_search', 'vertical-align:middle')} 絞り込みに合う利用者はいません。</div>`;
  }
  return `<div class="vv-table-wrap"><table class="vv-table stv-usage-table"><caption class="visually-hidden">利用者の使用状況</caption><thead><tr><th scope="col">利用者</th><th scope="col">組織</th><th scope="col">最終ログイン</th><th scope="col">ログイン回数</th><th scope="col">状態</th><th scope="col">二要素認証</th><th scope="col">パスワード期限</th><th scope="col"><span class="visually-hidden">アクセス</span></th></tr></thead><tbody>${users.map((u) => userRow(u, esc, withAccess)).join('')}</tbody></table></div>`;
}

/** 定義と、確認できていない範囲（常に出す）。 */
export function renderNotes(report, esc) {
  return `<details class="stv-scope" open><summary>${icon('rule', 'vertical-align:middle')} 定義と、確認できていない範囲</summary><ul class="stv-notes" aria-label="定義と、確認できていない範囲">${report.notes.map((n) => `<li>${icon('info')}${esc(n)}</li>`).join('')}</ul></details>`;
}
