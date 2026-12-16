// アカウント画面（方式 2）。自分の設定・端末・パスキー・管理者の管理。相対 URL なので、サブパスの下でも動く。
import { createCredential, passkeysSupported } from '../login/webauthn.js';

const API = '../auth/password/';
const el = (id) => document.getElementById(id);
const messageBox = el('message');
const noticeBox = el('notice');

const errors = {
  'current-password-rejected': '現在のパスワードが違います。',
  'password-too-short': 'パスワードは 12 文字以上にしてください。',
  'password-too-long': 'パスワードが長すぎます。',
  'password-too-weak': 'パスワードにログイン ID を含めない・同じ文字ばかりにしないでください。',
  'login-id-invalid': 'ログイン ID を入力してください（100 文字以内）。',
  'login-id-exists': 'そのログイン ID はすでにあります。一覧の「招待を出し直す」を使ってください。',
  'totp-code-mismatch': '6 桁の数字が違います。',
  'two-factor-required': '2 要素認証は必須の設定なので、解除できません。',
  'two-factor-disabled': '2 要素認証の登録は無効になっています。',
  'enrollment-restart-required': '登録の途中で時間が過ぎました。最初からやり直してください。',
  'last-administrator': '最後の管理者は止められません。',
  'cannot-disable-self': '自分自身は止められません。',
  locked: '失敗が続いたため、しばらく操作できません。',
};

const say = (text, kind = 'notice') => {
  const target = kind === 'notice' ? noticeBox : messageBox;
  (kind === 'notice' ? messageBox : noticeBox).hidden = true;
  target.textContent = text;
  target.hidden = false;
  target.scrollIntoView({ block: 'nearest' });
};
const fail = (r) => say(r.status === 429 ? '試行が多すぎます。しばらくしてからもう一度お試しください。' : errors[r.data.error] || r.data.code || 'うまくいきませんでした。', 'error');

async function call(path, method = 'GET', body = undefined) {
  const response = await fetch(API + path, {
    method,
    headers: { Accept: 'application/json', ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}) },
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });
  if (response.status === 401 && method === 'GET') {
    location.replace('../login/');
  }
  let data = {};
  try {
    data = await response.json();
  } catch {
    /* 本文なし */
  }
  return { ok: response.ok, status: response.status, data };
}

