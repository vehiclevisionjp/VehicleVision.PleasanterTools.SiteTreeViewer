// ER 図の SVG の部品（サイト・線・注記）を文字列にする。画面と書き出しで同じ関数を使う（モードだけ違う）。DOM に触れない。
//  - screen: 色は CSS の変数（var(--color-…)）を style で指定する。アイコンはフォントの合字。クリックの印（data-*）を付ける
//  - export: 色は実際の値（HEX）を属性で直接指定する。アイコンは字形の輪郭（<path>）。操作の印は付けない
// 文字の見た目は、クラス（er-title など）で決める。画面は sitetree.css、書き出しは <style>（export-er.mjs）が定義する。
import { fitText } from './text-fit.mjs';
import { ER_BOX } from './er-layout.mjs';
import { missingInfo, missingLabel } from './er-model.mjs';

/** ER 図の凡例（画面の HTML と、書き出しの先頭の帯で共通）。icon は Material Symbols の名前。 */
export const ER_LEGEND = [
  { icon: 'arrow_right_alt', text: '矢印 ＝ リンク列（リンクを持つ側 → リンク先）。線に列名' },
  { icon: 'tag', text: 'N・1 ＝ 多重度（リンクを持つ側が N、リンク先が 1）' },
  { icon: 'manage_search', text: 'ルックアップ ＝ リンク先の列の値を入れる（線の 2 行目と、サイトの中の「←」の行）' },
  { icon: 'link_off', text: '赤の破線と ✕ ＝ リンク切れ（リンク先がゴミ箱にある、または見つからない）' },
  { icon: 'delete', text: 'ゴミ箱の印 ＝ リンク先がゴミ箱にある（Pleasanter のゴミ箱から戻せる）' },
  { icon: 'search_off', text: '虫めがねの印 ＝ リンク先が見つからない（物理的に削除済み、または存在しない）' },
  { icon: 'open_in_new', text: '淡い破線のサイト ＝ 範囲の外のサイト' },
];

const DIM = 0.45;
const EXTERNAL = 0.6;

const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const num = (v) => Math.round(v * 100) / 100;

/**
 * @param {object} p
 * @param {{nodes:object[],edges:object[]}} p.layout layoutEr の結果
 * @param {{nodes:object[]}} p.model buildErModel の結果
 * @param {'screen'|'export'} p.mode
 * @param {Record<string,string>} p.ink 色（surface・text・muted・borderStrong・primarySubtle・primaryEdge・primaryText・success・danger・warning・onFill）
 * @param {(name:string,x:number,y:number,size:number,fill:string)=>string} p.icon (x, y) は左上
 * @param {(color:string,ratio:number)=>string} p.mix color を ratio、面の色を 1 - ratio で混ぜた色
 * @param {Map<number,object>} [p.marks] サイト ID → 合成した印（mergeMarks の結果）
 * @param {(key:string)=>string} [p.groupColor] まとまりのキー → 色
 * @param {(type:string)=>{icon:string,label:string}} p.typeInfo
 * @param {string|null} [p.selected] 選んだサイトのキー
 * @param {{nodes:object[],edges:object[]}} [p.cull] 描くサイト・線（省略で全部）
 * @returns {{defs:string,body:string}}
 */
export function renderEr(p) {
  const { layout, mode, ink } = p;
  const marks = p.marks ?? new Map();
  const groupColor = p.groupColor ?? (() => ink.borderStrong);
  const cull = p.cull ?? { nodes: layout.nodes, edges: layout.edges };
  const style = (o) => paint(mode, o);

  const markers = new Map();
  const markerFor = (color) => {
    if (!markers.has(color)) {
      markers.set(color, `erarr${markers.size}`);
    }
    return markers.get(color);
  };

  // 線（先に描く。サイトの下になる）
  let edges = '';
  let labels = '';
  let ends = '';
  for (const e of cull.edges) {
    const linked = p.selected != null && (e.from === p.selected || e.to === p.selected);
    const faded = p.selected != null && !linked;
    const color = e.broken ? ink.danger : linked ? ink.primaryText : ink.muted;
    const width = linked ? 3 : 1.8;
    const dash = e.broken ? '7 5' : null;
    edges += `<path class="er-edge${e.broken ? ' is-broken' : ''}${linked ? ' is-linked' : ''}" data-edge="${esc(e.key)}" d="${e.path}" ${style({ fill: 'none', stroke: color, sw: width, dash, opacity: faded ? 0.3 : null })} marker-end="url(#${markerFor(color)})"/>`;
    ends += endMark(e.start, 'N', ink, mode, faded) + endMark(e.end, '1', ink, mode, faded);
    labels += labelSvg(e, ink, mode, p.icon, faded, linked);
  }

  let boxes = '';
  for (const n of cull.nodes) {
    boxes += boxSvg(n, p, marks.get(n.node.id), style, groupColor);
  }
  const defs = [...markers].map(([color, id]) => `<marker id="${id}" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path d="M0 0L10 5L0 10z" ${mode === 'screen' ? `style="fill:${color}"` : `fill="${color}"`}/></marker>`).join('');
  return { defs, body: `${edges}${boxes}${ends}${labels}` };
}

