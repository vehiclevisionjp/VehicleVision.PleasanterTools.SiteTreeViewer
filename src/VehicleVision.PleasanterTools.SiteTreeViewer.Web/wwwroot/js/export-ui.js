// 書き出しの画面（ダイアログ・ダウンロード・PNG への変換）。判定・整形は lib/export-*.mjs（node テストあり）。
// app.js からは initExport を 1 回呼ぶだけ。ツリーの状態は読むだけで、書き換えない。
import { layoutTree } from './lib/tree-layout.mjs';
import { getLayerUi } from './lib/layers.mjs';
import { buildTreeSvg, PALETTE_KEYS, esc } from './lib/export-svg.mjs';
import { buildErSvg, OPTIONAL_PALETTE_KEYS } from './lib/export-er.mjs';
import { ER_LEGEND } from './lib/er-render.mjs';
import { resolveScope, scopeLabel } from './lib/export-scope.mjs';
import { buildCsv, buildJson, stringifyJson, CSV_BOM } from './lib/export-list.mjs';
import * as inspectionExport from './lib/export-inspection.mjs';
import { exportFileName, isoLocal, fitPngScale } from './lib/export-file.mjs';

const SCOPE_INFO = [
  { id: 'view', icon: 'visibility', label: '表示中のツリー' },
  { id: 'all', icon: 'unfold_more', label: 'すべてのサイト' },
  { id: 'subtree', icon: 'subdirectory_arrow_right', label: '選択したサイトとその下' },
  { id: 'filter', icon: 'filter_alt', label: '絞り込みの結果' },
];

let ctx = null;
let dialog = null;

/**
 * @param {{state:object,node:object,typeInfo:(t:string)=>{icon:string,label:string},getJson:(path:string)=>Promise<any>,er:{exportContext:()=>object|null}}} options
 *   state: app.js の状態（読むだけ）。node: カードの大きさと間隔。getJson: 401 でログイン画面へ戻す取得。er: ER ビューの、描いている図
 */
export function initExport(options) {
  ctx = options;
  document.getElementById('export-open')?.addEventListener('click', openDialog);
  document.getElementById('er-export-open')?.addEventListener('click', openDialog);
}

const $ = (id) => document.getElementById(id);

function selectedScope() {
  return dialog.querySelector('input[name="export-scope"]:checked')?.value ?? 'view';
}

function scopeContext() {
  const s = ctx.state;
  return { selected: s.selected, matches: s.matches, query: $('search')?.value.trim() ?? '' };
}

function scopeText(id, resolved, c) {
  const s = ctx.state;
  const count = `${resolved.siteIds.length} 件`;
  if (id === 'subtree') {
    return resolved.available ? `選択したサイトとその下: ${s.tree.nodes.get(c.selected)?.title ?? ''}（${count}）` : '選択したサイトとその下（サイトのカードを選ぶと使えます）';
  }
  if (id === 'filter') {
    return resolved.available ? `絞り込みの結果: 「${c.query}」（${count}）` : '絞り込みの結果（検索で 1 件以上見つかると使えます）';
  }
  return `${SCOPE_INFO.find((x) => x.id === id).label}（${count}）`;
}

