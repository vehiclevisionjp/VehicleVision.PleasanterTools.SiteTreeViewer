// ツリーの書き出し（SVG）。画面から切り離した純粋な関数（DOM に触れない）。
// 画面の SVG は CSS の変数（var()・color-mix()）に頼っているため、そのままでは単体のファイルで色が出ない。
// ここでは、テーマのトークンを実際の値へ解決した HEX を、<style> と属性へ直接埋め込む（Inkscape・Office でも開ける）。
// 背景は不透明な矩形で持たせる。アイコンはフォントではなく輪郭（export-icons.mjs）で描くので、フォントがなくても同じ形になる。
import { hullPathForRects } from './hull.mjs';
import { fitText } from './text-fit.mjs';
import { ICON_PATHS } from './export-icons.mjs';
import { orphanSuffix } from './gone.mjs';

/** 書き出しの色に使うトークン（画面の colors-explicit.css の名前）。 */
export const PALETTE_KEYS = [
  '--color-surface', '--color-bg', '--color-text', '--color-text-muted', '--color-border', '--color-border-strong',
  '--color-primary', '--color-primary-subtle', '--color-primary-edge', '--color-primary-text', '--color-accent',
  '--color-success', '--color-danger', '--color-on-fill',
  '--color-chart-1', '--color-chart-2', '--color-chart-3', '--color-chart-4', '--color-chart-5', '--color-chart-6',
];

// 書体は同梱フォントを埋め込まず、並びで指定する（日本語フォントの埋め込みは容量が大きい）。端末にある書体で描かれる
export const FONT_BODY = "'Zen Kaku Gothic New','Hiragino Sans','Yu Gothic UI','Yu Gothic',Meiryo,system-ui,sans-serif";
export const FONT_HEADING = `'Zen Maru Gothic',${FONT_BODY}`;

const DIM_OPACITY = 0.45;

export const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const num = (v) => Math.round(v * 100) / 100;

/** `#rrggbb`（または `#rgb`）を [r,g,b] にする。解釈できなければ null。 */
export function parseHex(color) {
  const m = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(String(color).trim());
  if (!m) {
    return null;
  }
  const h = m[1].length === 3 ? [...m[1]].map((c) => c + c).join('') : m[1];
  return [0, 2, 4].map((i) => parseInt(h.slice(i, i + 2), 16));
}

/** CSS の color-mix(in srgb, a ratio, b) と同じ（a を ratio、b を 1 - ratio）。`#rrggbb` で返す。 */
export function mixHex(a, b, ratio) {
  const ca = parseHex(a);
  const cb = parseHex(b);
  if (!ca || !cb) {
    return a;
  }
  const out = ca.map((v, i) => Math.round(v * ratio + cb[i] * (1 - ratio)));
  return `#${out.map((v) => v.toString(16).padStart(2, '0')).join('')}`;
}

/** 字形の輪郭で描いたアイコン。(x, y) は左上、size は一辺。未知の名前は何も描かない。 */
export function iconSvg(name, x, y, size, fill) {
  const d = ICON_PATHS[name];
  if (!d) {
    return '';
  }
  return `<path transform="translate(${num(x)} ${num(y + size)}) scale(${num(size / 960)})" fill="${fill}" d="${d}"/>`;
}

export function requireColors(palette) {
  const missing = PALETTE_KEYS.filter((k) => !parseHex(palette?.[k] ?? ''));
  if (missing.length > 0) {
    throw new Error(`palette is missing: ${missing.join(', ')}`);
  }
}

function styleBlock(c) {
  return `<style>
text{font-family:${FONT_BODY}}
.title{fill:${c.text};font-family:${FONT_HEADING};font-size:13px;font-weight:700}
.sub{fill:${c.muted};font-size:11px}
.cap{fill:${c.muted};font-size:12px}
.legend-title{fill:${c.muted};font-size:12px;font-weight:700}
.legend-text{fill:${c.text};font-size:12px}
.toggle-text{fill:${c.text};font-size:11px;font-weight:700;text-anchor:middle;dominant-baseline:central}
.symbol{fill:${c.text};font-size:13px;font-weight:700;text-anchor:middle;dominant-baseline:central}
.pill-text{fill:${c.primaryText};font-size:11px;font-weight:700;text-anchor:middle;dominant-baseline:central}
</style>`;
}

/**
 * ツリー（layoutTree の結果）を、単体で開ける SVG の文字列にする。
 * @param {object} p
 * @param {{nodes:object[],edges:object[],left?:number,top?:number,width:number,height:number}} p.layout layoutTree の結果（x・y はカードの左上）
 * @param {Map<number,object>} p.marks サイト ID → 合成した印（mergeMarks の結果）
 * @param {Map<string,string>} p.groupColors まとまりのキー → トークン名（例 `--color-chart-1`）
 * @param {Record<string,string>} p.palette トークン名 → `#rrggbb`（PALETTE_KEYS を全部）
 * @param {(type:string)=>{icon:string,label:string}} p.typeInfo
 * @param {Set<number>} [p.dimIds] 薄く描くサイト（絞り込みの結果の祖先など）
 * @param {string} [p.caption] 先頭の 1 行（範囲・日時）
 * @param {{title:string,items:{swatch?:string,icon?:string,text:string}[]}[]} [p.legend] 凡例（swatch はトークン名）
 * @param {string} [p.title] 文書の題
 * @returns {{svg:string,width:number,height:number}}
 */
