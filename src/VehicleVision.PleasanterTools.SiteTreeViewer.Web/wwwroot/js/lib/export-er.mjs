// ER 図の書き出し（SVG）。画面と同じ描画の関数（er-render.mjs の export モード）で、単体で開ける SVG の文字列にする。
// 配色・背景・アイコン・書体の考え方は、ツリーの書き出し（export-svg.mjs）と同じ。
import { FONT_BODY, FONT_HEADING, esc, headerSvg, iconSvg, mixHex, parseHex, requireColors } from './export-svg.mjs';
import { renderEr } from './er-render.mjs';
import { contentBounds } from './er-layout.mjs';

/** 書き出しの色に使う、あれば使うトークン（無ければ代わりの色）。 */
export const OPTIONAL_PALETTE_KEYS = ['--color-warning'];

function styleBlock(c) {
  return `<style>
text{font-family:${FONT_BODY}}
.er-title{fill:${c.text};font-family:${FONT_HEADING};font-size:13px;font-weight:700}
.er-sub{fill:${c.muted};font-size:11px}
.er-row{fill:${c.text};font-size:11px}
.er-row.is-muted{fill:${c.muted}}
.er-label1{fill:${c.text};font-size:11px;font-weight:700;text-anchor:middle;dominant-baseline:central}
.er-label2{fill:${c.primaryText};font-size:10px;dominant-baseline:central}
.er-label2.is-broken{fill:${c.danger}}
.er-mult{fill:${c.text};font-size:11px;font-weight:700;text-anchor:middle;dominant-baseline:central;paint-order:stroke;stroke-width:3px}
.er-pill-text{fill:${c.primaryText};font-size:11px;font-weight:700;text-anchor:middle;dominant-baseline:central}
.cap{fill:${c.muted};font-size:12px}
.legend-title{fill:${c.muted};font-size:12px;font-weight:700}
.legend-text{fill:${c.text};font-size:12px}
</style>`;
}

/**
 * ER 図を、単体で開ける SVG の文字列にする。
 * @param {object} p
 * @param {object} p.layout layoutEr の結果
 * @param {object} p.model buildErModel の結果
 * @param {Map<number,object>} p.marks サイト ID → 合成した印（mergeMarks の結果）
 * @param {Map<string,string>} p.groupColors まとまりのキー → トークン名
 * @param {Record<string,string>} p.palette トークン名 → `#rrggbb`（PALETTE_KEYS を全部。OPTIONAL_PALETTE_KEYS は任意）
 * @param {(type:string)=>{icon:string,label:string}} p.typeInfo
 * @param {string} [p.caption] 先頭の 1 行（範囲・日時）
 * @param {{title:string,items:{swatch?:string,icon?:string,text:string}[]}[]} [p.legend]
 * @param {string} [p.title]
 * @returns {{svg:string,width:number,height:number}}
 */
export function buildErSvg(p) {
  const { layout, palette } = p;
  requireColors(palette);
  const col = (token) => palette[token];
  const c = {
    surface: col('--color-surface'), text: col('--color-text'), muted: col('--color-text-muted'), border: col('--color-border'),
    borderStrong: col('--color-border-strong'), primarySubtle: col('--color-primary-subtle'), primaryEdge: col('--color-primary-edge'),
    primaryText: col('--color-primary-text'), success: col('--color-success'), danger: col('--color-danger'), onFill: col('--color-on-fill'),
    warning: parseHex(palette['--color-warning'] ?? '') ? palette['--color-warning'] : col('--color-text-muted'),
  };
  const groupColor = (key) => {
    const token = p.groupColors.get(key);
    return token ? col(token) ?? c.borderStrong : c.borderStrong;
  };

  const bounds = contentBounds(layout);
  const pad = 24;
  const head = headerSvg({ ...p, layout: { width: bounds.width } }, c, col, pad);
  const contentW = Math.max(bounds.width, head.minWidth);
  const width = Math.ceil(contentW + pad * 2);
  const ox = pad + (contentW - bounds.width) / 2 - bounds.x;
  const oy = pad + head.height - bounds.y;
  const height = Math.ceil(pad + head.height + bounds.height + pad);

  const { defs, body } = renderEr({
    layout,
    model: p.model,
    mode: 'export',
    ink: c,
    icon: iconSvg,
    mix: (color, ratio) => mixHex(color, c.surface, ratio),
    marks: p.marks,
    groupColor,
    typeInfo: p.typeInfo,
    selected: null,
  });
  const title = esc(p.title ?? 'ER 図');
  const svg = `<?xml version="1.0" encoding="UTF-8"?>
<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}" role="img" aria-label="${title}">
<title>${title}</title>
${styleBlock(c)}
<defs>${defs}</defs>
<rect width="${width}" height="${height}" fill="${c.surface}"/>
${head.svg}<g transform="translate(${Math.round(ox * 100) / 100} ${Math.round(oy * 100) / 100})">${body}</g>
</svg>
`;
  return { svg, width, height };
}