/** 属性の文字列。screen は style（var() が使える）、export は属性（単体で開ける）。 */
function paint(mode, { fill, stroke, sw, dash, opacity }) {
  const map = [['fill', fill], ['stroke', stroke], [mode === 'screen' ? 'stroke-width' : 'stroke-width', sw], ['stroke-dasharray', dash], ['opacity', opacity]].filter(([, v]) => v != null);
  if (mode === 'screen') {
    return `style="${map.map(([k, v]) => `${k}:${v}`).join(';')}"`;
  }
  return map.map(([k, v]) => `${k}="${v}"`).join(' ');
}

function endMark(point, text, ink, mode, faded) {
  const x = point.x + point.dir * 11;
  const y = point.y - 9;
  const halo = mode === 'screen' ? `style="stroke:${ink.surface}"` : `stroke="${ink.surface}"`;
  return `<text class="er-mult" x="${num(x)}" y="${num(y)}"${faded ? ' opacity="0.3"' : ''} ${halo}>${text}</text>`;
}

function labelSvg(e, ink, mode, icon, faded, linked) {
  const l = e.label;
  const x = l.box.x1;
  const y = l.box.y1;
  const border = e.broken ? ink.danger : linked ? ink.primaryText : ink.muted;
  const rect = paint(mode, { fill: ink.surface, stroke: border, sw: 1.5, dash: e.broken ? '4 3' : null });
  let out = `<g class="er-label${faded ? ' is-faded' : ''}"${faded ? ' opacity="0.3"' : ''}><rect x="${num(x)}" y="${num(y)}" width="${num(l.w)}" height="${num(l.h)}" rx="9" ${rect}/>`;
  const first = fitText(l.first, 11, l.w - 12);
  out += `<text class="er-label1" x="${num(l.x)}" y="${num(y + (l.second ? 11 : 10.5))}">${esc(first)}</text>`;
  if (l.second) {
    const color = e.broken ? ink.danger : ink.primaryText;
    out += icon(e.broken ? 'close' : 'manage_search', x + 6, y + 18, 13, color);
    out += `<text class="er-label2${e.broken ? ' is-broken' : ''}" x="${num(x + 22)}" y="${num(y + 24.5)}">${esc(fitText(l.second, 10, l.w - 28))}</text>`;
  }
  return `${out}</g>`;
}

