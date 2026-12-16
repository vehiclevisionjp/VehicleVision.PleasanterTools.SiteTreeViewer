// スナップショットのビュー（#snapshot）。保存（ダウンロード）・読み込み（利用者が選んだファイル）・比較・差分の一覧・書き出し。
// 通信は、現在の状態を読む GET api/export/sites だけ。読み込んだ内容はサーバーへ送らない・保存しない（メモリにだけ持つ）。判定は lib/snapshot*.mjs（node テストあり）。
import { MAX_BYTES, checkFileSize, parseSnapshot, buildSnapshotDocument, stringifySnapshot, snapshotFromCurrent, compareTenants } from './lib/snapshot.mjs';
import { diffSnapshots, isEmptyDiff } from './lib/snapshot-diff.mjs';
import { renderDiff, renderMeta } from './lib/snapshot-render.mjs';
import { buildDiffCsv, buildDiffJson, CSV_BOM, stringifyJson } from './lib/export-diff.mjs';
import { exportFileName, isoLocal } from './lib/export-file.mjs';

const icon = (name) => `<span class="material-symbols-rounded" aria-hidden="true">${name}</span>`;

/**
 * @param {{getJson:(path:string)=>Promise<any>, esc:(s:string)=>string, getTenantId:()=>number|null, inTree:(id:number)=>boolean, openSite:(id:number)=>void, showOnTree:()=>void, onDiff:(diff:object|null)=>void}} options
 *   getTenantId: 現在のテナント（サーバーが決めたもの。絞っていなければ null）。onDiff: 差分が変わったとき（ツリー上のレイヤー用）
 */
