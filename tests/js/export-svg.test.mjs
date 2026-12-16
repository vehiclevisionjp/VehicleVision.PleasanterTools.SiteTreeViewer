import test from 'node:test';
import assert from 'node:assert/strict';
import { buildTree, layoutTree } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/tree-layout.mjs';
import { mergeMarks } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/layers.mjs';
import { buildTreeSvg, mixHex, parseHex, iconSvg, PALETTE_KEYS } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/export-svg.mjs';
import { ICON_PATHS } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/export-icons.mjs';

// colors-explicit.css の値（ライト・ダーク）
const light = {
  '--color-surface': '#fffffc', '--color-bg': '#f3f3f2', '--color-text': '#0b1013', '--color-text-muted': '#595857', '--color-border': '#bdc0ba',
  '--color-border-strong': '#85887f', '--color-primary': '#17184b', '--color-primary-subtle': '#e9e9f3', '--color-primary-edge': '#17184b',
  '--color-primary-text': '#17184b', '--color-accent': '#f08300', '--color-success': '#007b43', '--color-danger': '#b7282e', '--color-on-fill': '#ffffff',
  '--color-chart-1': '#4a55c8', '--color-chart-2': '#d67500', '--color-chart-3': '#00836a', '--color-chart-4': '#ca73a3', '--color-chart-5': '#0072b2', '--color-chart-6': '#949400',
};
const dark = {
  ...light,
  '--color-surface': '#3b3f66', '--color-bg': '#30334f', '--color-text': '#f4f4f8', '--color-text-muted': '#c4c6dc', '--color-border': '#60668f',
  '--color-border-strong': '#9398c8', '--color-primary-subtle': '#4a4f80', '--color-primary-edge': '#60668f', '--color-primary-text': '#d0d3ff',
  '--color-chart-1': '#858cda',
};

const site = (siteId, parentId, title, referenceType = 'Sites') => ({ siteId, parentId, title, referenceType });
const tree = buildTree([site(1, 0, '営業部門'), site(2, 1, '案件 <&> "x"', 'Issues'), site(3, 1, '顧客', 'Results'), site(4, 3, '過去', 'Wikis')]);
const layout = layoutTree(tree, new Set([3]), { nodeW: 210, nodeH: 60, gapX: 28, gapY: 56 });
const typeInfo = (t) => ({ Root: { icon: 'home', label: 'サイトトップ' }, Sites: { icon: 'folder', label: 'フォルダ' }, Issues: { icon: 'task_alt', label: '課題管理' }, Results: { icon: 'table_chart', label: '記録管理' }, Wikis: { icon: 'menu_book', label: 'Wiki' } })[t] ?? { icon: 'description', label: t };
const marks = new Map([
  [1, mergeMarks([{ subLabel: '独自設定', group: '1', branch: 'dotted' }, { badge: { label: '権限 3', icon: 'key' } }])],
  [2, mergeMarks([{ subLabel: '営業部門から承継', group: '1', branch: 'solid', corner: { state: 'ok', icon: 'check', label: 'アクセス可' } }])],
  [3, mergeMarks([{ subLabel: '独自設定', branch: 'dotted', branchSymbol: '✂', branchSymbolLabel: '親の承継を切っている', dim: true, corner: { state: 'deny', icon: 'lock', label: 'アクセス不可' } }])],
]);
const groupColors = new Map([['1', '--color-chart-1']]);
const base = { layout, marks, groupColors, palette: light, typeInfo };

test('単体の SVG: XML 宣言・サイズ・viewBox・不透明な背景・style を持つ', () => {
  const { svg, width, height } = buildTreeSvg(base);
  assert.ok(svg.startsWith('<?xml version="1.0" encoding="UTF-8"?>\n<svg xmlns="http://www.w3.org/2000/svg"'));
  assert.ok(svg.includes(`width="${width}" height="${height}" viewBox="0 0 ${width} ${height}"`));
  assert.match(svg, /<rect width="\d+" height="\d+" fill="#fffffc"\/>/);
  assert.match(svg, /<style>[\s\S]*font-family:[\s\S]*<\/style>/);
  assert.ok(width >= layout.width + 48 && height >= layout.height + 48);
});

