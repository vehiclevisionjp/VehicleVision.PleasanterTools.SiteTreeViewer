// ログイン画面。有効な方式（/auth/methods）だけを出す。相対 URL なので、リバースプロキシのサブパスの下でも動く。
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

  for (const method of info.methods) {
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

  // 戻り先が使える構成で、1 つの方式だけが有効なら、そのまま Pleasanter のログインへ進む（エラーで戻ったときは止まる）
  const only = info.methods.length === 1 ? info.methods[0] : null;
  if (only && only.returnSupported && !error) {
    location.replace('../' + withNext(only.startPath));
  }
})();
