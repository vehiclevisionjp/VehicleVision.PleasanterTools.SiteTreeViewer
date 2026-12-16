import test from 'node:test';
import assert from 'node:assert/strict';
import { buildCsv, buildJson, stringifyJson, csvCell, neutralizeFormula, CSV_COLUMNS, CSV_BOM, SCHEMA } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/export-list.mjs';

const perm = (over = {}) => ({ principalType: 'user', principalId: 2, principalName: '田中 太郎', loginId: 'tanaka', status: 'active', permissionType: 31, permissions: ['Read', 'Create', 'Update', 'Delete', 'SendMail'], pattern: '読み書き', ...over });
const site = (over = {}) => ({
  siteId: 1, parentSiteId: 0, parentTitle: null, title: '営業部門', siteType: 'Sites', path: ['営業部門'], depth: 0,
  inheritanceState: 'own', inheritFromSiteId: 1, inheritFromTitle: '営業部門', parentRelation: 'top', permissions: [perm()], ...over,
});
const data = {
  sites: [
    site(),
    site({ siteId: 3, parentSiteId: 1, parentTitle: '営業部門', title: '案件, "一覧"', siteType: 'Issues', path: ['営業部門', '案件, "一覧"'], depth: 1, inheritanceState: 'inherited', parentRelation: 'kept', permissions: [perm(), perm({ principalType: 'all', principalId: -1, principalName: 'すべてのユーザー', loginId: null, permissionType: 1, permissions: ['Read'], pattern: '読み取りのみ' })] }),
    site({ siteId: 20, title: '=HYPERLINK("http://x")', inheritanceState: 'missing', inheritFromSiteId: 99, inheritFromTitle: null, parentRelation: 'unknown', permissions: [] }),
  ],
};
const typeLabel = (t) => ({ Sites: 'フォルダ', Issues: '課題管理' })[t] ?? t;

test('数式として解釈される先頭の文字は、先頭に ' + "'" + ' を足して無害化する', () => {
  for (const text of ['=1+1', '+1', '-1', '@SUM(A1)', '\t=1', '\r=1', '＝1', '＋1', '－1', '＠a', '  =1', ' -1']) {
    assert.equal(neutralizeFormula(text), `'${text}`, JSON.stringify(text));
  }
  for (const text of ['営業', 'a=b', '1-2', '', '案件 -1', 'ー長音']) {
    assert.equal(neutralizeFormula(text), text, JSON.stringify(text));
  }
});

test('セル: 数値はそのまま・null は空・必要なときだけ引用する', () => {
  assert.equal(csvCell(-1), '-1');
  assert.equal(csvCell(0), '0');
  assert.equal(csvCell(null), '');
  assert.equal(csvCell(undefined), '');
  assert.equal(csvCell('abc'), 'abc');
  assert.equal(csvCell('a,b'), '"a,b"');
  assert.equal(csvCell('a"b'), '"a""b"');
  assert.equal(csvCell('a\nb'), '"a\nb"');
  assert.equal(csvCell('a\r\nb'), '"a\r\nb"');
  assert.equal(csvCell(' a'), '" a"');
  assert.equal(csvCell('=1,2'), '"\'=1,2"');
  assert.equal(csvCell('-5'), "'-5");
});

test('CSV: ヘッダー・1 行 = サイト × 権限の行・権限の行が無いサイトも 1 行・CRLF・末尾も CRLF', () => {
  const csv = buildCsv(data, null, typeLabel);
  assert.ok(csv.endsWith('\r\n'));
  assert.equal(csv.replaceAll('\r\n', '').includes('\n'), false, 'LF だけの改行がない');
  const lines = csv.split('\r\n');
  assert.equal(lines.length, 1 + 1 + 2 + 1 + 1); // ヘッダー + 1 + 2 + 1 + 末尾の空
  assert.equal(lines[0].split(',').length, CSV_COLUMNS.length);
  assert.match(lines[0], /^サイトID,サイト名,種別,パス,階層,親サイトID,承継状態,承継元サイトID,承継元サイト名,親との関係,権限の相手,相手ID,相手の名前,ログインID,相手の状態,権限種別値,権限パターン,読み取り,作成,更新,削除,メール送信,エクスポート,インポート,サイト管理,権限管理$/);
  assert.equal(lines[1], '1,営業部門,フォルダ,営業部門,0,0,独自設定,1,営業部門,最上位,ユーザー,2,田中 太郎,tanaka,有効,31,読み書き,○,○,○,○,○,,,,');
});