test('外部に依存しない: var()・color-mix()・外部参照・フォント指定のアイコンを使わない', () => {
  const { svg } = buildTreeSvg({ ...base, caption: '表示中のツリー', legend: [{ title: '承継状態', items: [{ swatch: '--color-chart-1', text: '営業部門 の権限' }, { icon: 'key', text: '権限 N' }] }] });
  assert.doesNotMatch(svg, /var\(|color-mix|href=|url\((?!#arr)|Material Symbols|@import|<script|<foreignObject/);
});

test('色は、渡したテーマのトークンの値になる（ライトとダークで背景・文字が変わる）', () => {
  const l = buildTreeSvg({ ...base, palette: light }).svg;
  const d = buildTreeSvg({ ...base, palette: dark }).svg;
  assert.match(l, /fill="#fffffc"\/>/);
  assert.match(d, /fill="#3b3f66"\/>/);
  assert.ok(l.includes('fill:#0b1013') && d.includes('fill:#f4f4f8'));
  assert.ok(!d.includes('#0b1013'), 'ダークに、ライトの文字色が残らない');
  assert.ok(d.includes('#858cda'), 'ダークのまとまりの色');
});

test('ダークの背景と文字のコントラストは 4.5 以上（読める）', () => {
  const lum = (hex) => {
    const [r, g, b] = parseHex(hex).map((v) => { const s = v / 255; return s <= 0.03928 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4; });
    return 0.2126 * r + 0.7152 * g + 0.0722 * b;
  };
  const ratio = (a, b) => { const [x, y] = [lum(a), lum(b)].sort((p, q) => q - p); return (x + 0.05) / (y + 0.05); };
  for (const [name, palette] of [['light', light], ['dark', dark]]) {
    assert.ok(ratio(palette['--color-text'], palette['--color-surface']) >= 4.5, `${name} text`);
    assert.ok(ratio(palette['--color-text-muted'], palette['--color-surface']) >= 4.5, `${name} muted`);
    assert.ok(ratio(palette['--color-primary-text'], palette['--color-surface']) >= 4.5, `${name} primary text`);
  }
});

test('カード・枝・まとまり・ピル・丸印・枝の印が、画面と同じ数だけ描かれる', () => {
  const { svg } = buildTreeSvg(base);
  assert.equal((svg.match(/rx="10"/g) ?? []).length, layout.nodes.length, 'カード');
  assert.equal((svg.match(/marker-end=/g) ?? []).length, layout.edges.length, '枝');
  assert.equal((svg.match(/stroke-dasharray="8 6"/g) ?? []).length, 1, 'まとまりの輪郭（承継元が同じ 1 と 2）');
  assert.ok(svg.includes('stroke-width="3.5"'), '承継する枝は太い実線');
  assert.ok(svg.includes('stroke-dasharray="5 5"'), '独自設定の枝は点線');
  assert.ok(svg.includes('>権限 3<'), 'ピル');
  assert.ok(svg.includes('>✂<'), '枝の印');
  assert.ok(svg.includes('>＋1<'), '閉じているサイトの開閉');
  assert.ok(svg.includes('<title>アクセス不可</title>') && svg.includes('<title>アクセス可</title>'), '丸印');
  assert.ok(svg.includes('opacity="0.45"'), '薄く');
});

test('アイコンは、フォントではなく輪郭で描く', () => {
  const { svg } = buildTreeSvg(base);
  assert.ok(svg.includes(`d="${ICON_PATHS.folder}"`));
  assert.ok(svg.includes(`d="${ICON_PATHS.key}"`));
  assert.ok(svg.includes(`d="${ICON_PATHS.lock}"`));
  assert.equal(iconSvg('no_such_icon', 0, 0, 20, '#000'), '');
  assert.match(iconSvg('home', 10, 6, 20, '#123456'), /^<path transform="translate\(10 26\) scale\(0\.02\)" fill="#123456" d="M/);
});

test('文字は XML にエスケープされる（サイト名の < & " でファイルが壊れない）', () => {
  const { svg } = buildTreeSvg(base);
  assert.ok(svg.includes('案件 &lt;&amp;&gt; &quot;x&quot;'));
  assert.ok(!svg.includes('案件 <&>'));
});

test('薄くするサイト（dimIds）と、凡例・先頭の 1 行', () => {
  const plain = buildTreeSvg(base);
  const dim = buildTreeSvg({ ...base, dimIds: new Set([1]) });
  assert.equal((dim.svg.match(/opacity="0.45"/g) ?? []).length, (plain.svg.match(/opacity="0.45"/g) ?? []).length + 1);
  const withLegend = buildTreeSvg({ ...base, caption: '表示中のツリー（4 件）', legend: [{ title: '承継状態', items: [{ swatch: '--color-chart-1', text: '営業部門 の権限' }, { icon: 'content_cut', text: '親の承継を切っている' }] }] });
  assert.ok(withLegend.svg.includes('表示中のツリー（4 件）') && withLegend.svg.includes('営業部門 の権限') && withLegend.svg.includes(`d="${ICON_PATHS.content_cut}"`));
  assert.ok(withLegend.height > plain.height, '凡例の分だけ高くなる');
});

test('枝の矢印は、枝の色ごとに 1 つ', () => {
  const { svg } = buildTreeSvg(base);
  const markers = svg.match(/<marker id="arr\d+"/g) ?? [];
  assert.equal(new Set(markers).size, markers.length);
  assert.ok(markers.length >= 2);
});

test('トークンが足りないパレットは、黙って崩さず例外にする', () => {
  const broken = { ...light, '--color-surface': '' };
  assert.throws(() => buildTreeSvg({ ...base, palette: broken }), /palette is missing: --color-surface/);
  assert.equal(PALETTE_KEYS.length, new Set(PALETTE_KEYS).size);
});

test('color-mix(in srgb) と同じ混ぜ方', () => {
  // #4a55c8 の 12% と #fffffc の 88%: r = 74*.12 + 255*.88 = 233.3, g = 85*.12 + 255*.88 = 234.6, b = 200*.12 + 252*.88 = 245.8
  assert.equal(mixHex('#4a55c8', '#fffffc', 0.12), '#e9ebf6');
  assert.equal(mixHex('#000000', '#ffffff', 0.5), '#808080');
  assert.equal(mixHex('#ff0000', '#0000ff', 1), '#ff0000');
  assert.equal(mixHex('#f00', '#00f', 0), '#0000ff');
  assert.equal(mixHex('red', '#00f', 0.5), 'red', '解釈できない色はそのまま');
  assert.equal(parseHex('#abc').join(','), '170,187,204');
  assert.equal(parseHex('rgb(0,0,0)'), null);
});

test('サイトトップ（仮想）のカードも描く', () => {
  const { svg } = buildTreeSvg(base);
  assert.ok(svg.includes('3 件の最上位サイト') || svg.includes('件の最上位サイト'));
});

test('長い凡例の 1 項目も切れない（幅が足りなければ広げる）', () => {
  const long = '特権ユーザー（Pleasanter の設定ファイルの PrivilegedUsers）は、ここに出る可否にかかわらず全サイトを読める'.repeat(1);
  const { width } = buildTreeSvg({ ...base, legend: [{ title: '利用者のアクセス', items: [{ icon: 'info', text: long }] }] });
  assert.ok(width >= long.length * 12 * 0.9, `width ${width}`);
});