export function buildTreeSvg(p) {
  const { layout, marks, groupColors, palette, typeInfo } = p;
  requireColors(palette);
  const col = (token) => palette[token];
  const c = {
    surface: col('--color-surface'), text: col('--color-text'), muted: col('--color-text-muted'), border: col('--color-border'),
    borderStrong: col('--color-border-strong'), primarySubtle: col('--color-primary-subtle'), primaryEdge: col('--color-primary-edge'),
    primaryText: col('--color-primary-text'), success: col('--color-success'), danger: col('--color-danger'), onFill: col('--color-on-fill'),
    warning: parseHex(palette['--color-warning'] ?? '') ? palette['--color-warning'] : col('--color-text-muted'),
  };
  const dimIds = p.dimIds ?? new Set();
  const groupColor = (key) => {
    const token = groupColors.get(key);
    return token ? col(token) ?? c.borderStrong : c.borderStrong;
  };

  const pad = 24;
  const head = headerSvg(p, c, col, pad);
  const contentW = Math.max(layout.width, head.minWidth);
  const width = Math.ceil(contentW + pad * 2);
  const ox = pad + (contentW - layout.width) / 2 - (layout.left ?? 0);
  const oy = pad + head.height - (layout.top ?? 0);
  const height = Math.ceil(pad + head.height + layout.height + pad);

  // まとまり（点線の輪郭）
  const byGroup = new Map();
  for (const n of layout.nodes) {
    const g = marks.get(n.id)?.group;
    if (g != null) {
      (byGroup.get(g) ?? byGroup.set(g, []).get(g)).push(n);
    }
  }
  let hulls = '';
  for (const [key, members] of byGroup) {
    if (members.length >= 2) {
      const color = groupColor(key);
      hulls += `<path fill="${color}" fill-opacity="0.14" stroke="${color}" stroke-width="2.5" stroke-dasharray="8 6" d="${hullPathForRects(members, 14, 18)}"/>`;
    }
  }

  // 枝・枝の印
  const markers = new Map();
  const markerFor = (color) => {
    if (!markers.has(color)) {
      markers.set(color, `arr${markers.size}`);
    }
    return markers.get(color);
  };
  let edges = '';
  let symbols = '';
  for (const e of layout.edges) {
    const m = marks.get(e.to);
    let stroke = c.borderStrong;
    let width = 1.5;
    let dash = '';
    if (m?.branch === 'solid') {
      stroke = groupColor(m.group);
      width = 3.5;
    } else if (m?.branch === 'dotted') {
      stroke = c.muted;
      width = 2;
      dash = ' stroke-dasharray="5 5"';
    }
    edges += `<path fill="none" stroke="${stroke}" stroke-width="${width}"${dash} marker-end="url(#${markerFor(stroke)})" d="${e.path}"/>`;
    if (m?.branchSymbol) {
      symbols += `<g><title>${esc(m.branchSymbolLabel ?? m.branchSymbol)}</title><circle cx="${e.mid.x}" cy="${e.mid.y}" r="12" fill="${c.surface}" stroke="${c.muted}" stroke-width="1.5"/><text class="symbol" x="${e.mid.x}" y="${e.mid.y}">${esc(m.branchSymbol)}</text></g>`;
    }
  }

  let cards = '';
  for (const n of layout.nodes) {
    cards += cardSvg(n, marks.get(n.id), { c, groupColor, typeInfo, dim: dimIds.has(n.id) });
  }

  const defs = [...markers].map(([color, id]) => `<marker id="${id}" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path d="M0 0L10 5L0 10z" fill="${color}"/></marker>`).join('');
  const title = esc(p.title ?? 'サイトツリー');
  const svg = `<?xml version="1.0" encoding="UTF-8"?>
<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}" role="img" aria-label="${title}">
<title>${title}</title>
${styleBlock(c)}
<defs>${defs}</defs>
<rect width="${width}" height="${height}" fill="${c.surface}"/>
${head.svg}<g transform="translate(${num(ox)} ${num(oy)})">${hulls}${edges}${symbols}${cards}</g>
</svg>
`;
  return { svg, width, height };
}

