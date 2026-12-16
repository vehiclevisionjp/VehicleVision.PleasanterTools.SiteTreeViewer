// ER ビューの画面（範囲の選択・描画・選択・ツリーとの行き来）。判定・配置・描画の文字列は lib/er-*.mjs（node テストあり）。
// レイヤーの状態（有効なレイヤー・印・色）は、ツリーと共有する（host.state を読むだけ。ER 専用のレイヤーの実装は持たない）。
import { buildErModel, erFolderOptions, erScopeSuggestions, erSummaryText, ER_LAZY_THRESHOLD } from './lib/er-model.mjs';
import { layoutEr, cullEr, contentBounds } from './lib/er-layout.mjs';
import { renderEr } from './lib/er-render.mjs';
import { erDetailHtml } from './lib/er-detail.mjs';
import { fitTransform } from './lib/tree-layout.mjs';
import { attachPanZoom } from './pan-zoom.js';
import { ER_LEGEND } from './lib/er-render.mjs';

const $ = (id) => document.getElementById(id);
const TOKENS = { surface: '--color-surface', text: '--color-text', muted: '--color-text-muted', borderStrong: '--color-border-strong', primarySubtle: '--color-primary-subtle', primaryEdge: '--color-primary-edge', primaryText: '--color-primary-text', success: '--color-success', danger: '--color-danger', warning: '--color-warning', onFill: '--color-on-fill' };
const INK = Object.fromEntries(Object.entries(TOKENS).map(([k, v]) => [k, `var(${v})`]));
const MIN_K = 0.08;

const screenIcon = (name, x, y, size, fill) => `<text class="er-icon" x="${x + size / 2}" y="${y + size / 2}" style="font-size:${size}px;fill:${fill}">${name}</text>`;
const screenMix = (color, ratio) => `color-mix(in srgb, ${color} ${Math.round(ratio * 100)}%, var(--color-surface))`;

/**
 * @param {{state:object,getJson:(p:string)=>Promise<any>,esc:(s:string)=>string,typeInfo:(t:string)=>object,itemsHtml:Function,layerSectionsHtml:(id:number)=>string,openTree:(id:number)=>void,setStatus:(t:string,e?:boolean)=>void}} host
 */