function ensureDialog() {
  if (dialog) {
    return;
  }
  dialog = document.createElement('dialog');
  dialog.className = 'vv-dialog stv-export-dialog';
  dialog.setAttribute('aria-labelledby', 'export-title');
  dialog.innerHTML = `
    <div class="vv-dialog-head"><h2 id="export-title"><span class="material-symbols-rounded" aria-hidden="true" style="vertical-align:middle">download</span> 書き出し</h2></div>
    <div class="vv-dialog-body">
      <fieldset class="vv-fieldset" id="export-scope"><legend><span class="material-symbols-rounded" aria-hidden="true">filter_center_focus</span> 範囲</legend></fieldset>
      <fieldset class="vv-fieldset" id="export-image-set"><legend><span class="material-symbols-rounded" aria-hidden="true">image</span> <span id="export-image-title">ツリー（画像）</span></legend>
        <div class="stv-export-row">
          <span class="stv-export-label"><span class="material-symbols-rounded" aria-hidden="true">palette</span> 配色</span>
          <div class="vv-segmented" role="group" aria-label="画像の配色">
            <button type="button" data-export-theme="same" aria-pressed="true"><span class="material-symbols-rounded" aria-hidden="true">contrast</span> 画面と同じ</button>
            <button type="button" data-export-theme="light" aria-pressed="false"><span class="material-symbols-rounded" aria-hidden="true">light_mode</span> ライト</button>
            <button type="button" data-export-theme="dark" aria-pressed="false"><span class="material-symbols-rounded" aria-hidden="true">dark_mode</span> ダーク</button>
          </div>
        </div>
        <div class="stv-export-row">
          <label class="vv-check"><input type="checkbox" id="export-legend" checked><span><span class="material-symbols-rounded" aria-hidden="true">list</span> 凡例を含める</span></label>
          <label class="stv-export-label" for="export-scale"><span class="material-symbols-rounded" aria-hidden="true">zoom_in</span> PNG の倍率</label>
          <select id="export-scale" class="vv-select"><option value="1">1×</option><option value="2" selected>2×</option><option value="3">3×</option></select>
        </div>
        <div class="stv-export-row">
          <button type="button" class="vv-btn vv-btn-primary" data-export="svg"><span class="material-symbols-rounded" aria-hidden="true">draw</span> SVG</button>
          <button type="button" class="vv-btn vv-btn-primary" data-export="png"><span class="material-symbols-rounded" aria-hidden="true">photo</span> PNG</button>
        </div>
      </fieldset>
      <fieldset class="vv-fieldset" id="export-list-set"><legend><span class="material-symbols-rounded" aria-hidden="true">table_view</span> 一覧（サイトごとの承継元・権限の中身）</legend>
        <div class="stv-export-row">
          <button type="button" class="vv-btn vv-btn-primary" data-export="csv"><span class="material-symbols-rounded" aria-hidden="true">csv</span> CSV</button>
          <button type="button" class="vv-btn vv-btn-primary" data-export="json"><span class="material-symbols-rounded" aria-hidden="true">data_object</span> JSON</button>
        </div>
        <p class="stv-note"><span class="material-symbols-rounded" aria-hidden="true">info</span> CSV は UTF-8（BOM つき）・カンマ区切り・改行 CRLF。Excel でそのまま開けます。接続文字列・認証情報は含みません。</p>
      </fieldset>
      <fieldset class="vv-fieldset" id="export-inspection-set"><legend><span class="material-symbols-rounded" aria-hidden="true">rule</span> 点検の結果（権限の異常・リンク切れ。範囲のサイトの所見だけ）</legend>
        <div class="stv-export-row">
          <button type="button" class="vv-btn vv-btn-primary" data-export="inspection-csv"><span class="material-symbols-rounded" aria-hidden="true">csv</span> CSV</button>
          <button type="button" class="vv-btn vv-btn-primary" data-export="inspection-json"><span class="material-symbols-rounded" aria-hidden="true">data_object</span> JSON</button>
        </div>
      </fieldset>
      <p id="export-message" class="stv-export-message" role="status" aria-live="polite"></p>
    </div>
    <div class="vv-dialog-foot"><button type="button" class="vv-btn vv-btn-secondary" id="export-close"><span class="material-symbols-rounded" aria-hidden="true">close</span> 閉じる</button></div>`;
  document.body.appendChild(dialog);
  dialog.addEventListener('click', onClick);
  $('export-close').addEventListener('click', () => dialog.close());
}

const inEr = () => ctx.state.view === 'er';

function openDialog() {
  ensureDialog();
  // ER ビューでは、いま描いている図の画像（SVG・PNG）だけ。範囲は画面の範囲（一覧・点検の書き出しはツリーのもの）
  const er = inEr();
  for (const id of ['export-scope', 'export-list-set', 'export-inspection-set']) {
    $(id).hidden = er;
  }
  $('export-image-title').textContent = er ? 'ER 図（画像。いま表示している範囲）' : 'ツリー（画像）';
  if (er) {
    setMessage(ctx.er.exportContext() ? '' : '図を描いてから書き出してください（サイトが多いときは、範囲を絞るか「それでも描く」を選びます）', true);
    if (!dialog.open) {
      dialog.showModal();
    }
    return;
  }
  const c = scopeContext();
  const previous = selectedScope();
  const fieldset = $('export-scope');
  fieldset.querySelectorAll('.vv-check').forEach((n) => n.remove());
  for (const info of SCOPE_INFO) {
    const resolved = resolveScope(ctx.state.tree, ctx.state.collapsed, info.id, c);
    const label = document.createElement('label');
    label.className = 'vv-check';
    label.innerHTML = `<input type="radio" name="export-scope" value="${info.id}"${resolved.available ? '' : ' disabled'}><span><span class="material-symbols-rounded" aria-hidden="true">${info.icon}</span> ${esc(scopeText(info.id, resolved, c))}</span>`;
    fieldset.appendChild(label);
  }
  const target = fieldset.querySelector(`input[value="${previous}"]:not(:disabled)`) ?? fieldset.querySelector('input[value="view"]');
  target.checked = true;
  setMessage('');
  if (!dialog.open) {
    dialog.showModal();
  }
}

