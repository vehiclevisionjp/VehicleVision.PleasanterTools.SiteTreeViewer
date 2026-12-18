// サイトツリービューアの画面。ベース（樹形図・開閉・検索・パン／ズーム）は、レイヤーの種類を知らない。
// レイヤーが返した「印」を、サイト ID をキーに重ねるだけ（lib/layers.mjs の registerLayer で画面側の登録）。
import { buildTree, cullNodes, defaultCollapsed, expandAncestors, findMatches, fitTransform, layoutTree } from './lib/tree-layout.mjs';
import { treePreferences } from './lib/tree-preferences.mjs';
import { hullPathForRects } from './lib/hull.mjs';
import { fitText } from './lib/text-fit.mjs';
import { getLayerUi, mergeMarks } from './lib/layers.mjs';
import { initExport } from './export-ui.js';
import { renderInspection } from './lib/inspection.mjs';
import { orphanParentItem, orphanSuffix } from './lib/gone.mjs';
import { attachPanZoom } from './pan-zoom.js';
import { initEr } from './er-ui.js';
import { withTenant } from './lib/access.mjs';
import { initAccess } from './access-ui.js';
import { initUsage } from './usage-ui.js';
import { initOrg } from './org-ui.js';
import { initSnapshot } from './snapshot-ui.js';
import { initPermissionsEdit } from './permissions-edit-ui.js';
import { initInherit } from './inherit-ui.js';
import './lib/inherit-impact-layer.mjs';
import './lib/permission-diff-layer.mjs';
import { isOptionalLayer, siteOptions } from './lib/layer-params.mjs';
import { encodeLayers, decodeLayers, replaceLayersInSearch } from './lib/layer-url.mjs';
import { initMove } from './move-ui.js';
import { INVALID_LAYER_ID, editButtonHtml, isOwnSection } from './lib/invalid.mjs';
import { diffLayerResult } from './lib/snapshot-diff.mjs';

const NODE = { nodeW: 210, nodeH: 60, gapX: 28, gapY: 56 };
const GROUP_COLORS = ['--color-chart-1', '--color-chart-2', '--color-chart-3', '--color-chart-4', '--color-chart-5', '--color-chart-6'];
const TYPE_INFO = {
  Root: { icon: 'home', label: 'サイトトップ' },
  Sites: { icon: 'folder', label: 'フォルダ' },
  Issues: { icon: 'task_alt', label: '課題管理' },
  Results: { icon: 'table_chart', label: '記録管理' },
  Wikis: { icon: 'menu_book', label: 'Wiki' },
  Dashboards: { icon: 'dashboard', label: 'ダッシュボード' },
};
// 画面側のレイヤー（サーバーの /api/layers にはない）。スナップショットの差分から、画面で結果を組み立てる（読み込んだ内容はサーバーへ送らない）
const DIFF_LAYER = {
  id: 'diff',
  name: '差分',
  icon: 'difference',
  description: 'スナップショットの差分（追加・承継の切断と復活・権限の増減）をツリーに重ねる',
  order: 900,
  parameters: [],
  local: true,
};
const TENANT_KEY = 'vv-sitetreeviewer-tenant';
const tenant = { id: null }; // 切り替えで選んだテナント（API の tenantId。サーバーが、見てよいかを確かめる）
const $ = (id) => document.getElementById(id);
const svg = $('canvas');
let preferences;

const state = {
  tree: null,
  collapsed: new Set(),
  layout: null,
  direction: 'down',
  cardPositions: { down: new Map(), right: new Map() },
  selected: null,
  matches: [],
  matchIndex: -1,
  transform: { x: 24, y: 24, k: 1 },
  layerDefs: [],
  active: [], // { id, params, result, loading }
  users: null,
  groupColor: new Map(),
  marks: new Map(),
  focusSection: null,
  inspection: null,
  diff: null,
};

const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const typeInfo = (t) => TYPE_INFO[t] ?? { icon: 'description', label: t };

async function getJson(path) {
  const response = await fetch(withTenant(path, tenant.id), { headers: { Accept: 'application/json' } });
  if (response.status === 401) {
    // セッションが切れた（認証が有効なとき）。ログイン画面へ戻る
    location.replace('login/');
    throw new Error('401');
  }
  if (!response.ok) {
    let message = `${response.status}`;
    try {
      message = (await response.json()).error ?? message;
    } catch {
      /* 本文が JSON でない */
    }
    throw new Error(message);
  }
  return response.json();
}

function setStatus(text, isError = false) {
  // ツリーと ER ビューは、同じレイヤーの状態を共有する。状況の表示も両方へ出す
  for (const el of [$('status'), $('er-status')]) {
    el.textContent = text;
    el.setAttribute('role', isError ? 'alert' : 'status');
  }
}