test('CSV: 引用・全ユーザーの -1 は数値のまま・数式は無害化', () => {
  const lines = buildCsv(data, null, typeLabel).split('\r\n');
  assert.ok(lines[2].startsWith('3,"案件, ""一覧""",課題管理,"営業部門 / 案件, ""一覧""",1,1,承継,1,営業部門,親の承継を続けている,ユーザー,2,'));
  assert.ok(lines[3].includes(',全ユーザー,-1,すべてのユーザー,,有効,1,読み取りのみ,○,,,,,,,,'));
  const unreadable = lines[4];
  assert.ok(unreadable.startsWith('20,"\'=HYPERLINK(""http://x"")",'));
  assert.ok(unreadable.endsWith(`承継元が見つからない${','.repeat(CSV_COLUMNS.length - 10)}`), unreadable);
});

test('CSV: サイト ID の一覧で絞り込む（範囲）', () => {
  const csv = buildCsv(data, [3], typeLabel).split('\r\n');
  assert.equal(csv.length, 1 + 2 + 1);
  assert.ok(csv.slice(1, 3).every((l) => l.startsWith('3,')));
  assert.equal(buildCsv(data, [], typeLabel), `${buildCsv(data, [], typeLabel).split('\r\n')[0]}\r\n`);
});

test('CSV: BOM は本文に含めず、保存時に付ける定数として持つ', () => {
  assert.equal(CSV_BOM, '\uFEFF');
  assert.ok(!buildCsv(data, null).startsWith('\uFEFF'));
});

test('CSV: 種別の名前は、渡された関数で変える', () => {
  assert.match(buildCsv(data, [1], () => 'X').split('\r\n')[1], /^1,営業部門,X,/);
});

test('JSON: schema・exportedAt・scope・サイトの入れ子', () => {
  const doc = buildJson(data, [1, 3], { kind: 'subtree', label: '選択したサイトとその下: 営業部門（ID 1）', rootSiteId: 1 }, '2026-12-16T15:30:45+09:00');
  assert.deepEqual(doc.schema, SCHEMA);
  assert.equal(doc.exportedAt, '2026-12-16T15:30:45+09:00');
  assert.deepEqual(doc.scope, { kind: 'subtree', label: '選択したサイトとその下: 営業部門（ID 1）', rootSiteId: 1, siteCount: 2 });
  assert.deepEqual(doc.sites.map((s) => s.siteId), [1, 3]);
  assert.deepEqual(doc.sites[1].inheritance, { state: 'inherited', fromSiteId: 1, fromTitle: '営業部門' });
  assert.equal(doc.sites[1].permissions.length, 2);
  assert.equal(doc.sites[1].permissions[1].loginId, null);
});

test('JSON: 項目は固定。API に余計な項目（接続文字列など）があっても書き出さない', () => {
  const dirty = { sites: [{ ...site(), connectionString: 'Host=x;Password=secret', permissions: [{ ...perm(), token: 'secret' }] }] };
  const text = stringifyJson(buildJson(dirty, null, { kind: 'all', label: 'すべてのサイト' }, '2026-12-16T00:00:00+00:00'));
  assert.ok(!/secret|connectionString|Password/i.test(text));
  assert.deepEqual(Object.keys(JSON.parse(text).sites[0]).sort(), ['depth', 'inheritance', 'parentRelation', 'parentSiteId', 'parentTitle', 'path', 'permissions', 'siteId', 'siteType', 'title']);
  assert.deepEqual(Object.keys(JSON.parse(text).sites[0].permissions[0]).sort(), ['loginId', 'pattern', 'permissionType', 'permissions', 'principalId', 'principalName', 'principalType', 'status']);
});

test('JSON: BOM なし・2 スペースのインデント・末尾に改行・日本語はそのまま', () => {
  const text = stringifyJson(buildJson(data, [1], { kind: 'all', label: 'すべてのサイト' }, 'x'));
  assert.ok(!text.startsWith('\uFEFF'));
  assert.ok(text.endsWith('}\n'));
  assert.match(text, /\n {2}"schema": \{/);
  assert.ok(text.includes('営業部門'));
});