function setMessage(text, isError = false) {
  const el = $('export-message');
  el.textContent = text;
  el.setAttribute('role', isError ? 'alert' : 'status');
  el.classList.toggle('is-error', isError);
}

async function onClick(event) {
  const themeButton = event.target.closest('[data-export-theme]');
  if (themeButton) {
    for (const b of dialog.querySelectorAll('[data-export-theme]')) {
      b.setAttribute('aria-pressed', String(b === themeButton));
    }
    return;
  }
  const button = event.target.closest('[data-export]');
  if (!button) {
    return;
  }
  const buttons = dialog.querySelectorAll('[data-export]');
  buttons.forEach((b) => { b.disabled = true; });
  try {
    await run(button.dataset.export);
  } catch (error) {
    setMessage(`書き出しに失敗しました: ${error.message}`, true);
  } finally {
    buttons.forEach((b) => { b.disabled = false; });
  }
}

async function runEr(format, now) {
  const figure = ctx.er.exportContext();
  if (!figure) {
    throw new Error('図を描いてから書き出してください');
  }
  if (format !== 'svg' && format !== 'png') {
    throw new Error('ER 図は、SVG と PNG だけです');
  }
  const { svg, width, height } = buildErImage(figure, now);
  if (format === 'svg') {
    download(new Blob([svg], { type: 'image/svg+xml;charset=utf-8' }), exportFileName('er', 'svg', now));
    setMessage(`ER 図の SVG を書き出しました（サイト ${figure.model.boxCount} 個・${width} × ${height}）`);
    return;
  }
  const fit = fitPngScale(width, height, Number($('export-scale').value));
  download(await rasterize(svg, fit), exportFileName('er', 'png', now));
  setMessage(`ER 図の PNG を書き出しました（サイト ${figure.model.boxCount} 個・${fit.width} × ${fit.height}${fit.reduced ? `。大きいため倍率を ${fit.scale}× に下げました` : ''}）`);
}

async function run(format) {
  const now = new Date();
  if (inEr()) {
    await runEr(format, now);
    return;
  }
  const scope = selectedScope();
  const c = scopeContext();
  const resolved = resolveScope(ctx.state.tree, ctx.state.collapsed, scope, c);
  if (!resolved.available) {
    throw new Error('この範囲は使えません');
  }
  if (format === 'svg' || format === 'png') {
    const { svg, width, height } = buildImage(resolved, scope, c, now);
    if (format === 'svg') {
      download(new Blob([svg], { type: 'image/svg+xml;charset=utf-8' }), exportFileName('tree', 'svg', now));
      setMessage(`SVG を書き出しました（${resolved.siteIds.length} 件・${width} × ${height}）`);
      return;
    }
    const fit = fitPngScale(width, height, Number($('export-scale').value));
    const blob = await rasterize(svg, fit);
    download(blob, exportFileName('tree', 'png', now));
    setMessage(`PNG を書き出しました（${resolved.siteIds.length} 件・${fit.width} × ${fit.height}${fit.reduced ? `。大きいため倍率を ${fit.scale}× に下げました` : ''}）`);
    return;
  }
  if (format === 'inspection-csv' || format === 'inspection-json') {
    const report = await ctx.getJson('api/inspection');
    const extension = format === 'inspection-csv' ? 'csv' : 'json';
    if (extension === 'csv') {
      const body = inspectionExport.CSV_BOM + inspectionExport.buildCsv(report, resolved.siteIds);
      download(new Blob([body], { type: 'text/csv;charset=utf-8' }), exportFileName('inspection', 'csv', now));
    } else {
      const doc = inspectionExport.buildJson(report, resolved.siteIds, { kind: scope, label: scopeLabel(scope, ctx.state.tree, c), rootSiteId: scope === 'subtree' ? c.selected : null }, isoLocal(now));
      download(new Blob([inspectionExport.stringifyJson(doc)], { type: 'application/json;charset=utf-8' }), exportFileName('inspection', 'json', now));
    }
    setMessage(`点検の結果の ${extension.toUpperCase()} を書き出しました（所見 ${inspectionExport.flattenFindings(report, resolved.siteIds).length} 件）`);
    return;
  }
  // 一覧
  const data = await ctx.getJson('api/export/sites');
  const typeLabel = (t) => ctx.typeInfo(t).label;
  if (format === 'csv') {
    const body = CSV_BOM + buildCsv(data, resolved.siteIds, typeLabel);
    download(new Blob([body], { type: 'text/csv;charset=utf-8' }), exportFileName('sites', 'csv', now));
  } else {
    const document_ = buildJson(data, resolved.siteIds, { kind: scope, label: scopeLabel(scope, ctx.state.tree, c), rootSiteId: scope === 'subtree' ? c.selected : null }, isoLocal(now));
    download(new Blob([stringifyJson(document_)], { type: 'application/json;charset=utf-8' }), exportFileName('sites', 'json', now));
  }
  setMessage(`${format.toUpperCase()} を書き出しました（サイト ${resolved.siteIds.length} 件）`);
}