// ---- 起動 ----------------------------------------------------------------
async function boot() {
  try {
    await initTenant();
    const [views, tree, layers] = await Promise.all([getJson('api/views'), getJson('api/tree'), getJson('api/layers')]);
    renderViews(views);
    state.layerDefs = [...layers, DIFF_LAYER];
    renderLayerButtons();
    state.tree = buildTree(tree.sites, tree.gone);
    state.collapsed = defaultCollapsed(state.tree, 2);
    preferences = treePreferences(tenant.id);
    state.direction = preferences.readDirection();
    $('tree-direction').value = state.direction;
    for (const direction of Object.keys(state.cardPositions)) {
      state.cardPositions[direction] = new Map([...preferences.readPositions(direction)]
        .filter(([id]) => state.tree.nodes.has(id)));
    }
    relayout();
    fit();
    setStatus(tree.sites.length === 0 ? 'サイトがありません' : '');
    bindEvents();
    await restoreLayersFromUrl();
    route();
  } catch (error) {
    setStatus(`読み込みに失敗しました: ${error.message}`, true);
  }
}

// ---- テナントの切り替え -----------------------------------------------------
// 一覧は、見てよいテナントだけ（サーバーが認証の方式ごとに絞る）。複数あるときだけ、切り替えを出す。選ぶと、読み直す
async function initTenant() {
  const info = await getJson('api/tenants');
  const ids = info.tenants.map((t) => String(t.tenantId));
  const saved = sessionStorage.getItem(TENANT_KEY);
  tenant.id = saved !== null && ids.includes(saved) ? saved : info.current == null ? null : String(info.current);
  if (!info.switchable) {
    return;
  }
  $('tenant').innerHTML = info.tenants.map((t) => `<option value="${t.tenantId}"${String(t.tenantId) === tenant.id ? ' selected' : ''}>${esc(t.name)}（ID ${t.tenantId}）</option>`).join('');
  $('tenant-box').hidden = false;
  $('tenant').addEventListener('change', (e) => {
    sessionStorage.setItem(TENANT_KEY, e.target.value);
    location.reload();
  });
}

// ---- ビュー --------------------------------------------------------------
function renderViews(views) {
  $('views').innerHTML = views
    .map((v) => `<a href="#${esc(v.id)}" data-view="${esc(v.id)}"><span class="material-symbols-rounded" aria-hidden="true" style="vertical-align:middle;font-size:20px">${esc(v.icon)}</span> ${esc(v.name)}</a>`)
    .join('');
}

function route() {
  const view = location.hash.replace('#', '') || 'tree';
  const usageAvailable = view === 'usage' && document.querySelector('#views a[data-view="usage"]') !== null;
  const name = view === 'inspection' || view === 'er' || view === 'access' || view === 'org' || view === 'snapshot' || usageAvailable ? view : 'tree';
  state.view = name;
  $('view-usage').hidden = name !== 'usage';
  $('view-tree').hidden = name !== 'tree';
  $('view-inspection').hidden = name !== 'inspection';
  $('view-er').hidden = name !== 'er';
  $('view-access').hidden = name !== 'access';
  $('view-org').hidden = name !== 'org';
  $('view-snapshot').hidden = name !== 'snapshot';
  for (const a of document.querySelectorAll('#views a')) {
    if (a.dataset.view === name) {
      a.setAttribute('aria-current', 'page');
    } else {
      a.removeAttribute('aria-current');
    }
  }
  if (name === 'snapshot') {
    snapshot.show();
  } else if (name === 'usage') {
    usage.show();
  } else if (name === 'access') {
    access.show();
  } else if (name === 'org') {
    org.show();
  } else if (name === 'inspection') {
    loadInspection();
  } else if (name === 'er') {
    er.show();
  } else {
    render();
  }
}

// ---- レイヤー ------------------------------------------------------------
function renderLayerButtons() {
  const html = state.layerDefs
    .map((d) => `<button type="button" class="stv-layer-btn" data-layer="${esc(d.id)}" aria-pressed="false" title="${esc(d.description)}"><span class="material-symbols-rounded" aria-hidden="true">${esc(d.icon)}</span>${esc(d.name)}<span class="material-symbols-rounded stv-check" aria-hidden="true">check</span></button>`)
    .join('');
  for (const box of document.querySelectorAll('.stv-layers')) {
    box.innerHTML = html;
  }
}

async function toggleLayer(id) {
  const index = state.active.findIndex((l) => l.id === id);
  if (index >= 0) {
    state.active.splice(index, 1);
    refreshLayers();
    return;
  }
  const def = state.layerDefs.find((d) => d.id === id);
  if (def.local) {
    // 差分のレイヤーは、スナップショットを比べた結果から作る。まだ無ければ、ビューへ案内する
    if (!state.diff) {
      setStatus('差分がありません。「スナップショット」ビューで、基準のスナップショットを選んでください');
      return;
    }
    state.active.push({ id, params: {}, result: diffResult(), loading: false });
    refreshLayers();
    return;
  }
  const entry = { id, params: {}, result: null, loading: false };
  state.active.push(entry);
  if (def.parameters.length > 0) {
    refreshLayers();
    await ensureUsers();
    renderLayerOptions();
    if (!isOptionalLayer(def)) {
      return; // 利用者を選んだ時に読む
    }
  }
  await loadLayer(entry);
}

