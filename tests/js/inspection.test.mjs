import assert from 'node:assert/strict';
import { test } from 'node:test';
import { reasonView, renderInspection, siteLabel, totalFindings } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/inspection.mjs';

const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

const item = (kind, findings) => ({ kind, name: `項目 ${kind}`, shortName: kind, icon: 'warning', description: '説明', findings });
const report = (items) => ({ items, summary: { sites: 12, links: 3, findings: 0 } });

test('理由ごとに、アイコンと文言を返す。知らない理由も落ちない', () => {
  assert.deepEqual(reasonView('Deleted'), { icon: 'delete', label: 'ゴミ箱にある', tone: 'warning' });
  assert.equal(reasonView('Missing').icon, 'search_off');
  assert.equal(reasonView('Missing').label, '見つからない');
  assert.equal(reasonView('Unreadable').label, '設定を読めない');
  assert.equal(reasonView('Whatever').label, 'Whatever');
});

test('所見の合計と、サイト名の代わりの ID', () => {
  assert.equal(totalFindings(report([item('a', [{}, {}]), item('b', [{}])])), 3);
  assert.equal(totalFindings(undefined), 0);
  assert.equal(siteLabel({ siteId: 5, title: '' }), 'ID 5');
  assert.equal(siteLabel({ siteId: 5, title: '営業' }), '営業');
});

test('所見のある項目は、サイト名のボタン・ID・内容の表を出す', () => {
  const html = renderInspection(report([item('x', [{ siteId: 7, title: '案件', reason: 'Missing', detail: '親が存在しない', relatedSiteId: 9 }])]), esc);
  assert.match(html, /data-open="7">案件</);
  assert.match(html, /<td>7<\/td>/);
  assert.match(html, /存在しない/);
  assert.match(html, /data-open="9"/);
  assert.match(html, /<th scope="col">サイト名<\/th><th scope="col">ID<\/th><th scope="col">内容<\/th>/);
  assert.match(html, /search_off/); // アイコンも付く（色だけに頼らない）
  assert.match(html, /見つかった問題 <strong>1<\/strong> 件/);
});

test('所見のない項目も、項目の見出しと「問題はありません」を出す', () => {
  const html = renderInspection(report([item('x', [])]), esc);
  assert.match(html, /項目 x（0 件）/);
  assert.match(html, /問題はありません/);
  assert.doesNotMatch(html, /<table/);
});

test('サイト名・内容は HTML エスケープする', () => {
  const html = renderInspection(report([item('x', [{ siteId: 1, title: '<img src=x onerror=alert(1)>', reason: 'Empty', detail: '"><script>' }])]), esc);
  assert.doesNotMatch(html, /<img/);
  assert.doesNotMatch(html, /<script>/);
  assert.match(html, /&lt;img/);
});
