// サイトの移動（#34）の画面。サイトの詳細に「移動」の節を出し、ダイアログで、移動先の選択 → プレビュー → 確認 → 実行 → ツリーの更新を行う。
// 書き込みが無効な環境（/api/write/status が 404）では、何も出さない。API キー・クッキーは、サーバー側だけが持つ。判定は lib/move.mjs（node テストあり）。
import { getWriteStatus, previewWrite, executeWrite } from './lib/write-client.mjs';
import { MOVE_OPERATION, candidateLabel, moveCandidates, moveOffered, moveRequest, renderMovePlan } from './lib/move.mjs';
import { withTenant } from './lib/access.mjs';

const icon = (name) => `<span class="material-symbols-rounded" aria-hidden="true">${name}</span>`;

/**
 * @param {{state:object, esc:(s:string)=>string, getTenantId:()=>string|null, reloadTree:(selectId:number)=>Promise<void>, onReady:()=>void}} options
 *   state: app.js の状態（tree・selected を読むだけ）。reloadTree: 移動の後に、ツリーを読み直して、サイトを選び直す。onReady: 書き込みの状態が分かったとき（詳細を描き直す）
 */
export function initMove({ state, esc, getTenantId, reloadTree, onReady }) {
  let status = null; // /api/write/status の結果。null は、確認中
  let dialog = null;
  const ui = { siteId: null, parentId: null, plan: null, busy: false, done: false, message: '', error: '' };

  const fetchFn = (url, init) => fetch(withTenant(url, getTenantId()), init);

  (async () => {
    try {
      status = await getWriteStatus(fetchFn);
    } catch {
      status = { enabled: false, available: false, operations: [] };
    }
    onReady();
  })();

  /** サイトの詳細に足す「移動」の節（書き込みが無効なら空）。 */
  function sectionHtml(node) {
    if (!moveOffered(status) || node.virtual) {
      return '';
    }
    if (!status.available) {
      return `<section data-section="move"><h3>移動</h3><p class="stv-note">${esc(status.message ?? '書き込みは、いまは使えない。')}</p></section>`;
    }
    return `<section data-section="move"><h3>移動</h3><p class="stv-note">このサイトを、別の親（またはサイトトップ）の下へ移動する。移動しても、権限・承継は変わらない。</p><button type="button" class="vv-btn vv-btn-sm" data-move-site="${node.id}">${icon('drive_file_move')} 移動…</button></section>`;
  }

  document.getElementById('detail')?.addEventListener('click', (e) => {
    const button = e.target.closest('[data-move-site]');
    if (button) {
      open(Number(button.dataset.moveSite));
    }
  });

  function ensureDialog() {
    if (dialog) {
      return;
    }
    dialog = document.createElement('dialog');
    dialog.className = 'vv-dialog stv-move-dialog';
    dialog.setAttribute('aria-labelledby', 'move-title');
    dialog.addEventListener('click', onClick);
    dialog.addEventListener('change', onChange);
    document.body.appendChild(dialog);
  }

  function open(siteId) {
    ensureDialog();
    Object.assign(ui, { siteId, parentId: null, plan: null, busy: false, done: false, message: '', error: '' });
    draw();
    if (!dialog.open) {
      dialog.showModal();
    }
  }

  function draw() {
    const node = state.tree.nodes.get(ui.siteId);
    const candidates = node ? moveCandidates(state.tree, ui.siteId) : [];
    const options = candidates
      .map((c) => `<option value="${c.id}"${c.current ? ' disabled' : ''}${String(c.id) === String(ui.parentId) ? ' selected' : ''}>${esc(candidateLabel(c))}</option>`)
      .join('');
    const canPreview = ui.parentId !== null && !ui.busy && !ui.done;
    const canExecute = Boolean(ui.plan?.executable) && !ui.busy && !ui.done;
    dialog.innerHTML = `
      <div class="vv-dialog-head"><h2 id="move-title">${icon('drive_file_move')} サイトの移動</h2></div>
      <div class="vv-dialog-body">
        <p class="stv-move-target"><strong>移動するサイト</strong>: ${esc(node?.title ?? '')}（ID ${Number(ui.siteId)}）</p>
        <label class="stv-move-field"><span>移動先（フォルダとサイトトップだけ。移動するサイトとその配下は選べない）</span>
          <select class="vv-select" id="move-parent" ${ui.done ? 'disabled' : ''}><option value=""${ui.parentId === null ? ' selected' : ''} disabled>選択</option>${options}</select>
        </label>
        <div class="stv-move-actions"><button type="button" class="vv-btn vv-btn-secondary" data-move="preview" ${canPreview ? '' : 'disabled'}>${icon('preview')} プレビュー</button></div>
        <div class="stv-move-plan" aria-live="polite">${ui.plan ? renderMovePlan(ui.plan, esc) : ''}</div>
        ${ui.error ? `<div class="vv-alert vv-alert-danger" role="alert"><div><span class="vv-alert-title">エラー</span><p>${esc(ui.error)}</p></div></div>` : ''}
        ${ui.message ? `<div class="vv-alert vv-alert-success" role="status"><div><span class="vv-alert-title">成功</span><p>${esc(ui.message)}</p></div></div>` : ''}
      </div>
      <div class="vv-dialog-foot">
        <button type="button" class="vv-btn vv-btn-secondary" data-move="close">${icon('close')} ${ui.done ? '閉じる' : 'キャンセル'}</button>
        <button type="button" class="vv-btn vv-btn-primary" data-move="execute" ${canExecute ? '' : 'disabled'}>${icon('check')} 移動を実行</button>
      </div>`;
  }

  function onChange(e) {
    if (e.target.id === 'move-parent') {
      // 移動先を変えたら、確認済みのプレビューは無効（指紋が合わなくなるため、やり直す）
      ui.parentId = e.target.value === '' ? null : Number(e.target.value);
      ui.plan = null;
      ui.error = '';
      draw();
      dialog.querySelector('#move-parent')?.focus();
    }
  }

  async function onClick(e) {
    const action = e.target.closest('[data-move]')?.dataset.move;
    if (action === 'close') {
      dialog.close();
    } else if (action === 'preview') {
      await preview();
    } else if (action === 'execute') {
      await execute();
    }
  }

  async function preview() {
    ui.busy = true;
    ui.error = '';
    draw();
    try {
      const result = await previewWrite(fetchFn, MOVE_OPERATION, moveRequest(ui.siteId, ui.parentId));
      if (result.ok) {
        ui.plan = result.plan;
      } else {
        ui.plan = null;
        ui.error = result.message;
      }
    } catch {
      ui.plan = null;
      ui.error = 'プレビューを取得できなかった。通信の状態を確認すること。';
    }
    ui.busy = false;
    draw();
    dialog.querySelector('[data-move="execute"]:not([disabled])')?.focus();
  }

  async function execute() {
    ui.busy = true;
    ui.error = '';
    draw();
    try {
      const result = await executeWrite(fetchFn, MOVE_OPERATION, moveRequest(ui.siteId, ui.parentId), ui.plan.digest);
      if (result.ok) {
        ui.done = true;
        ui.message = '移動しました。ツリーを更新しています。';
        ui.busy = false;
        draw();
        await reloadTree(ui.siteId);
        ui.message = '移動しました。';
      } else {
        ui.error = result.retryPreview ? `${result.message} プレビューからやり直すこと。` : result.message;
        if (result.retryPreview) {
          ui.plan = null;
        }
      }
    } catch {
      ui.error = '実行の結果を確認できなかった。ツリーを読み込み直して、移動されたかを確かめること。';
    }
    ui.busy = false;
    draw();
  }

  return { sectionHtml };
}
