// ログイン画面。有効な方式（/auth/methods）だけを出す。相対 URL なので、リバースプロキシのサブパスの下でも動く。
import { getAssertion, passkeysSupported } from './webauthn.js';

(async () => {
  const params = new URLSearchParams(location.search);
  const next = params.get('next') || '';
  const error = params.get('error');
  const messages = {
    'not-logged-in': 'Pleasanter にログインしていません。先に Pleasanter にログインしてください。',
    forbidden: 'このアカウントでは使えません。テナント管理者のアカウントでログインしてください。',
    unavailable: 'ログインを確認できませんでした。しばらくしてからもう一度お試しください。',
    'saml-invalid': 'SAML のログインを確認できませんでした。もう一度お試しください。続く場合は管理者に連絡してください。',
    'saml-unknown-user': 'このアカウントは、本アプリの利用者として登録されていません。管理者に登録を依頼してください。',
    'saml-disabled': 'このアカウントは無効になっています。',
    'saml-forbidden': 'このアカウントでは、いまはログインできません。管理者に連絡してください。',
  };
  const apiErrors = {
    'invalid-credentials': 'ログイン ID・パスワード・コードのいずれかが違います（失敗が続くと、しばらく入れなくなります）。',
    'login-id-invalid': 'ログイン ID を入力してください（100 文字以内）。',
    'password-too-short': 'パスワードは 12 文字以上にしてください。',
    'password-too-long': 'パスワードが長すぎます。',
    'password-too-weak': 'パスワードにログイン ID を含めない・同じ文字ばかりにしないでください。',
    'setup-token-invalid': '初期設定のトークンが違います。',
    'setup-token-not-configured': '初期設定のトークンがサーバに設定されていません。運用手順書を確認してください。',
    'already-set-up': '最初の管理者はすでに作成済みです。',
    'invitation-invalid': '招待が無効か、期限が切れています。招いた人に出し直してもらってください。',
    'totp-code-mismatch': '6 桁の数字が違います。',
    'cross-site-rejected': '別のサイトからの要求は受け付けません。',
    locked: 'ログインの失敗が続いたため、しばらく入れません。',
  };
  const showError = (code, status) => {
    message.textContent = status === 429 ? '試行が多すぎます。しばらくしてからもう一度お試しください。' : apiErrors[code] || 'うまくいきませんでした。もう一度お試しください。';
    message.hidden = false;
  };
  const message = document.getElementById('message');
  if (error && messages[error]) {
    message.textContent = messages[error];
    message.hidden = false;
  }

  const box = document.getElementById('methods');
  let info;
  try {
    const response = await fetch('../auth/methods', { headers: { Accept: 'application/json' }, cache: 'no-store' });
    info = await response.json();
  } catch {
    message.textContent = messages.unavailable;
    message.hidden = false;
    return;
  }
  if (!info.enabled) {
    location.replace('../');
    return;
  }
  const withNext = (path) => (next ? `${path}?next=${encodeURIComponent(next)}` : path);

  // ---- 方式 2: ID とパスワード（TOTP・復旧コード・パスキー・初期設定・招待）----
  async function post(path, body) {
    const response = await fetch('../auth/password/' + path, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
      body: JSON.stringify(body || {}),
    });
    let data = {};
    try {
      data = await response.json();
    } catch {
      /* 本文なし */
    }
    return { ok: response.ok, status: response.status, data };
  }

  const el = (id) => document.getElementById(id);
  const finish = () => location.replace('..' + (next || '/'));
  const show = (...ids) => {
    for (const id of ['setup-form', 'password-form', 'code-form', 'enroll', 'recovery-codes', 'invite-form']) {
      el(id).hidden = !ids.includes(id);
    }
    message.hidden = true;
  };
  let recoveryMode = false;

  async function setupPassword() {
    el('password-form').addEventListener('submit', async (event) => {
      event.preventDefault();
      const form = new FormData(event.target);
      const r = await post('login', { loginId: form.get('loginId'), password: form.get('password') });
      event.target.reset();
      if (!r.ok) {
        showError(r.data.error, r.status);
        return;
      }
      await proceed(r.data.step);
    });

    el('code-form').addEventListener('submit', async (event) => {
      event.preventDefault();
      const code = new FormData(event.target).get('code');
      const r = await post(recoveryMode ? 'login/recovery' : 'login/totp', { code });
      event.target.reset();
      if (!r.ok) {
        showError(r.data.error, r.status);
        if (r.status === 401 && (r.data.error !== 'invalid-credentials')) {
          show('password-form');
        }
        return;
      }
      await proceed(r.data.step);
    });
    el('toggle-recovery').addEventListener('click', () => {
      recoveryMode = !recoveryMode;
      el('code-title').textContent = recoveryMode ? '復旧コード' : '認証コード';
      el('code-label').textContent = recoveryMode ? '登録時に控えた復旧コード（1 回だけ使えます）' : '認証アプリの 6 桁の数字';
      el('toggle-recovery').textContent = recoveryMode ? '認証アプリの数字を使う' : '復旧コードを使う';
    });

    let status;
    try {
      status = await (await fetch('../auth/password/status', { headers: { Accept: 'application/json' }, cache: 'no-store' })).json();
    } catch {
      message.textContent = messages.unavailable;
      message.hidden = false;
      return;
    }

    const invite = new URLSearchParams(location.hash.slice(1)).get('invite');
    if (invite) {
      show('invite-form');
      el('invite-form').addEventListener('submit', async (event) => {
        event.preventDefault();
        const r = await post('invitation/accept', { token: invite, password: new FormData(event.target).get('password') });
        if (!r.ok) {
          showError(r.data.error, r.status);
          return;
        }
        history.replaceState(null, '', location.pathname + location.search);
        el('notice').textContent = 'パスワードを決めました。ログインしてください。';
        el('notice').hidden = false;
        show('password-form');
      });
      return;
    }

    if (status.setupRequired) {
      el('setup-token-label').hidden = !status.setupTokenRequired;
      show('setup-form');
      el('setup-form').addEventListener('submit', async (event) => {
        event.preventDefault();
        const form = new FormData(event.target);
        const r = await post('setup', { loginId: form.get('loginId'), password: form.get('password'), setupToken: form.get('setupToken') || null });
        if (!r.ok) {
          showError(r.data.error, r.status);
          return;
        }
        el('notice').textContent = '最初の管理者を作成しました。ログインしてください。';
        el('notice').hidden = false;
        show('password-form');
      });
      return;
    }

    show('password-form');
  }

  async function proceed(step) {
    if (step === 'done') {
      finish();
    } else if (step === 'totp') {
      show('code-form');
    } else if (step === 'enroll') {
      const r = await post('me/totp/begin', {});
      if (!r.ok) {
        showError(r.data.error, r.status);
        show('password-form');
        return;
      }
      el('enroll-secret').textContent = r.data.secret;
      el('enroll-uri').textContent = r.data.uri;
      show('enroll');
    }
  }

  el('enroll-form').addEventListener('submit', async (event) => {
    event.preventDefault();
    const r = await post('me/totp/complete', { code: new FormData(event.target).get('code') });
    if (!r.ok) {
      showError(r.data.error, r.status);
      return;
    }
    el('recovery-list').textContent = r.data.recoveryCodes.join('\n');
    show('recovery-codes');
  });
  el('recovery-done').addEventListener('click', finish);

  async function signInWithPasskey() {
    try {
      const begin = await fetch('../auth/password/login/passkey/begin', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' });
      if (!begin.ok) {
        showError('invalid-credentials', begin.status);
        return;
      }
      const credential = await getAssertion(await begin.json());
      const r = await post('login/passkey/complete', { credential });
      if (!r.ok) {
        showError('invalid-credentials', r.status);
        return;
      }
      finish();
    } catch {
      showError('invalid-credentials', 0);
    }
  }


  for (const method of info.methods) {
    if (method.id === 'password') {
      await setupPassword();
      continue;
    }
    if (method.id === 'passkey') {
      if (passkeysSupported()) {
        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'btn secondary';
        button.textContent = method.label;
        button.addEventListener('click', signInWithPasskey);
        box.append(button);
      }
      continue;
    }
    const link = document.createElement('a');
    link.className = 'btn';
    link.textContent = method.label;
    link.href = '../' + withNext(method.startPath);
    box.append(link);

    if (method.id === 'pleasanter' && !method.returnSupported) {
      // 別のドメイン・ポートの Pleasanter。戻り先が使えないので、別のタブで開き、ログインの完了をこちらで確かめる
      link.target = '_blank';
      link.rel = 'noopener';
      link.addEventListener('click', () => poll(method));
    }
  }
  if (info.methods.length === 0) {
    message.textContent = 'ログインの方式が有効になっていません。管理者に連絡してください。';
    message.hidden = false;
  }

  // 戻り先が使えない構成では、Pleasanter にログインしたあと、このタブで続ける
  if (info.methods.some((m) => m.id === 'pleasanter' && !m.returnSupported)) {
    const again = document.createElement('a');
    again.className = 'btn secondary';
    again.textContent = 'Pleasanter にログイン済みの場合はこちら';
    again.href = '../' + withNext('auth/pleasanter/callback');
    box.append(again);
  }

  let polling = false;
  async function poll() {
    if (polling) {
      return;
    }
    polling = true;
    document.getElementById('wait').hidden = false;
    for (let i = 0; i < 60; i += 1) {
      await new Promise((resolve) => setTimeout(resolve, 3000));
      try {
        const response = await fetch('../auth/pleasanter/check', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
          body: '{}',
        });
        if (response.ok) {
          const result = await response.json();
          if (result.status === 'signedIn') {
            location.replace('..' + (next || '/'));
            return;
          }
          if (result.status === 'forbidden') {
            message.textContent = messages.forbidden;
            message.hidden = false;
            break;
          }
        } else if (response.status === 429) {
          break;
        }
      } catch {
        // 次の回で試す
      }
    }
    polling = false;
    document.getElementById('wait').hidden = true;
  }

  // 戻り先が使える構成で、Pleasanter か SAML のどちらか 1 つだけが有効なら、そのままそのログインへ進む（エラーで戻ったときは止まる。ID・パスワードとパスキーは画面で入力するので進まない）
  const only = info.methods.length === 1 ? info.methods[0] : null;
  if (only && (only.id === 'pleasanter' || only.id === 'saml') && only.returnSupported && !error) {
    location.replace('../' + withNext(only.startPath));
  }
})();