export function initSnapshot({ getJson, esc, getTenantId, inTree, openSite, showOnTree, onDiff }) {
  const root = document.getElementById('snapshot');
  const ui = {
    base: null, // { snapshot, fileName }
    target: 'current', // 'current' | 'file'
    file: null, // { snapshot, fileName }（比較先のファイル）
    current: null, // 比較のたびに読み直す
    ack: false, // テナントが違うと分かったうえで比べる
    diff: null,
    sources: null,
    message: '',
    error: '',
    saveMessage: '',
    busy: false,
  };

  const tenantLabel = (id) => (id == null ? 'テナント不明' : `テナント ID ${Number(id)}`);

  async function readFile(file) {
    const sizeError = checkFileSize(file.size);
    if (sizeError) {
      return { error: sizeError };
    }
    let body;
    try {
      body = await file.text();
    } catch {
      return { error: 'ファイルを読めなかった' };
    }
    const result = parseSnapshot(body);
    return result.ok ? { value: { snapshot: result.snapshot, fileName: file.name } } : { error: result.error };
  }

  function setDiff(diff, sources) {
    ui.diff = diff;
    ui.sources = sources;
    onDiff(diff);
  }

  function tenantProblem() {
    // 基準と比較先のテナント。比較先が現在の状態のときは、現在のテナントと照らす
    const afterTenant = ui.target === 'current' ? getTenantId() : ui.file?.snapshot.tenantId ?? null;
    if (!ui.base || (ui.target === 'file' && !ui.file)) {
      return null;
    }
    return { status: compareTenants(ui.base.snapshot.tenantId, afterTenant), before: ui.base.snapshot.tenantId, after: afterTenant };
  }

  async function compute() {
    ui.error = '';
    ui.message = '';
    if (!ui.base || (ui.target === 'file' && !ui.file)) {
      setDiff(null, null);
      draw();
      return;
    }
    const problem = tenantProblem();
    if (problem.status === 'different' && !ui.ack) {
      setDiff(null, null);
      draw();
      return;
    }
    ui.busy = true;
    draw();
    try {
      let after;
      let afterLabel;
      if (ui.target === 'current') {
        const data = await getJson('api/export/sites');
        ui.current = snapshotFromCurrent(data, getTenantId(), isoLocal(new Date()));
        after = ui.current;
        afterLabel = '現在の状態';
      } else {
        after = ui.file.snapshot;
        afterLabel = `ファイル: ${ui.file.fileName}`;
      }
      const before = ui.base.snapshot;
      setDiff(diffSnapshots(before, after), { before, after, beforeLabel: `ファイル: ${ui.base.fileName}`, afterLabel });
    } catch (error) {
      setDiff(null, null);
      ui.error = `比較に失敗しました: ${error.message}`;
    } finally {
      ui.busy = false;
      draw();
    }
  }

  function download(blob, fileName) {
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName;
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 10_000);
  }

  async function save() {
    ui.saveMessage = '';
    try {
      const data = await getJson('api/export/sites');
      const now = new Date();
      const doc = buildSnapshotDocument(data, getTenantId(), isoLocal(now));
      download(new Blob([stringifySnapshot(doc)], { type: 'application/json;charset=utf-8' }), exportFileName('snapshot', 'json', now));
      ui.saveMessage = `スナップショットを保存した（サイト ${doc.sites.length} 件）。保存先は、ブラウザのダウンロードの設定で決まる。`;
    } catch (error) {
      ui.saveMessage = `保存に失敗しました: ${error.message}`;
    }
    draw();
  }

  function exportDiff(format) {
    if (!ui.diff) {
      return;
    }
    const now = new Date();
    if (format === 'csv') {
      download(new Blob([CSV_BOM + buildDiffCsv(ui.diff)], { type: 'text/csv;charset=utf-8' }), exportFileName('snapshot-diff', 'csv', now));
    } else {
      const doc = buildDiffJson(ui.diff, ui.sources, isoLocal(now));
      download(new Blob([stringifyJson(doc)], { type: 'application/json;charset=utf-8' }), exportFileName('snapshot-diff', 'json', now));
    }
    ui.message = `差分の ${format.toUpperCase()} を書き出した。`;
    draw();
  }

  function warningHtml() {
    const problem = tenantProblem();
    if (!problem) {
      return '';
    }
    if (problem.status === 'different') {
      return `<div class="vv-alert vv-alert-danger" role="alert"><p><strong>別のテナントのスナップショットである。</strong>基準は ${esc(tenantLabel(problem.before))}、比較先は ${esc(tenantLabel(problem.after))}。サイト ID はテナントごとに別なので、差分は意味を持たない。</p>`
        + `<label class="vv-check"><input type="checkbox" id="snap-ack"${ui.ack ? ' checked' : ''}><span>別のテナントだと分かったうえで比べる</span></label></div>`;
    }
    if (problem.status === 'unknown') {
      return `<div class="vv-alert vv-alert-warning" role="status"><p>テナントを確かめられない（基準は ${esc(tenantLabel(problem.before))}、比較先は ${esc(tenantLabel(problem.after))}）。同じテナントのスナップショットかを、利用者が確かめること。</p></div>`;
    }
    return '';
  }

  function draw() {
    const fileMeta = (entry, label) => (entry ? renderMeta(label, entry.snapshot, esc, entry.fileName) : '<p class="stv-note">ファイルを選んでいない。</p>');
    const target = `<fieldset class="stv-access-types"><legend class="visually-hidden">比較先</legend>`
      + `<label class="stv-radio"><input type="radio" name="snap-target" value="current"${ui.target === 'current' ? ' checked' : ''}>${icon('storage')} 現在の状態（いまの Pleasanter の DB）</label>`
      + `<label class="stv-radio"><input type="radio" name="snap-target" value="file"${ui.target === 'file' ? ' checked' : ''}>${icon('description')} 別のスナップショット（ファイル）</label></fieldset>`;
    const ready = ui.diff != null;
    const result = ready
      ? `<div class="stv-diff-actions" role="group" aria-label="差分の操作">`
        + `<button type="button" class="vv-btn vv-btn-primary" id="snap-tree">${icon('account_tree')} ツリーに重ねる</button>`
        + `<button type="button" class="vv-btn" data-snap-export="csv">${icon('csv')} 差分を CSV で書き出す</button>`
        + `<button type="button" class="vv-btn" data-snap-export="json">${icon('data_object')} 差分を JSON で書き出す</button></div>`
        + (ui.message ? `<p class="stv-export-message" role="status">${esc(ui.message)}</p>` : '')
        + (isEmptyDiff(ui.diff) ? `<div class="vv-empty" role="status">${icon('check_circle')} 差分はありません（基準と比較先は同じ内容である）。</div>` : renderDiff(ui.diff, esc, inTree))
      : '<p class="stv-detail-empty" role="status">基準のスナップショットを選ぶと、差分を出す。</p>';
    root.innerHTML = `
      <section class="stv-scope" aria-labelledby="snap-save-h"><h2 id="snap-save-h">${icon('save')} 現在の状態を保存</h2>
        <p>サイト・承継・権限の行を、JSON のファイルとして、自分の端末へダウンロードする。アプリは、保存・送信を自分では行わない（サーバーへのアップロード・外部への送信・ブラウザの保存領域への自動保存はしない）。</p>
        <div class="vv-alert vv-alert-warning" role="note"><p>権限の構造は機微な情報である。保存したファイルは、アクセスを絞った場所に置き、共有・公開・チケットへの添付を避けること。認証情報・接続文字列・パスワードのハッシュ・API キーは含まない。</p></div>
        <button type="button" class="vv-btn vv-btn-primary" id="snap-save">${icon('download')} スナップショットを保存（JSON）</button>
        <p class="stv-export-message" role="status" aria-live="polite">${esc(ui.saveMessage)}</p>
      </section>
      <section class="stv-scope" aria-labelledby="snap-diff-h"><h2 id="snap-diff-h">${icon('difference')} 差分</h2>
        <p>読み込んだファイルは、ブラウザの中だけで読み、サーバーへ送らない。ページを読み直すと消える。上限は ${Math.floor(MAX_BYTES / 1024 / 1024)} MB。</p>
        <div class="stv-snap-pick"><label for="snap-base"><strong>基準（前）のスナップショット</strong></label><input type="file" id="snap-base" accept=".json,application/json"></div>
        ${fileMeta(ui.base, '基準')}
        <div class="stv-snap-pick"><strong id="snap-target-h">比較先（後）</strong>${target}</div>
        ${ui.target === 'file' ? `<div class="stv-snap-pick"><label for="snap-file">比較先のファイル</label><input type="file" id="snap-file" accept=".json,application/json"></div>${fileMeta(ui.file, '比較先')}` : ''}
        ${ui.error ? `<div class="vv-alert vv-alert-danger" role="alert">${esc(ui.error)}</div>` : ''}
        ${warningHtml()}
        ${ui.busy ? '<p role="status">比較中</p>' : ''}
      </section>
      <div id="snap-result">${result}</div>`;
  }

  root.addEventListener('change', async (e) => {
    const t = e.target;
    if (t.id === 'snap-base' || t.id === 'snap-file') {
      const file = t.files?.[0];
      if (!file) {
        return;
      }
      const loaded = await readFile(file);
      ui.ack = false;
      if (loaded.error) {
        // 読み込めないファイルは、その欄を空にして（前のファイルのまま比べない）、理由を出す
        if (t.id === 'snap-base') {
          ui.base = null;
        } else {
          ui.file = null;
        }
        ui.error = `「${file.name}」を読み込めない: ${loaded.error}`;
        setDiff(null, null);
        draw();
        return;
      }
      if (t.id === 'snap-base') {
        ui.base = loaded.value;
      } else {
        ui.file = loaded.value;
      }
      await compute();
      return;
    }
    if (t.name === 'snap-target') {
      ui.target = t.value;
      ui.ack = false;
      await compute();
      draw();
      return;
    }
    if (t.id === 'snap-ack') {
      ui.ack = t.checked;
      await compute();
    }
  });

  root.addEventListener('click', (e) => {
    const g = e.target.closest('[data-goto-site]');
    if (g) {
      openSite(Number(g.dataset.gotoSite));
      return;
    }
    const x = e.target.closest('[data-snap-export]');
    if (x) {
      exportDiff(x.dataset.snapExport);
      return;
    }
    if (e.target.closest('#snap-save')) {
      save();
    } else if (e.target.closest('#snap-tree')) {
      showOnTree();
    }
  });

  draw();
  return {
    show() {
      draw();
    },
    get diff() {
      return ui.diff;
    },
  };
}
