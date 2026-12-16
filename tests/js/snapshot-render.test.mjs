import test from 'node:test';
import assert from 'node:assert/strict';
import { renderDiff, renderMeta } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/snapshot-render.mjs';
import { diffSnapshots } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/snapshot-diff.mjs';
import { normalizeSnapshot } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/snapshot.mjs';
import { perm, site, snapshot } from './snapshot-fixtures.mjs';

const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const evil = '<img src=x onerror=alert(1)>';
const snap = (sites, over) => normalizeSnapshot(snapshot(sites, over));

test('読み込んだ文字列（サイト名・パス・相手の名前・ファイル名・日時）は、必ずエスケープして出す', () => {
  const before = snap([site({ title: evil, path: [evil] })]);
  const after = snap([
    site({ title: evil + '2', path: [evil], permissions: [perm({ principalName: evil, permissionType: 1, permissions: ['Read'] })] }),
    site({ siteId: 3, title: evil, path: [evil], siteType: evil }),
  ], { exportedAt: evil });
  const diff = diffSnapshots(before, after);
  const html = renderDiff(diff, esc, () => true) + renderMeta('基準', after, esc, evil);
  assert.equal(html.includes('<img'), false);
  assert.ok(html.includes('&lt;img src=x onerror=alert(1)&gt;'));
});

test('削除されたサイトはツリーにないので、ツリーへ移るボタンにしない', () => {
  const diff = diffSnapshots(snap([site(), site({ siteId: 2, title: '消えた', path: ['消えた'] })]), snap([site()]));
  const html = renderDiff(diff, esc, () => true);
  assert.equal(html.includes('data-goto-site="2"'), false);
  assert.ok(html.includes('消えた'));
});

test('まとまりごとの件数と、アイコンつきの見出しを出す', () => {
  const diff = diffSnapshots(snap([site()]), snap([site(), site({ siteId: 3, title: '新規', path: ['新規'] })]));
  const html = renderDiff(diff, esc, () => true);
  assert.match(html, /追加されたサイト: <strong>1<\/strong>/);
  assert.match(html, /削除されたサイト: <strong>0<\/strong>/);
  assert.ok(html.includes('material-symbols-rounded'));
});
