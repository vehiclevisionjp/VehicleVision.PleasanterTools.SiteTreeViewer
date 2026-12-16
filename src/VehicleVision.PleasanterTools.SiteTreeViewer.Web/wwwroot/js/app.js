// サイトツリービューアの画面。ベース（樹形図・開閉・検索・パン／ズーム）は、レイヤーの種類を知らない。
// レイヤーが返した「印」を、サイト ID をキーに重ねるだけ（lib/layers.mjs の registerLayer で画面側の登録）。
import { buildTree, cullNodes, defaultCollapsed, expandAncestors, findMatches, fitTransform, layoutTree } from './lib/tree-layout.mjs';
import { hullPathForRects } from './lib/hull.mjs';
import { fitText } from './lib/text-fit.mjs';
import { getLayerUi, mergeMarks } from './lib/layers.mjs';
import { initExport } from './export-ui.js';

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
const $ = (id) => document.getElementById(id);
const svg = $('canvas');

const state = {
  tree: null,
  collapsed: new Set(),
  layout: null,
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
  linksReport: null,
};

const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const typeInfo = (t) => TYPE_INFO[t] ?? { icon: 'description', label: t };

async function getJson(path) {
  const response = await fetch(path, { headers: { Accept: 'application/json' } });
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
  const el = $('status');
  el.textContent = text;
  el.setAttribute('role', isError ? 'alert' : 'status');
}

// ---- 起動 ----------------------------------------------------------------
async function boot() {
  try {
    const [views, tree, layers] = await Promise.all([getJson('api/views'), getJson('api/tree'), getJson('api/layers')]);
    renderViews(views);
    state.layerDefs = layers;
    renderLayerButtons();
    state.tree = buildTree(tree.sites);
    state.collapsed = defaultCollapsed(state.tree, 2);
    relayout();
    fit();
    setStatus(tree.sites.length === 0 ? 'サイトがありません' : '');
    bindEvents();
    route();
  } catch (error) {
    setStatus(`読み込みに失敗しました: ${error.message}`, true);
  }
}

// ---- ビュー --------------------------------------------------------------
function renderViews(views) {
  $('views').innerHTML = views
    .map((v) => `<a href="#${esc(v.id)}" data-view="${esc(v.id)}"><span class="material-symbols-rounded" aria-hidden="true" style="vertical-align:middle;font-size:20px">${esc(v.icon)}</span> ${esc(v.name)}</a>`)
    .join('');
}

function route() {
  const view = location.hash.replace('#', '') || 'tree';
  const name = view === 'inspection' ? 'inspection' : 'tree';
  $('view-tree').hidden = name !== 'tree';
  $('view-inspection').hidden = name !== 'inspection';
  for (const a of document.querySelectorAll('#views a')) {
    if (a.dataset.view === name) {
      a.setAttribute('aria-current', 'page');
    } else {
      a.removeAttribute('aria-current');
    }
  }
  if (name === 'inspection') {
    loadInspection();
  } else {
    render();
  }
}

// ---- レイヤー ------------------------------------------------------------
function renderLayerButtons() {
  $('layers').innerHTML = state.layerDefs
    .map((d) => `<button type="button" class="stv-layer-btn" data-layer="${esc(d.id)}" aria-pressed="false" title="${esc(d.description)}"><span class="material-symbols-rounded" aria-hidden="true">${esc(d.icon)}</span>${esc(d.name)}<span class="material-symbols-rounded stv-check" aria-hidden="true">check</span></button>`)
    .join('');
}

