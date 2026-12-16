import test from 'node:test';
import assert from 'node:assert/strict';
import { exportFileName, isoLocal, fitPngScale } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/export-file.mjs';

test('既定のファイル名は日時を含む（ローカル時刻・ゼロ埋め）', () => {
  const d = new Date(2026, 0, 2, 3, 4, 5);
  assert.equal(exportFileName('tree', 'svg', d), 'sitetree-tree-20260102-030405.svg');
  assert.equal(exportFileName('sites', 'csv', d), 'sitetree-sites-20260102-030405.csv');
  assert.match(exportFileName('tree', 'png', new Date()), /^sitetree-tree-\d{8}-\d{6}\.png$/);
});

test('ファイル名に、Windows で使えない文字を含めない', () => {
  assert.doesNotMatch(exportFileName('tree', 'svg', new Date()), /[\\/:*?"<>|\s]/);
});

test('ISO 8601 はローカルの時差つき', () => {
  assert.match(isoLocal(new Date(2026, 11, 16, 15, 30, 45)), /^2026-12-16T15:30:45[+-]\d\d:\d\d$/);
});

test('PNG: 収まるなら要求の倍率のまま', () => {
  assert.deepEqual(fitPngScale(1000, 500, 2), { scale: 2, width: 2000, height: 1000, reduced: false });
});

test('PNG: 一辺の上限を超えるときは、倍率を下げて知らせる', () => {
  const r = fitPngScale(10000, 1000, 2, 16384, 1e12);
  assert.equal(r.reduced, true);
  assert.ok(r.width <= 16384 && r.scale < 2);
});

test('PNG: 面積の上限を超えるときも、倍率を下げる', () => {
  const r = fitPngScale(8000, 8000, 2, 16384, 100_000_000);
  assert.equal(r.reduced, true);
  assert.ok(r.width * r.height <= 100_000_000);
});

test('PNG: 1× でも収まらない巨大な図は、さらに縮める', () => {
  const r = fitPngScale(40000, 20000, 1);
  assert.equal(r.reduced, true);
  assert.ok(r.width <= 16384 && r.height <= 16384);
});
