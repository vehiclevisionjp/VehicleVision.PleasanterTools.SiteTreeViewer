import test from 'node:test';
import assert from 'node:assert/strict';
import { buildTree } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/tree-layout.mjs';
import { buildErModel } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/er-model.mjs';
import { layoutEr } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/er-layout.mjs';
import { renderEr, ER_LEGEND } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/er-render.mjs';
import { buildErSvg } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/export-er.mjs';
import { PALETTE_KEYS, iconSvg } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/export-svg.mjs';
import { ICON_PATHS } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/export-icons.mjs';

const tree = buildTree([
  { siteId: 1, parentId: 0, title: '営業', referenceType: 'Sites' },
  { siteId: 5, parentId: 1, title: '受注 <&>', referenceType: 'Results' },
  { siteId: 6, parentId: 1, title: '顧客', referenceType: 'Issues' },
]);
const report = {
  relations: [
    { sourceSiteId: 5, columnName: 'ClassA', targetSiteId: 6, origin: 'Links', lookups: [{ from: 'Title', to: 'ClassB', type: 'Value', overwrite: true }] },
    { sourceSiteId: 5, columnName: 'ClassC', targetSiteId: 999, origin: 'Links', lookups: [] },
  ],
  broken: [{ sourceSiteId: 5, columnName: 'ClassC', targetSiteId: 999, reason: 'Missing' }],
  unreadable: [],
};
const model = buildErModel({ tree, report });
const layout = layoutEr(model);
const typeInfo = (t) => ({ icon: t === 'Issues' ? 'task_alt' : 'table_chart', label: t === 'Issues' ? '課題管理' : '記録管理' });
const palette = Object.fromEntries(PALETTE_KEYS.map((k, i) => [k, `#${(0x102030 + i * 0x070503).toString(16).padStart(6, '0')}`]));

test('画面の描画: サイト・線・注記・多重度・リンク切れ・操作の印', () => {
  const ink = Object.fromEntries(['surface', 'text', 'muted', 'borderStrong', 'primarySubtle', 'primaryEdge', 'primaryText', 'success', 'danger', 'warning', 'onFill'].map((k) => [k, `var(--${k})`]));
  const { defs, body } = renderEr({ layout, model, mode: 'screen', ink, icon: (n, x, y, s) => `<text class="er-icon">${n}</text>`, mix: (c) => c, typeInfo, selected: '5' });
  assert.match(body, /data-er-key="5"/);
  assert.match(body, /data-er-tree="5"/);
  assert.doesNotMatch(body, /data-er-tree="999"/);
  assert.match(body, /受注 &lt;&amp;&gt;/); // エスケープ
  assert.match(body, /is-broken/);
  assert.match(body, /リンク切れ（見つからない）/);
  assert.match(body, /Title → ClassB/);
  assert.match(body, />N</);
  assert.match(body, />1</);
  assert.match(body, /見つからないサイト/);
  assert.match(body, /見つからない・ID 999/);
  assert.match(defs, /marker id="erarr0"/);
  assert.match(body, /is-selected/);
});

test('印（レイヤー）: 承継元の色・丸印・ピル・薄く', () => {
  const marks = new Map([[5, { group: 'g1', corner: { state: 'deny', icon: 'lock', label: 'アクセス不可' }, badges: [{ label: '権限 3', icon: 'key' }], subLabels: ['承継: 営業'], dim: true }]]);
  const ink = Object.fromEntries(['surface', 'text', 'muted', 'borderStrong', 'primarySubtle', 'primaryEdge', 'primaryText', 'success', 'danger', 'warning', 'onFill'].map((k) => [k, k]));
  const { body } = renderEr({ layout, model, mode: 'screen', ink, icon: () => '', mix: (c, r) => `mix(${c},${r})`, marks, groupColor: () => 'GROUP', typeInfo });
  assert.match(body, /stroke:GROUP/);
  assert.match(body, /mix\(GROUP,0.12\)/);
  assert.match(body, /アクセス不可/);
  assert.match(body, /権限 3/);
  assert.match(body, /承継: 営業/);
  assert.match(body, /opacity:0.45/);
});

test('書き出し: 単体で開ける SVG（var()・color-mix() を含まない）。凡例・範囲外・リンク切れ', () => {
  const { svg, width, height } = buildErSvg({
    layout, model, marks: new Map(), groupColors: new Map(), palette, typeInfo,
    caption: 'すべて（2 件）', legend: [{ title: 'ER', items: ER_LEGEND.map((x) => ({ icon: x.icon, text: x.text })) }], title: 'ER 図',
  });
  assert.match(svg, /^<\?xml/);
  assert.doesNotMatch(svg, /var\(|color-mix|data-er-/);
  assert.match(svg, /リンク切れ（見つからない）/);
  assert.match(svg, /<rect width="\d+" height="\d+" fill="#/);
  assert.ok(width > 400 && height > 100);
  assert.match(svg, /<path transform=/); // アイコンは輪郭
  assert.match(svg, /<style>/);
});

test('書き出し: パレットに足りない色があれば、例外にする', () => {
  const broken = { ...palette };
  delete broken['--color-danger'];
  assert.throws(() => buildErSvg({ layout, model, marks: new Map(), groupColors: new Map(), palette: broken, typeInfo }), /palette is missing/);
});

test('ER で使うアイコンは、書き出し用の輪郭がある', () => {
  for (const name of ['link', 'link_off', 'manage_search', 'close', 'open_in_new', 'warning', 'account_tree', 'schema', 'arrow_right_alt', 'tag', 'task_alt', 'table_chart']) {
    assert.ok(ICON_PATHS[name], name);
    assert.notEqual(iconSvg(name, 0, 0, 16, '#000'), '');
  }
  for (const item of ER_LEGEND) {
    assert.ok(ICON_PATHS[item.icon], item.icon);
  }
});

import { erDetailHtml } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/er-detail.mjs';

test('詳細欄: リンク列・ルックアップ・被リンク・リンク切れ（エスケープ込み）', () => {
  const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
  const order = model.nodes.find((n) => n.key === '5');
  const html = erDetailHtml({ model, node: order, typeInfo, esc, layerHtml: '<section data-section="inheritance">X</section>' });
  assert.match(html, /<h2>受注 &lt;&amp;&gt;<\/h2>/);
  assert.match(html, /Title → ClassB（値）/);
  assert.match(html, /見つからない（ID 999）/);
  assert.match(html, /search_off/);
  assert.match(html, /data-er-tree="5"/);
  assert.match(html, /data-er-scope-site="5"/);
  assert.match(html, /data-section="inheritance"/);
  const customer = erDetailHtml({ model, node: model.nodes.find((n) => n.key === '6'), typeInfo, esc });
  assert.match(customer, /data-er-select="5"/);
  const ghost = erDetailHtml({ model, node: model.nodes.find((n) => n.key === 'm999'), typeInfo, esc });
  assert.doesNotMatch(ghost, /data-er-tree=/);
  assert.match(ghost, /受注 &lt;&amp;&gt;/);
});
