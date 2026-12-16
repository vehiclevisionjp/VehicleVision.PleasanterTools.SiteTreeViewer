// 権限の承継の切断・復活（Issue #35）。ツリーの詳細欄に「承継」の節を足す。書き込みが無効な環境では、何も出さない。
// 流れ: 操作を選ぶ → プレビュー → 確認 → 実行 → レイヤーの再読み込み。
import { executeWrite, getWriteStatus, previewWrite } from './lib/write-client.mjs';
import { MODES, buildDisconnect, buildReconnect, candidateOptions, confirmText, describeHolder } from './lib/inherit.mjs';
import { renderPlan } from './lib/permissions-edit.mjs';

const OPERATION = 'inherit-permission';

/**
 * @param {{box:HTMLElement, getJson:(path:string)=>Promise<any>, fetchFn:(url:string, init?:any)=>Promise<Response>, esc:(s:string)=>string, onChanged:()=>Promise<void>|void}} options
 */
export function initInherit({ box, getJson, fetchFn, esc, onChanged }) {
  let status = null;
  let statusPromise = null;
  let currentNode = null;
  let ui = null; // { siteId, view, mode, holderId, plan, digest, request, message, messageOk, busy, loading }

  function ensureStatus() {
    statusPromise ??= getWriteStatus(fetchFn).then((s) => { status = s; }, () => { status = { enabled: false, available: false, operations: [] }; });
    return statusPromise;
  }

  const supported = () => Boolean(status?.enabled && (status.operations ?? []).some((o) => o.key === OPERATION));
  const section = () => box.querySelector('[data-section="inherit"]');

  async function mount(node) {
    currentNode = node;
    if (!node || node.virtual) {
      return;
    }
    await ensureStatus();
    if (!supported() || currentNode !== node || !box.querySelector('.stv-sections')) {
      return;
    }
    let el = section();
    if (!el) {
      el = document.createElement('section');
      el.dataset.section = 'inherit';
      box.querySelector('.stv-sections').append(el);
    }
    draw(el);
  }

  function draw(el = section()) {
    if (!el || !currentNode) {
      return;
    }
    let html = '<h3>権限の承継</h3>';
    if (!status.available) {
      html += `<p class="stv-note">${esc(status.message ?? '書き込みの資格情報を決められないため、変更できない。')}</p>`;
    } else if (!ui || ui.siteId !== currentNode.id) {
      html += '<p class="stv-note">権限の承継を、切断する（個別の権限にする）、または承継元を指定して復活します。実行の前に、変更内容と影響をプレビューで確認します。</p>'
        + '<button type="button" class="vv-btn vv-btn-sm" data-inh-start><span class="material-symbols-rounded" aria-hidden="true">account_tree</span> 承継を変更</button>';
    } else {
      html += body();
    }
    el.innerHTML = html;
  }

  function body() {
    const message = ui.message ? `<div class="vv-alert ${ui.messageOk ? 'vv-alert-success' : 'vv-alert-danger'}" role="${ui.messageOk ? 'status' : 'alert'}">${esc(ui.message)}</div>` : '';
    if (ui.loading) {
      return '<p class="stv-note" role="status">承継の状態を読み込み中</p>';
    }
    if (!ui.view) {
      return `${message}<button type="button" class="vv-btn vv-btn-sm" data-inh-cancel>閉じる</button>`;
    }
    const v = ui.view;
    let controls;
    if (v.inherits) {
      const modes = MODES.map((m) => `<label class="stv-inh-mode"><input type="radio" name="inh-mode" value="${m.value}" data-inh-mode${ui.mode === m.value ? ' checked' : ''}> ${esc(m.label)}</label>`).join('');
      controls = `<fieldset class="stv-inh-group"><legend>承継を切断する</legend>${modes}`
        + '<button type="button" class="vv-btn vv-btn-sm vv-btn-secondary" data-inh-preview="disconnect"><span class="material-symbols-rounded" aria-hidden="true">link_off</span> 切断をプレビュー</button></fieldset>';
    } else {
      controls = '';
    }
    const options = candidateOptions(v.candidates, esc);
    const label = v.inherits ? '承継元を付け替える' : '承継を復活する（承継元を指定）';
    controls += `<fieldset class="stv-inh-group"><legend>${label}</legend>`
      + `<label>承継元のサイト <select class="vv-select" data-inh-holder><option value="">選択してください</option>${options}</select></label>`
      + `<button type="button" class="vv-btn vv-btn-sm vv-btn-secondary" data-inh-preview="reconnect"><span class="material-symbols-rounded" aria-hidden="true">link</span> 復活をプレビュー</button></fieldset>`;
    const execute = ui.plan?.executable
      ? `<button type="button" class="vv-btn vv-btn-sm vv-btn-primary" data-inh-execute${ui.busy ? ' disabled' : ''}><span class="material-symbols-rounded" aria-hidden="true">check</span> 変更を実行</button>`
      : '';
    return `${message}<p class="stv-note">${esc(describeHolder(v))}</p>${controls}`
      + '<div class="stv-perm-actions"><button type="button" class="vv-btn vv-btn-sm" data-inh-cancel>閉じる</button></div>'
      + (ui.plan ? `${renderPlan(ui.plan, esc)}${execute}` : '');
  }

  async function start(keepMessage = null) {
    const id = currentNode.id;
    ui = { siteId: id, loading: true, mode: 'copy', holderId: '', plan: null, message: '' };
    draw();
    try {
      ui.view = await getJson(`api/write/inherit-permission/current?siteId=${encodeURIComponent(id)}`);
    } catch (error) {
      ui.message = `承継の状態を読めませんでした: ${error.message}`;
      ui.messageOk = false;
    }
    ui.loading = false;
    if (keepMessage) {
      ui.message = keepMessage.text;
      ui.messageOk = keepMessage.ok;
    }
    draw();
  }

  async function preview(kind) {
    if (kind === 'reconnect' && !ui.holderId) {
      ui.message = '承継元のサイトを選択すること。';
      ui.messageOk = false;
      ui.plan = null;
      draw();
      return;
    }
    ui.request = kind === 'disconnect' ? buildDisconnect(ui.siteId, ui.mode) : buildReconnect(ui.siteId, ui.holderId);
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
      ui.plan = null;
      draw();
      await onChanged();
      await start({ text: '承継を変更しました。', ok: true });
    } else {
      const text = result.retryPreview
        ? `${result.message} 操作をやり直してください（プレビューの後に、ほかの操作で権限が変わった可能性があります）。`
        : result.message;
      await start({ text, ok: false });
    }
  }

  box.addEventListener('click', (e) => {
    const t = e.target.closest('button');
    if (!t || !section()?.contains(t)) {
      return;
    }
    if (t.hasAttribute('data-inh-start')) {
      start();
    } else if (t.hasAttribute('data-inh-cancel')) {
      ui = null;
      draw();
    } else if (t.hasAttribute('data-inh-preview')) {
      preview(t.dataset.inhPreview);
    } else if (t.hasAttribute('data-inh-execute')) {
      execute();
    }
  });

  box.addEventListener('change', (e) => {
    const el = e.target;
    if (!section()?.contains(el) || !ui) {
      return;
    }
    if (el.hasAttribute('data-inh-mode')) {
      ui.mode = el.value;
      ui.plan = null;
      draw();
    } else if (el.hasAttribute('data-inh-holder')) {
      ui.holderId = el.value;
      ui.plan = null;
      draw();
      const select = section().querySelector('[data-inh-holder]');
      if (select) {
        select.value = ui.holderId;
      }
    }
  });

  return { mount };
}