function boxSvg(p, ctx, m, style, groupColor) {
  const { ink, mode, icon, mix, typeInfo } = ctx;
  const n = p.node;
  const kind = n.kind;
  const selected = ctx.selected === p.key;
  const info = kind === 'missing' ? missingInfo(n.reason) : typeInfo(n.type);
  const group = m?.group != null ? groupColor(m.group) : null;
  const subs = m?.subLabels?.length ? m.subLabels.join(' / ') : null;
  const title = n.title;
  const sub = subs
    ?? (kind === 'missing' ? `${missingLabel(n.reason)}・ID ${n.id}` : n.unreadable ? `ID ${n.id}・設定を読めない` : kind === 'external' ? `範囲外・${info.label}・ID ${n.id}` : `${info.label}・ID ${n.id}`);

  let stroke = group ?? ink.borderStrong;
  let sw = group ? 2.5 : 1.5;
  let fill = group ? mix(group, 0.12) : ink.surface;
  let dash = null;
  let opacity = null;
  let iconColor = ink.primaryText;
  if (kind === 'external') {
    stroke = group ?? ink.muted;
    dash = '6 4';
    opacity = EXTERNAL;
  } else if (kind === 'missing') {
    stroke = ink.danger;
    sw = 2;
    dash = '7 5';
    fill = mix(ink.danger, 0.1);
    iconColor = ink.danger;
  } else if (n.unreadable) {
    stroke = ink.warning ?? ink.muted;
    sw = 2.5;
  }
  if (selected) {
    stroke = ink.primaryText;
    sw = 3.5;
  }
  if (m?.dim) {
    opacity = DIM;
  }

  const label = `${title}（${sub}）`;
  const cls = ['er-box', `is-${kind}`, selected ? 'is-selected' : '', m?.dim ? 'is-dim' : ''].filter(Boolean).join(' ');
  const interactive = mode === 'screen'
    ? ` data-er-key="${esc(p.key)}" tabindex="0" role="button" aria-label="${esc(label)}" aria-pressed="${selected}"`
    : '';
  let out = `<g class="${cls}"${interactive} transform="translate(${num(p.x)} ${num(p.y)})"${mode === 'export' && opacity != null ? ` opacity="${opacity}"` : ''}><title>${esc(label)}</title>`;
  const boxStyle = style({ fill, stroke, sw, dash, opacity: mode === 'screen' ? opacity : null });
  out += `<rect class="er-box-rect" width="${p.w}" height="${p.h}" rx="10" ${boxStyle}/>`;
  out += icon(info.icon, 10, 6, 20, iconColor);
  out += `<text class="er-title" x="38" y="22">${esc(fitText(title, 13, p.w - 38 - 30))}</text>`;
  out += `<text class="er-sub" x="38" y="39">${esc(fitText(sub, 11, p.w - 38 - 30))}</text>`;

  // 行（リンク列と、ルックアップで埋まる列）
  const rows = n.rows;
  const shown = rows.slice(0, ER_BOX.maxRows);
  const rowY = ER_BOX.headerH + 2;
  shown.forEach((r, i) => {
    const y = rowY + i * ER_BOX.rowH;
    const text = r.kind === 'link' ? `${r.column} → ${r.targetTitle}` : `${r.column} ← ${r.targetTitle}.${r.from}`;
    const color = r.kind === 'link' ? (r.targetMissing ? ink.danger : ink.muted) : ink.primaryText;
    out += icon(r.kind === 'link' ? (r.targetMissing ? 'link_off' : 'link') : 'manage_search', 12, y + 3, 14, color);
    out += `<text class="er-row" x="32" y="${y + 10.5}">${esc(fitText(text, 11, p.w - 32 - 10))}</text>`;
  });
  if (rows.length > shown.length) {
    out += `<text class="er-row is-muted" x="32" y="${rowY + shown.length * ER_BOX.rowH + 10.5}">ほか ${rows.length - shown.length} 行（詳細欄に全部）</text>`;
  }

  // 権限のピル（左下）・アクセスの丸印（右上）・ツリーへ（右下）
  for (const b of m?.badges ?? []) {
    out += `<g class="er-pill"${mode === 'screen' ? ` data-er-pill="permissions" role="button" tabindex="0" aria-label="${esc(`${n.title}: ${b.label}。詳細を開く`)}"` : ''} transform="translate(12 ${p.h - 11})"><rect width="76" height="22" rx="11" ${style({ fill: ink.primarySubtle, stroke: ink.primaryEdge, sw: 1.5 })}/>${icon(b.icon, 7, 4, 14, ink.primaryText)}<text class="er-pill-text" x="50" y="11.5">${esc(b.label)}</text></g>`;
  }
  if (m?.corner) {
    const k = m.corner;
    const c = k.state === 'ok' ? ink.success : k.state === 'deny' ? ink.danger : k.state === 'warn' ? (ink.warning ?? ink.muted) : ink.muted;
    out += `<g><title>${esc(k.label)}</title><circle cx="${p.w - 6}" cy="6" r="12" ${style({ fill: c })}/>${icon(k.icon, p.w - 6 - 7.5, 6 - 7.5, 15, ink.onFill)}</g>`;
  } else if (n.unreadable) {
    out += `<g><title>${esc(`設定を読めない: ${n.unreadable}`)}</title><circle cx="${p.w - 6}" cy="6" r="12" ${style({ fill: ink.warning ?? ink.muted })}/>${icon('warning', p.w - 6 - 7.5, 6 - 7.5, 15, ink.onFill)}</g>`;
  } else if (kind === 'missing') {
    out += `<g><title>${esc(`リンク切れ（${missingLabel(n.reason)}）`)}</title><circle cx="${p.w - 6}" cy="6" r="12" ${style({ fill: ink.danger })}/>${icon('close', p.w - 6 - 7.5, 6 - 7.5, 15, ink.onFill)}</g>`;
  }
  if (mode === 'screen' && kind !== 'missing') {
    out += `<g class="er-tree-btn" data-er-tree="${n.id}" role="button" tabindex="0" aria-label="${esc(`${n.title}をツリーで見る`)}" transform="translate(${p.w - 20} ${p.h})"><title>ツリーで見る</title><circle r="12" ${style({ fill: ink.surface, stroke: ink.borderStrong, sw: 1.5 })}/>${icon('account_tree', -7, -7, 14, ink.primaryText)}</g>`;
  }
  return `${out}</g>`;
}