async function toggleLayer(id) {
  const index = state.active.findIndex((l) => l.id === id);
  if (index >= 0) {
    state.active.splice(index, 1);
    refreshLayers();
    return;
  }
  const def = state.layerDefs.find((d) => d.id === id);
  const entry = { id, params: {}, result: null, loading: false };
  state.active.push(entry);
  if (def.parameters.length > 0) {
    refreshLayers();
    await ensureUsers();
    renderLayerOptions();
    return; // 利用者を選んだ時に読む
  }
  await loadLayer(entry);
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

function refreshLayers() {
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
}

function renderLayerOptions() {
  const box = $('layer-options');
  const withParams = state.active.filter((l) => state.layerDefs.find((d) => d.id === l.id).parameters.length > 0);
  if (withParams.length === 0) {
    box.hidden = true;
    box.innerHTML = '';
    return;
  }
  box.hidden = false;
  box.innerHTML = withParams
    .map((l) => {
      const def = state.layerDefs.find((d) => d.id === l.id);
      return def.parameters
        .map((p) => {
          const options = (state.users ?? [])
            .map((u) => `<option value="${u.userId}"${String(u.userId) === l.params[p.name] ? ' selected' : ''}>${esc(u.name)}（${esc(u.loginId)}）${u.deptName ? ` / ${esc(u.deptName)}` : ''}${u.disabled ? ' [無効]' : ''}</option>`)
            .join('');
          return `<label>${esc(def.name)}: ${esc(p.label)} <select data-param-layer="${esc(l.id)}" data-param="${esc(p.name)}"><option value="">選択してください</option>${options}</select></label>`;
        })
        .join('');
    })
    .join('');
  const waiting = withParams.filter((l) => !l.result && !l.loading);
  if (waiting.length > 0) {
    setStatus('利用者を 1 人選んでください');
  }
}

function renderLegend() {
  const box = $('legend');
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
  box.hidden = parts.length === 0;
  box.innerHTML = parts.join('');
}

// ---- レイアウト・描画 -----------------------------------------------------
function relayout() {
  state.layout = layoutTree(state.tree, state.collapsed, NODE);
}

function viewport() {
  const r = svg.getBoundingClientRect();
  return { w: Math.max(r.width, 1), h: Math.max(r.height, 1) };
}

function fit() {
  state.transform = fitTransform(state.layout, viewport());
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
  const sub = m?.subLabels.length ? m.subLabels.join(' / ') : n.virtual ? `${n.children.length} 件の最上位サイト` : `${info.label}${n.orphan ? '・親が見つからない' : ''}`;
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
    base.push({ label: '親', value: `見つからない（ID ${n.parentId}）`, icon: 'warning' });
  }
  let html = `<h2>${esc(n.title)}</h2><div class="stv-sections"><section data-section="base"><h3>サイト</h3>${itemsHtml(base)}</section>`;
  for (const l of state.active) {
    for (const s of l.result?.details?.[id] ?? []) {
      html += `<section data-section="${esc(l.id)}"><h3>${esc(s.title)}</h3>${s.items.length ? itemsHtml(s.items) : ''}${s.note ? `<p class="stv-note">${esc(s.note)}</p>` : ''}</section>`;
    }
  }
  if (state.active.length === 0) {
    html += '<section><p class="stv-detail-empty">上のレイヤーを重ねると、承継状態・権限の中身・利用者のアクセスをここに出します。</p></section>';
  }
  box.innerHTML = `${html}</div>`;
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
function zoomAt(factor, cx, cy) {
  const t = state.transform;
  const k = Math.min(2.5, Math.max(0.15, t.k * factor));
  const f = k / t.k;
  state.transform = { k, x: cx - (cx - t.x) * f, y: cy - (cy - t.y) * f };
  document.getElementById('world')?.setAttribute('transform', `translate(${state.transform.x} ${state.transform.y}) scale(${k})`);
  scheduleRender();
}

function bindEvents() {
  $('layers').addEventListener('click', (e) => {
    const b = e.target.closest('[data-layer]');
    if (b) {
      toggleLayer(b.dataset.layer);
    }
  });
  $('layer-options').addEventListener('change', (e) => {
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
      entry.result = null;
      refreshLayers();
      return;
    }
    entry.params[sel.dataset.param] = sel.value;
    loadLayer(entry);
  });
  $('search').addEventListener('input', (e) => search(e.target.value));
  $('search').addEventListener('keydown', (e) => {
    if (e.key === 'Enter') {
      e.preventDefault();
      nextMatch();
    }
  });
  $('zoom-in').addEventListener('click', () => zoomAt(1.2, viewport().w / 2, viewport().h / 2));
  $('zoom-out').addEventListener('click', () => zoomAt(1 / 1.2, viewport().w / 2, viewport().h / 2));
  $('zoom-fit').addEventListener('click', fit);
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
  let drag = null;
  svg.addEventListener('pointerdown', (e) => {
    if (e.button !== 0) {
      return;
    }
    drag = { x: e.clientX, y: e.clientY, tx: state.transform.x, ty: state.transform.y, moved: false, target: e.target };
  });
  svg.addEventListener('pointermove', (e) => {
    if (!drag) {
      return;
    }
    const dx = e.clientX - drag.x;
    const dy = e.clientY - drag.y;
    if (!drag.moved && Math.hypot(dx, dy) > 4) {
      drag.moved = true;
      svg.classList.add('is-panning');
      svg.setPointerCapture(e.pointerId);
    }
    if (drag.moved) {
      state.transform.x = drag.tx + dx;
      state.transform.y = drag.ty + dy;
      document.getElementById('world')?.setAttribute('transform', `translate(${state.transform.x} ${state.transform.y}) scale(${state.transform.k})`);
      scheduleRender();
    }
  });
  const end = (e) => {
    if (!drag) {
      return;
    }
    const wasClick = !drag.moved;
    const target = drag.target;
    drag = null;
    svg.classList.remove('is-panning');
    if (wasClick) {
      activate(target);
    }
    if (e.pointerId != null && svg.hasPointerCapture?.(e.pointerId)) {
      svg.releasePointerCapture(e.pointerId);
    }
  };
  svg.addEventListener('pointerup', end);
  svg.addEventListener('pointercancel', () => {
    drag = null;
    svg.classList.remove('is-panning');
  });
  svg.addEventListener('wheel', (e) => {
    e.preventDefault();
    const r = svg.getBoundingClientRect();
    zoomAt(e.deltaY < 0 ? 1.1 : 1 / 1.1, e.clientX - r.left, e.clientY - r.top);
  }, { passive: false });
  svg.addEventListener('keydown', (e) => {
    if ((e.key === 'Enter' || e.key === ' ') && e.target !== svg) {
      e.preventDefault();
      activate(e.target);
    }
  });
}