function diffResult() {
  const ids = [...state.tree.nodes.values()].filter((n) => !n.virtual).map((n) => n.id);
  return diffLayerResult(state.diff, ids);
}

/** スナップショットの差分が変わったとき。重ねているレイヤーの結果を作り直す（差分が無くなったら外す）。 */
function setDiff(diff) {
  state.diff = diff;
  const index = state.active.findIndex((l) => l.id === 'diff');
  if (index >= 0) {
    if (diff) {
      state.active[index].result = diffResult();
    } else {
      state.active.splice(index, 1);
    }
    refreshLayers();
  }
}

async function ensureUsers() {
  if (!state.users) {
    try {
      state.users = await getJson('api/users');
    } catch (error) {
      state.users = [];
      setStatus(`利用者の一覧を読めませんでした: ${error.message}`, true);
    }
  }
}

async function loadLayer(entry) {
  entry.loading = true;
  refreshLayers();
  try {
    const query = new URLSearchParams(entry.params).toString();
    entry.result = await getJson(`api/layers/${encodeURIComponent(entry.id)}${query ? `?${query}` : ''}`);
    setStatus('');
  } catch (error) {
    entry.result = null;
    setStatus(`レイヤーの読み込みに失敗しました: ${error.message}`, true);
  } finally {
    entry.loading = false;
    refreshLayers();
  }
}

// レイヤーの組み合わせを、アドレスバーの URL（クエリ）へ保存する。復元が済むまでは書かない（起動時に空で上書きしないため）
let urlSyncReady = false;

function syncLayersToUrl() {
  if (!urlSyncReady) {
    return;
  }
  const search = replaceLayersInSearch(location.search, encodeLayers(state.active, state.layerDefs));
  if (search !== location.search) {
    history.replaceState(null, '', `${location.pathname}${search}${location.hash}`);
  }
}

async function restoreLayersFromUrl() {
  const entries = decodeLayers(location.search, state.layerDefs).map((w) => ({
    entry: { id: w.id, params: w.params, result: null, loading: false },
    def: state.layerDefs.find((d) => d.id === w.id),
  }));
  state.active.push(...entries.map((e) => e.entry));
  if (entries.some((e) => e.def.parameters.length > 0)) {
    await ensureUsers();
  }
  urlSyncReady = true;
  refreshLayers();
  const ready = entries.filter((e) => e.def.parameters.every((p) => p.required === false || e.entry.params[p.name] !== undefined));
  await Promise.all(ready.map((e) => loadLayer(e.entry)));
}

function refreshLayers() {
  syncLayersToUrl();
  for (const b of document.querySelectorAll('.stv-layer-btn')) {
    b.setAttribute('aria-pressed', String(state.active.some((l) => l.id === b.dataset.layer)));
  }
  // 色の割り当て（有効にした順・まとまりのキー順）
  state.groupColor = new Map();
  let i = 0;
  for (const l of state.active) {
    for (const g of l.result?.groups ?? []) {
      state.groupColor.set(g.key, GROUP_COLORS[i % GROUP_COLORS.length]);
      i += 1;
    }
  }
  state.marks = new Map();
  const ids = new Set();
  for (const l of state.active) {
    for (const key of Object.keys(l.result?.nodes ?? {})) {
      ids.add(key);
    }
  }
  for (const key of ids) {
    state.marks.set(Number(key), mergeMarks(state.active.map((l) => l.result?.nodes?.[key])));
  }
  renderLayerOptions();
  renderLegend();
  if (state.active.some((l) => l.loading)) {
    setStatus('レイヤーを読み込み中');
  }
  render();
  renderDetail();
  er.refresh();
}

/** レイヤーの引数の選択肢（サイトを選ぶ引数は、ツリーのサイト。それ以外は利用者）。 */
function paramOptions(p) {
  if (p.kind === 'site') {
    return siteOptions([...state.tree.nodes.values()]);
  }
  return (state.users ?? []).map((u) => ({ id: u.userId, text: `${u.name}（${u.loginId}）${u.deptName ? ` / ${u.deptName}` : ''}${u.disabled ? ' [無効]' : ''}` }));
}