function cardSvg(n, m, { c, groupColor, typeInfo, dim }) {
  const node = n.node;
  const info = node.virtual ? typeInfo('Root') : typeInfo(node.type);
  const sub = m?.subLabels?.length
    ? m.subLabels.join(' / ')
    : node.virtual ? `${node.children.length} 件の最上位サイト` : `${info.label}${orphanSuffix(node)}`;
  const color = m?.group != null ? groupColor(m.group) : null;
  const fill = node.virtual ? c.primarySubtle : color ? mixHex(color, c.surface, 0.12) : c.surface;
  const stroke = color ?? c.borderStrong;
  const strokeW = color ? 2.5 : 1.5;
  const label = `${node.title}（${sub}）`;
  const faded = dim || m?.dim;
  let out = `<g${faded ? ` opacity="${DIM_OPACITY}"` : ''} transform="translate(${n.x} ${n.y})"><title>${esc(label)}</title>`;
  out += `<rect width="${n.w}" height="${n.h}" rx="10" fill="${fill}" stroke="${stroke}" stroke-width="${strokeW}"/>`;
  out += iconSvg(info.icon, 10, 6, 20, c.primaryText);
  out += `<text class="title" x="38" y="25">${esc(fitText(node.title, 13, n.w - 38 - 12))}</text>`;
  out += `<text class="sub" x="38" y="44">${esc(fitText(sub, 11, n.w - 38 - 12))}</text>`;
  for (const b of m?.badges ?? []) {
    out += `<g transform="translate(12 ${n.h - 11})"><rect width="76" height="22" rx="11" fill="${c.primarySubtle}" stroke="${c.primaryEdge}" stroke-width="1.5"/>${iconSvg(b.icon, 7, 4, 14, c.primaryText)}<text class="pill-text" x="50" y="11">${esc(b.label)}</text></g>`;
  }
  if (node.children.length > 0) {
    const collapsed = n.hiddenChildren > 0;
    out += `<g transform="translate(${n.w / 2 - 20} ${n.h - 9})"><rect width="40" height="18" rx="9" fill="${c.surface}" stroke="${c.borderStrong}" stroke-width="1.5"/><text class="toggle-text" x="20" y="9">${collapsed ? `＋${node.children.length}` : '－'}</text></g>`;
  }
  if (m?.corner) {
    const k = m.corner;
    const fillCorner = k.state === 'ok' ? c.success : k.state === 'deny' ? c.danger : k.state === 'warn' ? c.warning : c.muted;
    out += `<g><title>${esc(k.label)}</title><circle cx="${n.w - 6}" cy="6" r="12" fill="${fillCorner}"/>${iconSvg(k.icon, n.w - 6 - 7.5, 7 - 7.5, 15, c.onFill)}</g>`;
  }
  return `${out}</g>`;
}

/** 先頭の帯（範囲・日時の 1 行と、凡例）。高さと、必要な最小の幅を返す。 */
export function headerSvg(p, c, col, pad) {
  const legend = p.legend ?? [];
  if (!p.caption && legend.length === 0) {
    return { svg: '', height: 0, minWidth: 0 };
  }
  // 長い 1 項目（注記など）が切れないよう、最も長い項目が収まる幅を下限にする（上限 1600）
  const widest = Math.max(0, ...legend.flatMap((g) => g.items.map((i) => textW(g.title, 12) + 12 + 22 + textW(i.text, 12) + 16)));
  const minWidth = Math.min(1600, Math.max(520, Math.ceil(widest)));
  const maxX = Math.max(p.layout.width, minWidth);
  let out = '';
  let y = pad;
  if (p.caption) {
    out += `<text class="cap" x="${pad}" y="${y + 12}">${esc(p.caption)}</text>`;
    y += 24;
  }
  for (const group of legend) {
    let x = pad;
    let rowY = y;
    const advance = (w) => {
      if (x + w > pad + maxX && x > pad) {
        x = pad;
        rowY += 24;
      }
    };
    out += `<text class="legend-title" x="${x}" y="${rowY + 12}">${esc(group.title)}</text>`;
    x += textW(group.title, 12) + 12;
    for (const item of group.items) {
      const w = 22 + textW(item.text, 12) + 16;
      advance(w);
      if (item.swatch) {
        const color = col(item.swatch) ?? c.borderStrong;
        out += `<rect x="${x}" y="${rowY + 2}" width="18" height="12" rx="3" fill="${mixHex(color, c.surface, 0.18)}" stroke="${color}" stroke-width="2"/>`;
      } else if (item.icon) {
        out += iconSvg(item.icon, x, rowY - 1, 18, c.muted);
      }
      out += `<text class="legend-text" x="${x + 24}" y="${rowY + 12}">${esc(item.text)}</text>`;
      x += w;
    }
    y = rowY + 28;
  }
  return { svg: out, height: y - pad + 8, minWidth };
}

// 全角は 1em、半角は 0.55em の見積もり（text-fit.mjs と同じ）
function textW(text, size) {
  let em = 0;
  for (const ch of text) {
    em += /[\u0000-\u007f｡-ﾟ]/.test(ch) ? 0.55 : 1;
  }
  return em * size;
}