export function initEr(host) {
  const svg = $('er-canvas');
  const er = {
    report: null,
    scope: { kind: 'all' },
    includeExternal: true,
    showIsolated: false,
    forced: false,
    model: null,
    layout: null,
    selected: null,
    transform: { x: 24, y: 24, k: 1 },
    focusSection: null,
    bound: false,
  };
  let panZoom = null;
  let queued = false;
  $('er-legend').innerHTML = ER_LEGEND.map((x) => `<span class="stv-legend-item"><span class="material-symbols-rounded" aria-hidden="true">${x.icon}</span>${host.esc(x.text)}</span>`).join('');

  const normalize = (t) => String(t).normalize('NFKC').toLowerCase().trim();

  async function show() {
    bind();
    host.setStatus('ER ビューを読み込み中');
    try {
      er.report = await host.getJson('api/links');
    } catch (error) {
      host.setStatus(`リンクの読み込みに失敗しました: ${error.message}`, true);
      return;
    }
    host.setStatus('');
    fillScope();
    rebuild(true);
  }

  /** ツリーの選択から ER を開く。フォルダはその下のテーブル、テーブルはそのサイトと隣。 */
  function open(siteId) {
    const node = host.state.tree?.nodes.get(siteId);
    er.scope = node?.type === 'Sites' ? { kind: 'subtree', id: siteId } : { kind: 'site', id: siteId };
    er.forced = false;
    er.selected = node && node.type !== 'Sites' ? String(siteId) : null;
    location.hash = '#er';
  }

  function fillScope() {
    const tree = host.state.tree;
    const sel = $('er-scope');
    const options = [`<option value="all">すべてのサイト</option>`];
    for (const f of erFolderOptions(tree)) {
      options.push(`<option value="f:${f.id}">${'　'.repeat(f.depth)}${host.esc(f.title)}（テーブル ${f.tables}）</option>`);
    }
    if (er.scope.kind === 'site') {
      const n = tree.nodes.get(er.scope.id);
      options.push(`<option value="s:${er.scope.id}">サイト: ${host.esc(n?.title ?? `ID ${er.scope.id}`)} と隣</option>`);
    }
    sel.innerHTML = options.join('');
    sel.value = er.scope.kind === 'all' ? 'all' : er.scope.kind === 'subtree' ? `f:${er.scope.id}` : `s:${er.scope.id}`;
  }

  function rebuild(refit) {
    const tree = host.state.tree;
    er.model = buildErModel({ tree, report: er.report, scope: er.scope, includeExternal: er.includeExternal, showIsolated: er.showIsolated });
    $('er-summary-text').textContent = `${erSummaryText(er.model.stats)}${er.model.boxCount === 0 ? '' : `（サイト ${er.model.boxCount} 個）`}`;
    er.layout = null;
    const guard = $('er-guard');
    if (er.model.boxCount === 0) {
      guard.hidden = false;
      guard.innerHTML = `<p><span class="material-symbols-rounded" aria-hidden="true">info</span> この範囲に、リンクを持つテーブルサイトはありません。範囲を変えるか、「リンクのない表も出す」を選んでください。</p>`;
    } else if (er.model.boxCount > ER_LAZY_THRESHOLD && !er.forced) {
      const suggestions = erScopeSuggestions(tree, er.report);
      guard.hidden = false;
      guard.innerHTML = `<p><span class="material-symbols-rounded" aria-hidden="true">speed</span> サイトが <strong>${er.model.boxCount}</strong> 個あります（目安は ${ER_LAZY_THRESHOLD} 個まで）。すべてを描くと重くなるため、まだ描いていません。範囲を絞ってください。</p>`
        + (suggestions.length > 0
          ? `<p class="er-guard-list">${suggestions.map((s) => `<button type="button" class="vv-btn vv-btn-sm" data-er-folder="${s.id}"><span class="material-symbols-rounded" aria-hidden="true">folder</span> ${host.esc(s.title)}（${s.boxes}）</button>`).join(' ')}</p>`
          : '')
        + '<p><button type="button" class="vv-btn vv-btn-sm" data-er-force><span class="material-symbols-rounded" aria-hidden="true">play_arrow</span> それでも描く</button></p>';
    } else {
      guard.hidden = true;
      guard.innerHTML = '';
      er.layout = layoutEr(er.model);
    }
    if (er.selected != null && !er.model.nodes.some((n) => n.key === er.selected)) {
      er.selected = null;
    }
    if (refit) {
      fit();
    }
    render();
    renderDetail();
  }

  function viewport() {
    const r = svg.getBoundingClientRect();
    return { w: Math.max(r.width, 1), h: Math.max(r.height, 1) };
  }

  function fit() {
    if (!er.layout) {
      return;
    }
    const b = contentBounds(er.layout);
    const t = fitTransform({ width: b.width, height: b.height }, viewport(), 24, 0.3);
    er.transform = { k: t.k, x: t.x - b.x * t.k, y: t.y - b.y * t.k };
    render();
  }

  function centerOn(key) {
    const p = er.layout?.index.get(key);
    if (!p) {
      return;
    }
    const vp = viewport();
    const k = er.transform.k;
    er.transform = { k, x: vp.w / 2 - (p.x + p.w / 2) * k, y: vp.h / 2 - (p.y + p.h / 2) * k };
    render();
  }

  function schedule() {
    if (queued) {
      return;
    }
    queued = true;
    setTimeout(() => {
      queued = false;
      render();
    }, 60);
  }

  function groupColor(key) {
    const v = host.state.groupColor.get(key);
    return v ? `var(${v})` : 'var(--color-border-strong)';
  }

  function render() {
    if (host.state.view !== 'er') {
      return;
    }
    if (!er.layout) {
      svg.innerHTML = '';
      return;
    }
    const vp = viewport();
    const t = er.transform;
    const view = { x: -t.x / t.k, y: -t.y / t.k, w: vp.w / t.k, h: vp.h / t.k };
    const cull = cullEr(er.layout, view, 200);
    const { defs, body } = renderEr({
      layout: er.layout,
      model: er.model,
      mode: 'screen',
      ink: INK,
      icon: screenIcon,
      mix: screenMix,
      marks: host.state.marks,
      groupColor,
      typeInfo: host.typeInfo,
      selected: er.selected,
      cull,
    });
    svg.innerHTML = `<defs>${defs}</defs><g id="er-world" transform="translate(${t.x} ${t.y}) scale(${t.k})">${body}</g>`;
  }

  function renderDetail() {
    const box = $('er-detail');
    const node = er.selected == null ? null : er.model?.nodes.find((n) => n.key === er.selected);
    if (!node) {
      box.innerHTML = '<p class="stv-detail-empty">サイトを選ぶと、ここにリンク列・ルックアップ・レイヤーの詳細を出します。</p>';
      return;
    }
    box.innerHTML = erDetailHtml({
      model: er.model,
      node,
      typeInfo: host.typeInfo,
      esc: host.esc,
      layerHtml: node.kind === 'missing' ? '' : host.layerSectionsHtml(node.id),
    });
    if (er.focusSection) {
      box.querySelector(`[data-section="${er.focusSection}"]`)?.classList.add('is-focus');
      box.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
      er.focusSection = null;
    }
  }

  function select(key, section = null) {
    er.selected = key;
    er.focusSection = section;
    render();
    renderDetail();
  }

  function setScope(scope) {
    er.scope = scope;
    er.forced = false;
    er.selected = null;
    fillScope();
    rebuild(true);
  }

  function activate(target) {
    const tree = target.closest('[data-er-tree]');
    if (tree) {
      host.openTree(Number(tree.dataset.erTree));
      return;
    }
    const pill = target.closest('[data-er-pill]');
    const box = target.closest('[data-er-key]');
    if (box) {
      select(box.dataset.erKey, pill ? pill.dataset.erPill : null);
    }
  }

  let searchIndex = 0;
  function search(query, advance) {
    const q = normalize(query);
    $('er-search-count').textContent = '';
    if (q === '' || !er.model) {
      return;
    }
    const hits = er.model.nodes.filter((n) => normalize(n.title).includes(q) || String(n.id) === q);
    $('er-search-count').textContent = `${hits.length} 件`;
    if (hits.length === 0 || !er.layout) {
      return;
    }
    searchIndex = advance ? (searchIndex + 1) % hits.length : 0;
    select(hits[searchIndex].key);
    centerOn(hits[searchIndex].key);
  }

  function bind() {
    if (er.bound) {
      return;
    }
    er.bound = true;
    panZoom = attachPanZoom({
      svg,
      worldId: 'er-world',
      getTransform: () => er.transform,
      setTransform: (t) => { er.transform = t; },
      onActivate: activate,
      onChange: schedule,
      minK: MIN_K,
    });
    $('er-zoom-in').addEventListener('click', () => panZoom.zoomBy(1.2));
    $('er-zoom-out').addEventListener('click', () => panZoom.zoomBy(1 / 1.2));
    $('er-zoom-fit').addEventListener('click', fit);
    window.addEventListener('resize', schedule);
    $('er-scope').addEventListener('change', (e) => {
      const v = e.target.value;
      setScope(v === 'all' ? { kind: 'all' } : { kind: v.startsWith('f:') ? 'subtree' : 'site', id: Number(v.slice(2)) });
    });
    $('er-external').addEventListener('change', (e) => {
      er.includeExternal = e.target.checked;
      rebuild(true);
    });
    $('er-isolated').addEventListener('change', (e) => {
      er.showIsolated = e.target.checked;
      rebuild(true);
    });
    $('er-search').addEventListener('input', (e) => search(e.target.value, false));
    $('er-search').addEventListener('keydown', (e) => {
      if (e.key === 'Enter') {
        e.preventDefault();
        search(e.target.value, true);
      }
    });
    $('er-guard').addEventListener('click', (e) => {
      const folder = e.target.closest('[data-er-folder]');
      if (folder) {
        setScope({ kind: 'subtree', id: Number(folder.dataset.erFolder) });
        return;
      }
      if (e.target.closest('[data-er-force]')) {
        er.forced = true;
        rebuild(true);
      }
    });
    $('er-detail').addEventListener('click', (e) => {
      const tree = e.target.closest('[data-er-tree]');
      if (tree) {
        host.openTree(Number(tree.dataset.erTree));
        return;
      }
      const site = e.target.closest('[data-er-scope-site]');
      if (site) {
        setScope({ kind: 'site', id: Number(site.dataset.erScopeSite) });
        select(site.dataset.erScopeSite);
        return;
      }
      const sel = e.target.closest('[data-er-select]');
      if (sel) {
        select(sel.dataset.erSelect);
        centerOn(sel.dataset.erSelect);
        return;
      }
      const goto = e.target.closest('[data-goto]');
      if (goto) {
        host.openTree(Number(goto.dataset.goto));
      }
    });
  }

  return {
    show,
    open,
    /** レイヤーが変わった（印が変わる）。描き直すだけで、配置は変えない。 */
    refresh() {
      if (host.state.view === 'er' && er.model) {
        render();
        renderDetail();
      }
    },
    /** 書き出し用。描いている図（サイトが多すぎて描いていないときは null）。 */
    exportContext() {
      if (!er.layout) {
        return null;
      }
      const scope = er.scope.kind === 'all' ? 'すべてのサイト' : er.scope.kind === 'subtree' ? `フォルダ: ${host.state.tree.nodes.get(er.scope.id)?.title ?? er.scope.id}` : `サイトと隣: ${host.state.tree.nodes.get(er.scope.id)?.title ?? er.scope.id}`;
      return { model: er.model, layout: er.layout, scopeLabel: scope };
    },
  };
}