function renderLayerOptions() {
  const boxes = document.querySelectorAll('.stv-layer-options');
  const withParams = state.active.filter((l) => state.layerDefs.find((d) => d.id === l.id).parameters.length > 0);
  if (withParams.length === 0) {
    for (const box of boxes) {
      box.hidden = true;
      box.innerHTML = '';
    }
    return;
  }
  const html = withParams
    .map((l) => {
      const def = state.layerDefs.find((d) => d.id === l.id);
      return def.parameters
        .map((p) => {
          const options = paramOptions(p).map((o) => `<option value="${o.id}"${String(o.id) === l.params[p.name] ? ' selected' : ''}>${esc(o.text)}</option>`).join('');
          return `<label>${esc(def.name)}: ${esc(p.label)} <select data-param-layer="${esc(l.id)}" data-param="${esc(p.name)}"><option value="">${p.required === false ? '選ばない' : '選択してください'}</option>${options}</select></label>`;
        })
        .join('');
    })
    .join('');
  for (const box of boxes) {
    box.hidden = false;
    box.innerHTML = html;
  }
  const waiting = withParams.filter((l) => !l.result && !l.loading && !isOptionalLayer(state.layerDefs.find((d) => d.id === l.id)));
  if (waiting.length > 0) {
    setStatus('利用者を 1 人選んでください');
  }
}

function renderLegend() {
  const parts = [];
  for (const l of state.active) {
    const def = state.layerDefs.find((d) => d.id === l.id);
    const ui = getLayerUi(l.id);
    const items = [
      ...(l.result?.groups ?? []).map((g) => `<span class="stv-legend-item"><span class="stv-swatch" style="--swatch:var(${state.groupColor.get(g.key)})"></span>${esc(g.label)}</span>`),
      ...ui.legend.map((x) => `<span class="stv-legend-item"><span class="material-symbols-rounded" aria-hidden="true">${esc(x.icon)}</span>${esc(x.text)}</span>`),
      ...(l.result?.notes ?? []).map((n) => `<span class="stv-legend-item"><span class="material-symbols-rounded" aria-hidden="true">info</span>${esc(n)}</span>`),
    ];
    parts.push(`<span class="stv-legend-title">${esc(def.name)}</span>${items.join('')}`);
  }
  for (const box of document.querySelectorAll('.stv-legend-layers')) {
    box.hidden = parts.length === 0;
    box.innerHTML = parts.join('');
  }
}

// ---- レイアウト・描画 -----------------------------------------------------
function relayout() {
  const { direction } = state;
  const positions = state.cardPositions[direction];
  state.layout = layoutTree(state.tree, state.collapsed, { ...NODE, direction, positions });
  $('tree-reset-positions').disabled = positions.size === 0;
}

function viewport() {
  const r = svg.getBoundingClientRect();
  return { w: Math.max(r.width, 1), h: Math.max(r.height, 1) };
}

function fit() {
  const padding = 24;
  const view = viewport();
  const layout = state.layout;
  state.transform = fitTransform(layout, view, padding);
  if (state.direction === 'right' && layout.width * state.transform.k > view.w - padding * 2) {
    state.transform.x = padding - layout.left * state.transform.k;
  }
  render();
}

let renderQueued = false;
function scheduleRender() {
  if (renderQueued) {
    return;
  }
  renderQueued = true;
  setTimeout(() => {
    renderQueued = false;
    render();
  }, 60);
}

function groupColorOf(key) {
  const v = state.groupColor.get(key);
  return v ? `var(${v})` : 'var(--color-border-strong)';
}

function render() {
  if (!state.layout || $('view-tree').hidden) {
    return;
  }
  const vp = viewport();
  const t = state.transform;
  const view = { x: -t.x / t.k, y: -t.y / t.k, w: vp.w / t.k, h: vp.h / t.k };
  const visible = cullNodes(state.layout.nodes, view, 160);
  const visibleIds = new Set(visible.map((p) => p.id));
  const markOf = (id) => state.marks.get(id);
  const markers = new Map();
  const markerFor = (colorVar) => {
    if (!markers.has(colorVar)) {
      markers.set(colorVar, `arr${markers.size}`);
    }
    return markers.get(colorVar);
  };

  // まとまり（点線の輪郭）
  const byGroup = new Map();
  for (const p of state.layout.nodes) {
    const g = markOf(p.id)?.group;
    if (g != null) {
      (byGroup.get(g) ?? byGroup.set(g, []).get(g)).push(p);
    }
  }
  let hulls = '';
  for (const [key, members] of byGroup) {
    if (members.length >= 2) {
      hulls += `<path class="stv-hull" style="--hull-color:${groupColorOf(key)}" d="${hullPathForRects(members, 14, 18)}"/>`;
    }
  }

  // 枝
  let edges = '';
  let symbols = '';
  for (const e of state.layout.edges) {
    if (!visibleIds.has(e.from) && !visibleIds.has(e.to)) {
      continue;
    }
    const m = markOf(e.to);
    let cls = 'stv-edge';
    let style = '';
    let colorVar = 'var(--color-border-strong)';
    if (m?.branch === 'solid') {
      const c = groupColorOf(m.group);
      cls += ' is-solid';
      style = `--edge-color:${c};`;
      colorVar = c;
    } else if (m?.branch === 'dotted') {
      cls += ' is-dotted';
      colorVar = 'var(--color-text-muted)';
    }
    const id = markerFor(colorVar);
    edges += `<path class="${cls}" style="${style}marker-end:url(#${id})" d="${e.path}"/>`;
    if (m?.branchSymbol) {
      symbols += `<g><title>${esc(m.branchSymbolLabel ?? m.branchSymbol)}</title><circle class="stv-symbol-bg" cx="${e.mid.x}" cy="${e.mid.y}" r="12"/><text class="stv-symbol" x="${e.mid.x}" y="${e.mid.y}">${esc(m.branchSymbol)}</text></g>`;
    }
  }

  // カード
  const matchSet = new Set(state.matches);
  let cards = '';
  for (const p of visible) {
    cards += cardSvg(p, markOf(p.id), matchSet.has(p.id));
  }

  const defs = [...markers].map(([colorVar, id]) => `<marker id="${id}" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path d="M0 0L10 5L0 10z" style="fill:${colorVar}"/></marker>`).join('');
  svg.innerHTML = `<defs>${defs}</defs><g id="world" transform="translate(${t.x} ${t.y}) scale(${t.k})">${hulls}${edges}${symbols}${cards}</g>`;
}