// ---- 画像 ----------------------------------------------------------------
function readPalette(theme) {
  const probe = document.createElement('div');
  if (theme !== 'same') {
    probe.setAttribute('data-theme', theme);
  }
  probe.style.display = 'none';
  (theme === 'same' ? document.documentElement : document.body).appendChild(probe);
  const style = getComputedStyle(probe);
  const palette = {};
  for (const key of [...PALETTE_KEYS, ...OPTIONAL_PALETTE_KEYS]) {
    palette[key] = style.getPropertyValue(key).trim();
  }
  probe.remove();
  return palette;
}

function legendFor(palette) {
  const s = ctx.state;
  if (s.active.length === 0) {
    return [];
  }
  return s.active.map((l) => {
    const def = s.layerDefs.find((d) => d.id === l.id);
    return {
      title: def?.name ?? l.id,
      items: [
        ...(l.result?.groups ?? []).map((g) => ({ swatch: s.groupColor.get(g.key), text: g.label })),
        ...getLayerUi(l.id).legend.map((x) => ({ icon: x.icon, text: x.text })),
        ...(l.result?.notes ?? []).map((n) => ({ icon: 'info', text: n })),
      ],
    };
  });
}

function buildImage(resolved, scope, c, now) {
  const s = ctx.state;
  const theme = dialog.querySelector('[data-export-theme][aria-pressed="true"]')?.dataset.exportTheme ?? 'same';
  const palette = readPalette(theme);
  const layout = layoutTree(resolved.tree, resolved.collapsed, {
    ...ctx.node,
    direction: s.direction,
    positions: s.cardPositions[s.direction],
  });
  const label = scopeLabel(scope, s.tree, c);
  const stamp = isoLocal(now).replace('T', ' ').slice(0, 19);
  return buildTreeSvg({
    layout,
    marks: s.marks,
    groupColors: s.groupColor,
    palette,
    typeInfo: ctx.typeInfo,
    dimIds: resolved.dimIds,
    caption: `${label}（${resolved.siteIds.length} 件）　書き出し ${stamp}`,
    legend: $('export-legend').checked ? legendFor(palette) : [],
    title: 'サイトツリー',
  });
}

function buildErImage(figure, now) {
  const s = ctx.state;
  const theme = dialog.querySelector('[data-export-theme][aria-pressed="true"]')?.dataset.exportTheme ?? 'same';
  const palette = readPalette(theme);
  const stamp = isoLocal(now).replace('T', ' ').slice(0, 19);
  const legend = [{ title: 'ER 図', items: ER_LEGEND.map((x) => ({ icon: x.icon, text: x.text })) }, ...($('export-legend').checked ? legendFor(palette) : [])];
  return buildErSvg({
    layout: figure.layout,
    model: figure.model,
    marks: s.marks,
    groupColors: s.groupColor,
    palette,
    typeInfo: ctx.typeInfo,
    caption: `ER 図・${figure.scopeLabel}（サイト ${figure.model.boxCount} 個）　書き出し ${stamp}`,
    legend: $('export-legend').checked ? legend : [],
    title: 'ER 図',
  });
}

function toBase64(text) {
  const bytes = new TextEncoder().encode(text);
  let binary = '';
  for (let i = 0; i < bytes.length; i += 0x8000) {
    binary += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  }
  return btoa(binary);
}

async function rasterize(svg, fit) {
  // CSP の img-src は 'self' data: なので、blob: ではなく data: の URL で読む
  const image = new Image();
  image.src = `data:image/svg+xml;base64,${toBase64(svg)}`;
  await image.decode();
  const canvas = document.createElement('canvas');
  canvas.width = fit.width;
  canvas.height = fit.height;
  const g = canvas.getContext('2d');
  g.drawImage(image, 0, 0, fit.width, fit.height);
  return await new Promise((resolve, reject) => {
    canvas.toBlob((blob) => (blob ? resolve(blob) : reject(new Error('PNG に変換できませんでした'))), 'image/png');
  });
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
