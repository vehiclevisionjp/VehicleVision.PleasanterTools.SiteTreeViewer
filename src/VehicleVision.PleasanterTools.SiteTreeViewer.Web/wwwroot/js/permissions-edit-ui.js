// サイトの権限の編集（Issue #36）。ツリーの詳細欄に「権限の編集」の節を足す。書き込みが無効な環境では、何も出さない。
// 流れ: 編集 → プレビュー（サーバーが、現在の一覧を読み直して差分を反映した全体を作る）→ 確認 → 実行 → レイヤーの再読み込み。
import { executeWrite, getWriteStatus, previewWrite } from './lib/write-client.mjs';
import { BIT_DEFS, KIND_DEFS, addOptions, buildRequest, confirmText, emptyRows, isUnchanged, keyOf, renderPlan, renderRows, sumBits } from './lib/permissions-edit.mjs';

const OPERATION = 'site-permissions';

/**
 * @param {{box:HTMLElement, getJson:(path:string)=>Promise<any>, fetchFn:(url:string, init?:any)=>Promise<Response>, esc:(s:string)=>string, onChanged:()=>Promise<void>|void}} options
 */
export function initPermissionsEdit({ box, getJson, fetchFn, esc, onChanged }) {
  /** 書き込みの状態（最初の 1 回だけ読む。経路が無ければ無効）。 */
  let status = null;
  let statusPromise = null;
  let candidates = null;
  let ui = null; // { siteId, title, original, draft, inherits, holderId, plan, digest, request, message, busy, addType }
  let currentNode = null;

  function ensureStatus() {
    statusPromise ??= getWriteStatus(fetchFn).then((s) => { status = s; }, () => { status = { enabled: false, available: false, operations: [] }; });
    return statusPromise;
  }

  const supported = () => Boolean(status?.enabled && (status.operations ?? []).some((o) => o.key === OPERATION));

  async function ensureCandidates() {
    if (candidates) {
      return;
    }
    const [users, principals] = await Promise.all([getJson('api/users'), getJson('api/access/principals')]);
    candidates = { users, groups: principals.groups, depts: principals.depts };
  }

  /** 詳細欄の再描画のたびに呼ぶ。節を足す（無効な環境では何もしない）。 */
  async function mount(node) {
    currentNode = node;
    if (!node || node.virtual) {
      return;
    }
    await ensureStatus();
    if (!supported() || currentNode !== node || !box.querySelector('.stv-sections')) {
      return;
    }
    let section = box.querySelector('[data-section="perm-edit"]');
    if (!section) {
      section = document.createElement('section');
      section.dataset.section = 'perm-edit';
      box.querySelector('.stv-sections').append(section);
    }
    draw(section);
  }

  function section() {
    return box.querySelector('[data-section="perm-edit"]');
  }

  function draw(el = section()) {
    if (!el || !currentNode) {
      return;
    }
    let html = '<h3>権限の編集</h3>';
    if (!status.available) {
      html += `<p class="stv-note">${esc(status.message ?? '書き込みの資格情報を決められないため、編集できない。')}</p>`;
    } else if (!ui || ui.siteId !== currentNode.id) {
      html += '<p class="stv-note">このサイトの権限の行を、追加・削除・変更します。実行の前に、変更内容と影響をプレビューで確認します。</p>'
        + `<button type="button" class="vv-btn vv-btn-sm" data-perm-start><span class="material-symbols-rounded" aria-hidden="true">edit</span> 権限を編集</button>`;
    } else {
      html += editorHtml();
    }
    el.innerHTML = html;
  }

  function editorHtml() {
    const message = ui.message ? `<div class="vv-alert ${ui.messageOk ? 'vv-alert-success' : 'vv-alert-danger'}" role="${ui.messageOk ? 'status' : 'alert'}">${esc(ui.message)}</div>` : '';
    if (ui.loading) {
      return '<p class="stv-note" role="status">現在の権限を読み込み中</p>';
    }
    if (ui.inherits) {
      return `${message}<p class="stv-note">このサイトは、ID ${esc(ui.holderId)} のサイトの権限を承継しているため、ここでは編集できない。承継元で編集するか、承継を切断すること。</p>`
        + '<button type="button" class="vv-btn vv-btn-sm" data-perm-cancel>閉じる</button>';
    }
    const types = KIND_DEFS.map((k) => `<option value="${k.type}"${ui.addType === k.type ? ' selected' : ''}>${esc(k.label)}</option>`).join('');
    const options = addOptions(ui.addType, candidates, ui.draft).map((o) => `<option value="${o.id}">${esc(o.text)}</option>`).join('');
    const unreadable = ui.unreadable ? `<div class="vv-alert vv-alert-danger" role="alert">相手を解釈できない権限の行が ${esc(ui.unreadable)} 件ある。実行できない。</div>` : '';
    return `${message}${unreadable}${renderRows(ui.draft, ui.original, candidates, esc)}`
      + `<div class="stv-access-form stv-perm-add"><label>追加する相手の種類 <select class="vv-select" data-perm-type>${types}</select></label>`
      + `<label>相手 <select class="vv-select" data-perm-target><option value="">選択してください</option>${options}</select></label>`
      + '<button type="button" class="vv-btn vv-btn-sm" data-perm-add><span class="material-symbols-rounded" aria-hidden="true">add</span> 行を追加</button></div>'
      + `<div class="stv-perm-actions"><button type="button" class="vv-btn vv-btn-sm vv-btn-secondary" data-perm-preview${ui.busy ? ' disabled' : ''}><span class="material-symbols-rounded" aria-hidden="true">preview</span> プレビュー</button>`
      + ` <button type="button" class="vv-btn vv-btn-sm" data-perm-cancel>閉じる</button></div>`
      + (ui.plan ? `${renderPlan(ui.plan, esc)}${ui.plan.executable ? `<button type="button" class="vv-btn vv-btn-sm vv-btn-primary" data-perm-execute${ui.busy ? ' disabled' : ''}><span class="material-symbols-rounded" aria-hidden="true">check</span> 変更を実行</button>` : ''}` : '');
  }

  async function start() {
    const id = currentNode.id;
    ui = { siteId: id, loading: true, draft: [], original: [], addType: 'user', plan: null, message: '' };
    draw();
    try {
      await ensureCandidates();
      const current = await getJson(`api/write/site-permissions/current?siteId=${encodeURIComponent(id)}`);
      ui.original = current.rows.map((r) => ({ type: r.type, id: r.id, bits: r.bits }));
      ui.draft = ui.original.map((r) => ({ ...r }));
      ui.inherits = current.inherits;
      ui.holderId = current.holderId;
      ui.unreadable = current.unreadable;
    } catch (error) {
      ui.message = `現在の権限を読めませんでした: ${error.message}`;
      ui.messageOk = false;
      ui.inherits = false;
    }
    ui.loading = false;
    draw();
  }

  async function preview() {
    const empty = emptyRows(ui.draft);
    if (empty.length > 0) {
      ui.message = '権限の種類を 1 つも選んでいない行がある。種類を選ぶか、行を削除すること。';
      ui.messageOk = false;
      ui.plan = null;
      draw();
      return;
    }
    ui.request = buildRequest(ui.siteId, ui.original, ui.draft);
    if (isUnchanged(ui.request)) {
      ui.message = '変更がない。';
      ui.messageOk = false;
      ui.plan = null;
      draw();
      return;
    }
    ui.busy = true;
    ui.message = '';
    draw();
    const result = await previewWrite(fetchFn, OPERATION, ui.request);
    ui.busy = false;
    if (result.ok) {
      ui.plan = result.plan;
      ui.digest = result.plan.digest;
    } else {
      ui.plan = null;
      ui.message = result.message;
      ui.messageOk = false;
    }
    draw();
  }

  async function execute() {
    if (!ui?.plan?.executable || !window.confirm(confirmText(ui.plan))) {
      return;
    }
    ui.busy = true;
    draw();
    const result = await executeWrite(fetchFn, OPERATION, ui.request, ui.digest);
    ui.busy = false;
    if (result.ok) {
      const siteId = ui.siteId;
      ui = { siteId, message: '権限を変更しました。', messageOk: true, loading: true, draft: [], original: [], addType: 'user', plan: null };
      draw();
      await onChanged();
      await start();
      ui.message = '権限を変更しました。';
      ui.messageOk = true;
    } else {
      ui.plan = null;
      ui.message = result.retryPreview
        ? `${result.message} 変更をやり直してください（プレビューの後に、ほかの操作で権限が変わった可能性があります）。`
        : result.message;
      ui.messageOk = false;
      if (result.retryPreview) {
        // 最新の一覧を読み直して、編集をやり直せるようにする
        const keep = ui.message;
        await start();
        ui.message = keep;
        ui.messageOk = false;
      }
    }
    draw();
  }

  box.addEventListener('click', (e) => {
    const t = e.target.closest('button');
    if (!t || !section()?.contains(t)) {
      return;
    }
    if (t.hasAttribute('data-perm-start')) {
      start();
    } else if (t.hasAttribute('data-perm-cancel')) {
      ui = null;
      draw();
    } else if (t.hasAttribute('data-perm-remove')) {
      ui.draft.splice(Number(t.dataset.permRemove), 1);
      ui.plan = null;
      draw();
    } else if (t.hasAttribute('data-perm-add')) {
      const select = section().querySelector('[data-perm-target]');
      if (select.value !== '') {
        const row = { type: ui.addType, id: Number(select.value), bits: 1 };
        if (!ui.draft.some((r) => keyOf(r) === keyOf(row))) {
          ui.draft.push(row);
        }
        ui.plan = null;
        draw();
      }
    } else if (t.hasAttribute('data-perm-preview')) {
      preview();
    } else if (t.hasAttribute('data-perm-execute')) {
      execute();
    }
  });

  box.addEventListener('change', (e) => {
    const el = e.target;
    if (!section()?.contains(el) || !ui) {
      return;
    }
    if (el.hasAttribute('data-perm-bit')) {
      const row = ui.draft[Number(el.dataset.permRow)];
      const bits = BIT_DEFS.map(([bit]) => bit).filter((bit) => (bit === Number(el.dataset.permBit) ? el.checked : (row.bits & bit) === bit));
      row.bits = sumBits(bits);
      ui.plan = null;
      draw();
    } else if (el.hasAttribute('data-perm-type')) {
      ui.addType = el.value;
      draw();
    }
  });

  return { mount };
}