function cardSvg(p, m, isMatch) {
  const n = p.node;
  const info = n.virtual ? TYPE_INFO.Root : typeInfo(n.type);
  const sub = m?.subLabels.length ? m.subLabels.join(' / ') : n.virtual ? `${n.children.length} 件の最上位サイト` : `${info.label}${orphanSuffix(n)}`;
  const color = m?.group != null ? groupColorOf(m.group) : null;
  const classes = ['stv-card'];
  if (state.selected === n.id) {
    classes.push('is-selected');
  }
  if (isMatch) {
    classes.push('is-match');
  }
  if (m?.dim) {
    classes.push('is-dim');
  }
  if (n.virtual) {
    classes.push('is-virtual');
  }
  const vars = color ? `--card-stroke:${color};--card-stroke-w:2.5;--card-fill:color-mix(in srgb, ${color} 12%, var(--color-surface));` : '';
  const label = `${n.title}（${sub}）`;
  let out = `<g class="${classes.join(' ')}" data-id="${n.id}" data-select tabindex="0" role="button" aria-label="${esc(label)}" aria-pressed="${state.selected === n.id}" transform="translate(${p.x} ${p.y})" style="${vars}">`;
  out += `<title>${esc(label)}</title><rect class="stv-card-box" width="${p.w}" height="${p.h}" rx="10"/>`;
  out += `<text class="stv-icon" x="10" y="26">${esc(info.icon)}</text>`;
  out += `<text class="stv-title" x="38" y="25">${esc(fitText(n.title, 13, p.w - 38 - 12))}</text>`;
  out += `<text class="stv-sub" x="38" y="44">${esc(fitText(sub, 11, p.w - 38 - 12))}</text>`;
  // 下辺: 権限のピル（左）と開閉（中央）
  for (const b of m?.badges ?? []) {
    out += `<g class="stv-pill" data-id="${n.id}" data-pill="permissions" role="button" tabindex="0" aria-label="${esc(`${n.title}: ${b.label}。詳細を開く`)}" transform="translate(12 ${p.h - 11})"><rect class="stv-pill-bg" width="76" height="22" rx="11"/><text class="stv-pill-icon" x="14" y="11">${esc(b.icon)}</text><text class="stv-pill-text" x="50" y="11">${esc(b.label)}</text></g>`;
  }
  if (n.children.length > 0) {
    const collapsed = state.collapsed.has(n.id);
    out += `<g class="stv-toggle" data-id="${n.id}" data-toggle role="button" tabindex="0" aria-expanded="${!collapsed}" aria-label="${esc(`${n.title}の子 ${n.children.length} 件を${collapsed ? '開く' : '閉じる'}`)}" transform="translate(${p.w / 2 - 20} ${p.h - 9})"><rect class="stv-toggle-box" width="40" height="18" rx="9"/><text class="stv-toggle-text" x="20" y="9">${collapsed ? `＋${n.children.length}` : '－'}</text></g>`;
  }
  // 右上: アクセス可否の丸印
  if (m?.corner) {
    const c = m.corner;
    out += `<g><title>${esc(c.label)}</title><circle class="stv-corner-${esc(c.state)}" cx="${p.w - 6}" cy="6" r="12"/><text class="stv-corner-icon" x="${p.w - 6}" y="7">${esc(c.icon)}</text></g>`;
  }
  return `${out}</g>`;
}

// ---- 詳細欄 --------------------------------------------------------------
function itemsHtml(items) {
  return `<dl class="stv-items">${items
    .map((it) => {
      const value = it.siteId != null ? `<button type="button" class="stv-link" data-goto="${it.siteId}">${esc(it.value)}</button>` : esc(it.value);
      const icon = it.icon ? `<span class="material-symbols-rounded" aria-hidden="true">${esc(it.icon)}</span>` : '';
      return `<dt>${icon}${esc(it.label)}</dt><dd>${value}</dd>`;
    })
    .join('')}</dl>`;
}