const fmt = (value) => (value ? new Date(value).toLocaleString('ja-JP') : '—');
const viaLabel = { password: 'パスワード', passkey: 'パスキー', pleasanter: 'Pleasanter' };
const li = (html, ...buttons) => {
  const item = document.createElement('li');
  const text = document.createElement('span');
  text.innerHTML = html;
  item.append(text, ...buttons);
  return item;
};
const esc = (text) => String(text ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const mini = (label, handler) => {
  const b = document.createElement('button');
  b.type = 'button';
  b.className = 'mini';
  b.textContent = label;
  b.addEventListener('click', handler);
  return b;
};

let me;
async function loadMe() {
  const r = await call('me');
  if (!r.ok) {
    return;
  }
  me = r.data;
  el('me-login').textContent = me.loginId;
  el('me-via').textContent = viaLabel[me.via] || me.via;
  el('me-totp').textContent = me.totpEnabled ? '登録済み' : '未登録';
  el('me-codes').textContent = me.totpEnabled ? `（未使用の復旧コード ${me.recoveryCodesLeft} 個）` : '';
  el('totp-panel').hidden = me.twoFactor === 'Disabled';
  el('totp-disable').hidden = me.twoFactor === 'Required' || !me.totpEnabled;
  el('passkey-panel').hidden = !(me.passkey && passkeysSupported());
}

async function loadSessions() {
  const r = await call('me/sessions');
  const list = el('session-list');
  list.replaceChildren();
  for (const s of r.data.sessions || []) {
    list.append(li(
      `${esc(viaLabel[s.via] || s.via)} ・ ${esc(s.ipAddress || '—')} ・ <span class="meta">${esc(s.userAgent || '')} ・ ${esc(fmt(s.createdAt))} 〜 ${esc(fmt(s.expiresAt))}</span>${s.current ? ' <strong>（この端末）</strong>' : ''}`,
      mini(s.current ? 'ログアウト' : '終わらせる', async () => {
        const d = await call(`me/sessions/${encodeURIComponent(s.handle)}/revoke`, 'POST', {});
        if (s.current) {
          location.replace('../login/');
          return;
        }
        d.ok ? loadSessions() : fail(d);
      }),
    ));
  }
}

async function loadUsers() {
  const r = await call('users');
  const list = el('user-list');
  list.replaceChildren();
  for (const u of r.data.users || []) {
    const state = [u.isDisabled ? '停止中' : '', u.locked ? '締め出し中' : '', u.invitationPending ? '招待中' : '', u.totpEnabled ? '2 要素あり' : ''].filter(Boolean).join(' ・ ');
    const buttons = [mini('招待を出し直す', () => reinvite(u))];
    if (u.locked) {
      buttons.push(mini('締め出しを解く', async () => (await call(`users/${u.id}/unlock`, 'POST', {})).ok && loadUsers()));
    }
    if (u.id !== me.id && u.totpEnabled) {
      buttons.push(mini('2 要素を解除', async () => {
        if (confirm(`${u.loginId} の 2 要素認証を解除します（ログイン中の端末も終わります）。よろしいですか？`)) {
          const d = await call(`users/${u.id}/totp/reset`, 'POST', {});
          d.ok ? loadUsers() : fail(d);
        }
      }));
    }
    if (u.id !== me.id) {
      buttons.push(mini(u.isDisabled ? '有効にする' : '止める', async () => {
        const d = await call(`users/${u.id}/${u.isDisabled ? 'enable' : 'disable'}`, 'POST', {});
        d.ok ? loadUsers() : fail(d);
      }));
    }
    list.append(li(`<strong>${esc(u.loginId)}</strong> <span class="meta">${esc(state)} ・ 最終ログイン ${esc(fmt(u.lastLoginAt))}</span>`, ...buttons));
  }
}

function showInvitation(result) {
  const url = new URL('../login/', location.href);
  url.hash = 'invite=' + result.invitation.token;
  el('invite-url').textContent = url.href;
  el('invite-result').hidden = false;
}

async function reinvite(u) {
  const r = await call(`users/${u.id}/invite`, 'POST', {});
  r.ok ? showInvitation(r.data) : fail(r);
  loadUsers();
}

async function loadPasskeys() {
  if (el('passkey-panel').hidden) {
    return;
  }
  const r = await call('me/passkeys');
  const list = el('passkey-list');
  list.replaceChildren();
  for (const p of r.data.passkeys || []) {
    list.append(li(
      `<strong>${esc(p.name)}</strong> <span class="meta">登録 ${esc(fmt(p.createdAt))} ・ 最終使用 ${esc(fmt(p.lastUsedAt))}</span>`,
      mini('削除', async () => {
        const password = prompt('現在のパスワードを入力してください');
        if (!password) {
          return;
        }
        const d = await call(`me/passkeys/${p.id}/remove`, 'POST', { password });
        d.ok ? loadPasskeys() : fail(d);
      }),
    ));
  }
}

el('password-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const f = new FormData(event.target);
  const r = await call('me/password', 'POST', { currentPassword: f.get('currentPassword'), newPassword: f.get('newPassword') });
  event.target.reset();
  r.ok ? (say('パスワードを変更しました。他の端末のログインは終わりました。'), loadSessions()) : fail(r);
});

el('totp-begin-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const r = await call('me/totp/begin', 'POST', { password: new FormData(event.target).get('password') });
  event.target.reset();
  if (!r.ok) {
    fail(r);
    return;
  }
  el('totp-secret').textContent = r.data.secret;
  el('totp-uri').textContent = r.data.uri;
  el('totp-codes').hidden = true;
  el('totp-enroll').hidden = false;
});
el('totp-complete-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const r = await call('me/totp/complete', 'POST', { code: new FormData(event.target).get('code') });
  event.target.reset();
  if (!r.ok) {
    fail(r);
    return;
  }
  el('totp-enroll').hidden = true;
  el('totp-codes-list').textContent = r.data.recoveryCodes.join('\n');
  el('totp-codes').hidden = false;
  el('totp-codes').scrollIntoView({ block: 'center' });
  say('2 要素認証を登録しました。');
  loadMe();
});
el('totp-disable').addEventListener('click', async () => {
  const password = el('totp-begin-form').elements.password.value;
  if (!password) {
    say('現在のパスワードを入力してください。', 'error');
    return;
  }
  const r = await call('me/totp/disable', 'POST', { password });
  el('totp-begin-form').reset();
  r.ok ? (say('2 要素認証を解除しました。'), loadMe()) : fail(r);
});

el('passkey-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const f = new FormData(event.target);
  try {
    const begin = await call('me/passkeys/begin', 'POST', { password: f.get('password') });
    if (!begin.ok) {
      fail(begin);
      return;
    }
    const credential = await createCredential(begin.data);
    const done = await call('me/passkeys/complete', 'POST', { credential, name: f.get('name') || null });
    event.target.reset();
    done.ok ? (say('パスキーを追加しました。'), loadPasskeys()) : fail(done);
  } catch {
    say('パスキーを追加できませんでした（取り消した・この端末が対応していない）。', 'error');
  }
});

el('invite-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const r = await call('users', 'POST', { loginId: new FormData(event.target).get('loginId') });
  if (!r.ok) {
    fail(r);
    return;
  }
  event.target.reset();
  showInvitation(r.data);
  loadUsers();
});

await loadMe();
if (me) {
  await Promise.all([loadSessions(), loadUsers(), loadPasskeys()]);
}