// ---- 点検ビュー ----------------------------------------------------------
async function loadInspection() {
  const box = $('inspection');
  if (state.linksReport) {
    return;
  }
  box.innerHTML = '<p role="status">読み込み中</p>';
  try {
    state.linksReport = await getJson('api/links');
  } catch (error) {
    box.innerHTML = `<div class="vv-alert vv-alert-danger" role="alert">点検の読み込みに失敗しました: ${esc(error.message)}</div>`;
    return;
  }
  const r = state.linksReport;
  const reason = { Deleted: '削除済み', Missing: '存在しない' };
  const summary = `<p>リンク ${r.relations.length} 本（${r.entities.length} 個のテーブルサイト）。リンク切れ ${r.broken.length} 件。設定を読めないサイト ${r.unreadable.length} 件。</p>`;
  const broken = r.broken.length === 0
    ? '<div class="vv-empty">リンク切れはありません。</div>'
    : `<div class="vv-table-wrap"><table class="vv-table"><caption>リンク切れ</caption><thead><tr><th scope="col">サイト</th><th scope="col">リンク列</th><th scope="col">リンク先のサイト ID</th><th scope="col">状態</th></tr></thead><tbody>${r.broken
      .map((b) => `<tr><td><button type="button" class="stv-link" data-open="${b.sourceSiteId}">${esc(b.sourceTitle || `ID ${b.sourceSiteId}`)}</button>（ID ${b.sourceSiteId}）</td><td>${esc(b.columnName)}</td><td>${b.targetSiteId}</td><td><span class="vv-badge vv-badge-${b.reason === 'Deleted' ? 'warning' : 'danger'}"><span class="material-symbols-rounded" aria-hidden="true" style="font-size:16px;vertical-align:middle">${b.reason === 'Deleted' ? 'delete' : 'link_off'}</span> ${reason[b.reason]}</span></td></tr>`)
      .join('')}</tbody></table></div>`;
  const unreadable = r.unreadable.length === 0
    ? ''
    : `<h2>設定を読めないサイト</h2><div class="vv-table-wrap"><table class="vv-table"><thead><tr><th scope="col">サイト</th><th scope="col">理由</th></tr></thead><tbody>${r.unreadable
      .map((u) => `<tr><td><button type="button" class="stv-link" data-open="${u.siteId}">${esc(u.title)}</button>（ID ${u.siteId}）</td><td>${esc(u.reason)}</td></tr>`)
      .join('')}</tbody></table></div>`;
  box.innerHTML = `${summary}<h2>リンク切れ</h2>${broken}${unreadable}`;
  box.onclick = (e) => {
    const b = e.target.closest('[data-open]');
    if (b) {
      location.hash = '#tree';
      requestAnimationFrame(() => goto(Number(b.dataset.open)));
    }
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

initExport({ state, node: NODE, typeInfo, getJson });
showSession();
boot();