/** 有効なレイヤーが返した、サイトの詳細欄の節（ツリーと ER ビューで共通）。 */
function layerSectionsHtml(id) {
  let html = '';
  for (const l of state.active) {
    for (const s of l.result?.details?.[id] ?? []) {
      html += `<section data-section="${esc(l.id)}"><h3>${esc(s.title)}</h3>${s.items.length ? itemsHtml(s.items) : ''}${s.note ? `<p class="stv-note">${esc(s.note)}</p>` : ''}</section>`;
    }
  }
  return html;
}

/** 無効な権限の対象の節に、権限の編集を開くボタンを足す（権限の編集の節がある＝書き込みが有効なときだけ。承継しているサイトには足さない）。 */
function addInvalidEditButton(box, n) {
  const section = box.querySelector(`[data-section="${INVALID_LAYER_ID}"]`);
  if (!section || state.selected !== n.id || !box.querySelector('[data-section="perm-edit"]') || section.querySelector('[data-invalid-edit]')) {
    return;
  }
  const layer = state.active.find((l) => l.id === INVALID_LAYER_ID);
  if ((layer?.result?.details?.[n.id] ?? []).some(isOwnSection)) {
    section.insertAdjacentHTML('beforeend', editButtonHtml());
  }
}

function renderDetail() {
  const box = $('detail');
  const id = state.selected;
  const n = id == null ? null : state.tree.nodes.get(id);
  if (!n) {
    box.innerHTML = '<p class="stv-detail-empty">サイトのカードを選ぶと、ここに詳細を出します。</p>';
    return;
  }
  const info = n.virtual ? TYPE_INFO.Root : typeInfo(n.type);
  const parent = n.parentNode;
  const base = [
    { label: '種別', value: info.label, icon: info.icon },
    { label: 'サイト ID', value: n.virtual ? '（仮想）' : String(n.id), icon: 'tag' },
    { label: '子のサイト', value: `${n.children.length} 件`, icon: 'subdirectory_arrow_right' },
  ];
  if (parent && !parent.virtual) {
    base.push({ label: '親', value: parent.title, icon: 'north_west', siteId: parent.id });
  } else if (n.orphan) {
    // 親がツリーに無い。ゴミ箱にあるのか、見つからないのか（物理的に削除済み・存在しない）を分けて示す
    base.push(orphanParentItem(n));
  }
  let html = `<h2>${esc(n.title)}</h2><div class="stv-sections"><section data-section="base"><h3>サイト</h3>${itemsHtml(base)}</section>`;
  if (!n.virtual) {
    html += `<section data-section="er"><h3>ER ビュー</h3><p class="stv-note">${n.type === 'Sites' ? 'このフォルダの下のテーブルサイトを ER 図で見ます。' : 'このサイトと、リンクでつながるサイトを ER 図で見ます。'}</p><button type="button" class="vv-btn vv-btn-sm" data-open-er="${n.id}"><span class="material-symbols-rounded" aria-hidden="true">schema</span> ER ビューで開く</button></section>`;
  }
  html += move.sectionHtml(n);
  html += layerSectionsHtml(id);
  if (state.active.length === 0) {
    html += '<section><p class="stv-detail-empty">上のレイヤーを重ねると、承継状態・権限の中身・利用者のアクセスをここに出します。</p></section>';
  }
  box.innerHTML = `${html}</div>`;
  permEdit.mount(n).then(() => addInvalidEditButton(box, n));
  inherit.mount(n);
  if (state.focusSection) {
    box.querySelector(`[data-section="${state.focusSection}"]`)?.classList.add('is-focus');
    box.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
    state.focusSection = null;
  }
}

function select(id, section = null) {
  state.selected = id;
  state.focusSection = section;
  render();
  renderDetail();
}

function centerOn(id) {
  const p = state.layout.index.get(id);
  if (!p) {
    return;
  }
  const vp = viewport();
  const k = state.transform.k;
  state.transform = { k, x: vp.w / 2 - (p.x + p.w / 2) * k, y: vp.h / 2 - (p.y + p.h / 2) * k };
}

function goto(id) {
  state.collapsed = expandAncestors(state.tree, state.collapsed, [id]);
  relayout();
  centerOn(id);
  select(id);
}

// ---- 開閉 ----------------------------------------------------------------
function toggleCollapse(id) {
  const before = state.layout.index.get(id);
  if (state.collapsed.has(id)) {
    state.collapsed.delete(id);
  } else {
    state.collapsed.add(id);
  }
  relayout();
  const after = state.layout.index.get(id);
  if (before && after) {
    state.transform.x += (before.x - after.x) * state.transform.k;
    state.transform.y += (before.y - after.y) * state.transform.k;
  }
  render();
}

