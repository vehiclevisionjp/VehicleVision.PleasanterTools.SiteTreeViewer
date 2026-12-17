// アクセスの逆引きビュー（#access）。利用者・組織・グループを選び、アクセスできるサイトを一覧にする（Issue #9）。
// 評価はサーバー側。ここは、選択と表示だけ。
import { TARGET_TYPES, renderReverse, renderScope } from './lib/access.mjs';

/**
 * @param {{getJson:(path:string)=>Promise<any>, esc:(s:string)=>string, openSite:(id:number)=>void}} options
 */
export function initAccess({ getJson, esc, openSite }) {
  const root = document.getElementById('access');
  const ui = { type: 'user', id: '', kind: '', query: '', principals: null, users: null, result: null, loaded: false, message: '' };

  async function ensure() {
    if (ui.loaded) {
      return;
    }
    ui.loaded = true;
    try {
      const [users, principals, scope] = await Promise.all([getJson('api/users'), getJson('api/access/principals'), getJson('api/access/scope')]);
      ui.users = users;
      ui.principals = principals;
      ui.scope = scope;
    } catch (error) {
      ui.loaded = false;
      ui.message = `読み込みに失敗しました: ${error.message}`;
    }
  }

  function options() {
    if (ui.type === 'user') {
      return (ui.users ?? []).map((u) => ({ id: u.userId, text: `${u.name}（${u.loginId}）${u.deptName ? ` / ${u.deptName}` : ''}${u.disabled ? ' [無効]' : ''}` }));
    }
    if (ui.type === 'dept') {
      return (ui.principals?.depts ?? []).map((d) => ({ id: d.deptId, text: `${d.deptName}（${d.members} 人）${d.disabled ? ' [無効]' : ''}` }));
    }
    return (ui.principals?.groups ?? []).map((g) => ({ id: g.groupId, text: `${g.groupName}${g.disabled ? ' [無効]' : ''}` }));
  }

  function draw() {
    const types = TARGET_TYPES.map((t) => `<label class="stv-radio"><input type="radio" name="access-type" value="${t.id}"${ui.type === t.id ? ' checked' : ''}><span class="material-symbols-rounded" aria-hidden="true">${esc(t.icon)}</span>${esc(t.label)}</label>`).join('');
    const opts = options().map((o) => `<option value="${o.id}"${String(o.id) === String(ui.id) ? ' selected' : ''}>${esc(o.text)}</option>`).join('');
    const kinds = [['', 'すべて'], ['self', '本人'], ['dept', '組織'], ['group', 'グループ'], ['nested', '入れ子のグループ'], ['all', '全ユーザー']]
      .map(([v, t]) => `<option value="${v}"${ui.kind === v ? ' selected' : ''}>${t}</option>`).join('');
    const controls = `<div class="stv-access-form"><fieldset class="stv-access-types"><legend class="visually-hidden">対象の種類</legend>${types}</fieldset>`
      + `<label>対象 <select class="vv-select" id="access-target"><option value="">選択してください</option>${opts}</select></label>`
      + (ui.result ? `<label>理由 <select class="vv-select" id="access-kind">${kinds}</select></label><label class="stv-search"><span class="material-symbols-rounded" aria-hidden="true">search</span><span class="visually-hidden">サイトの絞り込み</span><input class="vv-input" id="access-query" type="search" placeholder="サイト名・ID" value="${esc(ui.query)}" autocomplete="off"></label>` : '')
      + '</div>';
    const message = ui.message ? `<div class="vv-alert vv-alert-danger" role="alert">${esc(ui.message)}</div>` : '';
    const body = ui.result ? `<div id="access-result">${renderReverse(ui.result, esc, { kind: ui.kind, query: ui.query })}</div>` : '<p class="stv-detail-empty" role="status">対象を選ぶと、アクセスできるサイトを出します。</p>';
    const scope = ui.scope ? renderScope(ui.scope, esc) : '';
    root.innerHTML = `${controls}${message}${body}${scope}`;
  }

  async function select() {
    ui.message = '';
    ui.result = null;
    if (ui.id === '') {
      draw();
      return;
    }
    try {
      ui.result = await getJson(`api/access/reverse?type=${encodeURIComponent(ui.type)}&id=${encodeURIComponent(ui.id)}`);
    } catch (error) {
      ui.message = `逆引きに失敗しました: ${error.message}`;
    }
    draw();
  }

  root.addEventListener('change', (e) => {
    if (e.target.name === 'access-type') {
      ui.type = e.target.value;
      ui.id = '';
      ui.kind = '';
      ui.result = null;
      draw();
    } else if (e.target.id === 'access-target') {
      ui.id = e.target.value;
      ui.kind = '';
      select();
    } else if (e.target.id === 'access-kind') {
      ui.kind = e.target.value;
      refreshResult();
    }
  });
  root.addEventListener('input', (e) => {
    if (e.target.id === 'access-query') {
      ui.query = e.target.value;
      refreshResult();
    }
  });
  root.addEventListener('click', (e) => {
    const open = e.target.closest('[data-open]');
    if (open) {
      openSite(Number(open.dataset.open));
    }
  });

  // 入力欄の再描画で、フォーカスを失わないよう、結果の部分だけを差し替える
  function refreshResult() {
    const box = document.getElementById('access-result');
    if (box && ui.result) {
      box.innerHTML = renderReverse(ui.result, esc, { kind: ui.kind, query: ui.query });
    }
  }

  return {
    // 組織・グループのビューから、対象を選んだ状態で開く
    async open(type, id) {
      await ensure();
      ui.type = type;
      ui.id = String(id);
      ui.kind = '';
      ui.query = '';
      await select();
    },
    async show() {
      await ensure();
      draw();
    },
    /** 利用者の使用状況のビューから、その利用者の逆引きを開く。 */
    async showUser(userId) {
      await ensure();
      ui.type = 'user';
      ui.id = String(userId);
      ui.kind = '';
      await select();
    },
  };
}