// ---- 検索 ----------------------------------------------------------------
function search(query, jump = true) {
  state.matches = findMatches(state.tree, query);
  state.matchIndex = state.matches.length > 0 ? 0 : -1;
  $('search-count').textContent = query.trim() === '' ? '' : `${state.matches.length} 件`;
  if (state.matches.length > 0) {
    state.collapsed = expandAncestors(state.tree, state.collapsed, state.matches);
    relayout();
    if (jump) {
      centerOn(state.matches[0]);
    }
  }
  render();
}

function nextMatch() {
  if (state.matches.length === 0) {
    return;
  }
  state.matchIndex = (state.matchIndex + 1) % state.matches.length;
  centerOn(state.matches[state.matchIndex]);
  render();
}

// ---- パン・ズーム ---------------------------------------------------------
let panZoom = null;
let dragFrame = null;

function startCardDrag(target) {
  const card = target.closest('[data-select]');
  if (!card || target.closest('[data-toggle], [data-pill]')) {
    return null;
  }
  const id = Number(card.dataset.id);
  const direction = state.direction;
  const positions = state.cardPositions[direction];
  const initial = state.layout.index.get(id);
  return {
    move(dx, dy) {
      positions.set(id, { x: initial.x + dx, y: initial.y + dy });
      if (dragFrame == null) {
        dragFrame = requestAnimationFrame(() => {
          dragFrame = null;
          relayout();
          render();
        });
      }
    },
    end() {
      preferences.savePosition(direction, id, positions.get(id));
    },
  };
}

function bindEvents() {
  for (const box of document.querySelectorAll('.stv-layers')) {
    box.addEventListener('click', (e) => {
      const b = e.target.closest('[data-layer]');
      if (b) {
        toggleLayer(b.dataset.layer);
      }
    });
  }
  const onOptionChange = (e) => {
    const sel = e.target.closest('select[data-param-layer]');
    if (!sel) {
      return;
    }
    const entry = state.active.find((l) => l.id === sel.dataset.paramLayer);
    if (!entry) {
      return;
    }
    if (sel.value === '') {
      delete entry.params[sel.dataset.param];
      if (isOptionalLayer(state.layerDefs.find((d) => d.id === entry.id))) {
        loadLayer(entry);
        return;
      }
      entry.result = null;
      refreshLayers();
      return;
    }
    entry.params[sel.dataset.param] = sel.value;
    loadLayer(entry);
  };
  for (const box of document.querySelectorAll('.stv-layer-options')) {
    box.addEventListener('change', onOptionChange);
  }
  $('search').addEventListener('input', (e) => search(e.target.value));
  $('search').addEventListener('keydown', (e) => {
    if (e.key === 'Enter') {
      e.preventDefault();
      nextMatch();
    }
  });
  $('zoom-in').addEventListener('click', () => panZoom.zoomBy(1.2));
  $('zoom-out').addEventListener('click', () => panZoom.zoomBy(1 / 1.2));
  $('zoom-fit').addEventListener('click', fit);
  $('tree-direction').addEventListener('change', (e) => {
    state.direction = e.target.value;
    preferences.saveDirection(state.direction);
    relayout();
    fit();
  });
  $('tree-reset-positions').addEventListener('click', () => {
    state.cardPositions[state.direction].clear();
    preferences.resetPositions(state.direction);
    relayout();
    fit();
  });
  $('expand-all').addEventListener('click', () => {
    state.collapsed = new Set();
    relayout();
    fit();
  });
  $('collapse-all').addEventListener('click', () => {
    state.collapsed = defaultCollapsed(state.tree, 2);
    relayout();
    fit();
  });
  window.addEventListener('hashchange', route);
  window.addEventListener('resize', scheduleRender);
  $('detail').addEventListener('click', (e) => {
    const g = e.target.closest('[data-goto]');
    if (g) {
      goto(Number(g.dataset.goto));
      return;
    }
    const o = e.target.closest('[data-open-er]');
    if (o) {
      er.open(Number(o.dataset.openEr));
      return;
    }
    if (e.target.closest('[data-invalid-edit]')) {
      const edit = $('detail').querySelector('[data-section="perm-edit"]');
      edit?.querySelector('[data-perm-start]')?.click();
      edit?.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
    }
  });

  // クリック（カード・開閉・ピル）。ドラッグした時は、クリックとして扱わない
  const activate = (target) => {
    const toggle = target.closest('[data-toggle]');
    if (toggle) {
      toggleCollapse(Number(toggle.dataset.id));
      return;
    }
    const pill = target.closest('[data-pill]');
    if (pill) {
      select(Number(pill.dataset.id), pill.dataset.pill);
      return;
    }
    const card = target.closest('[data-select]');
    if (card) {
      select(Number(card.dataset.id));
    }
  };
  panZoom = attachPanZoom({
    svg,
    worldId: 'world',
    getTransform: () => state.transform,
    setTransform: (t) => { state.transform = t; },
    onActivate: activate,
    onChange: scheduleRender,
    startTargetDrag: startCardDrag,
  });
}

// ---- 点検ビュー ----------------------------------------------------------
async function loadInspection() {
  const box = $('inspection');
  box.innerHTML = '<p role="status">読み込み中</p>';
  try {
    state.inspection = await getJson('api/inspection');
  } catch (error) {
    box.innerHTML = `<div class="vv-alert vv-alert-danger" role="alert">点検の読み込みに失敗しました: ${esc(error.message)}</div>`;
    return;
  }
  box.innerHTML = renderInspection(state.inspection, esc);
  box.onclick = async (e) => {
    const b = e.target.closest('[data-open]');
    if (!b) {
      return;
    }
    // ツリーへ移り、点検の印（レイヤー）を重ねて、該当のノードへ飛ぶ
    location.hash = '#tree';
    route();
    if (!state.active.some((l) => l.id === 'inspection')) {
      await toggleLayer('inspection');
    }
    goto(Number(b.dataset.open));
  };
}

// 認証が有効なら、ログイン中の名前とログアウトを出す
async function showSession() {
  try {
    const response = await fetch('auth/me', { headers: { Accept: 'application/json' } });
    if (!response.ok) {
      return;
    }
    const me = await response.json();
    if (!me.enabled) {
      return;
    }
    $('session-user').textContent = me.loginId;
    $('session').hidden = false;
    $('account').hidden = !me.account;
    $('logout').addEventListener('click', async () => {
      const response = await fetch('auth/logout', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' });
      let to = 'login/';
      if (response.status === 200) {
        // SAML で入った人は、IdP へも単一ログアウトを頼む（IdP が戻してくる先はログイン画面）
        const body = await response.json().catch(() => ({}));
        if (typeof body.redirect === 'string') {
          to = body.redirect;
        }
      }
      location.replace(to);
    });
  } catch {
    /* 表示だけの補助 */
  }
}

/** ER ビューから、ツリーの該当ノードへ飛ぶ。 */
function openTree(id) {
  location.hash = '#tree';
  route();
  goto(id);
}

// 権限の編集（書き込みが有効なときだけ、詳細欄に出る）
const permEdit = initPermissionsEdit({
  box: $('detail'),
  getJson,
  fetchFn: (url, init) => fetch(withTenant(url, tenant.id), init),
  esc,
  onChanged: async () => { await Promise.all(state.active.map(loadLayer)); },
});
// 権限の承継の切断・復活（書き込みが有効なときだけ、詳細欄に出る）
const inherit = initInherit({
  box: $('detail'),
  getJson,
  fetchFn: (url, init) => fetch(withTenant(url, tenant.id), init),
  esc,
  onChanged: async () => { await Promise.all(state.active.map(loadLayer)); },
});
const er = initEr({ state, getJson, esc, typeInfo, itemsHtml, layerSectionsHtml, openTree, setStatus });
initExport({ state, node: NODE, typeInfo, getJson, er });
const access = initAccess({
  getJson,
  esc,
  openSite: (id) => {
    location.hash = '#tree';
    route();
    goto(id);
  },
});
const usage = initUsage({
  getJson,
  esc,
  openAccess: (userId) => {
    location.hash = '#access';
    route();
    access.showUser(userId);
  },
});
const org = initOrg({
  getJson,
  esc,
  tenantLabel: () => {
    const selected = $('tenant').selectedOptions[0];
    return !$('tenant-box').hidden && selected ? selected.textContent : 'テナント';
  },
  openAccess: async (type, id) => {
    await access.open(type, id);
    location.hash = '#access';
    route();
  },
});
const snapshot = initSnapshot({
  getJson,
  esc,
  getTenantId: () => (tenant.id == null ? null : Number(tenant.id)),
  inTree: (id) => Boolean(state.tree?.nodes.get(id)),
  openSite: (id) => {
    location.hash = '#tree';
    route();
    goto(id);
  },
  showOnTree: async () => {
    location.hash = '#tree';
    route();
    if (!state.active.some((l) => l.id === 'diff')) {
      await toggleLayer('diff');
    }
  },
  onDiff: setDiff,
});
// サイトの移動（#34）。書き込みが無効な環境では、何も出さない。移動の後は、ツリーと重ねたレイヤーを読み直す
async function reloadTree(selectId) {
  const tree = await getJson('api/tree');
  state.tree = buildTree(tree.sites, tree.gone);
  state.collapsed = new Set([...state.collapsed].filter((id) => state.tree.nodes.has(id)));
  relayout();
  for (const entry of state.active) {
    if (state.layerDefs.find((d) => d.id === entry.id)?.local) {
      entry.result = diffResult();
    } else if (entry.result) {
      await loadLayer(entry);
    }
  }
  goto(selectId);
}
const move = initMove({ state, esc, getTenantId: () => tenant.id, reloadTree, onReady: () => state.tree && renderDetail() });
showSession();
boot();
