import test from 'node:test';
import assert from 'node:assert/strict';
import { buildDiffCsv, buildDiffJson, diffRows, CSV_BOM } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/export-diff.mjs';
import { diffSnapshots } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/snapshot-diff.mjs';
import { normalizeSnapshot } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/snapshot.mjs';
import { perm, site, snapshot } from './snapshot-fixtures.mjs';

const snap = (sites) => normalizeSnapshot(snapshot(sites));
const before = snap([site(), site({ siteId: 2, title: '=cmd|"x"', path: ['=cmd|"x"'] })]);
const after = snap([site({ permissions: [perm({ permissionType: 1, permissions: ['Read'] })] }), site({ siteId: 3, title: '新, "規"', path: ['新, "規"'] })]);
const diff = diffSnapshots(before, after);

test('CSV: ヘッダー・CRLF・追加 → 削除 → 変更の順・数式の無害化・引用', () => {
  const csv = buildDiffCsv(diff);
  assert.equal(CSV_BOM, '﻿');
  const lines = csv.split('\r\n');
  assert.equal(lines.at(-1), '');
  assert.equal(lines[0], '区分,サイトID,サイト名,パス,変更の種類,変更の種類ID,内容,権限の相手,相手ID,相手の名前,増えた権限,減った権限,承継元の変更に由来');
  assert.equal(lines[1].startsWith('追加,3,"新, ""規""",'), true);
  assert.equal(lines[2], "削除,2,\"'=cmd|\"\"x\"\"\",\"'=cmd|\"\"x\"\"\",,,,,,,,,");
  assert.equal(lines[3].startsWith('変更,1,営業部門,営業部門,権限の種類の増減,permissionChanged,'), true);
  assert.equal(diffRows(diff).length, 3);
});

test('CSV: 差分が 0 件でもヘッダーだけ出す', () => {
  const csv = buildDiffCsv(diffSnapshots(before, before));
  assert.equal(csv.split('\r\n').length, 2);
});

test('JSON: スキーマ・項目が固定・内容', () => {
  const doc = buildDiffJson(diff, { before, after, beforeLabel: '基準', afterLabel: '現在の状態' }, '2026-12-16T11:00:00+09:00');
  assert.deepEqual(doc.schema, { name: 'sitetreeviewer.snapshotdiff', version: 1 });
  assert.deepEqual(Object.keys(doc), ['schema', 'exportedAt', 'before', 'after', 'summary', 'added', 'removed', 'changed']);
  assert.deepEqual(Object.keys(doc.before), ['label', 'exportedAt', 'tenantId', 'siteCount']);
  assert.deepEqual(doc.added.map((s) => s.siteId), [3]);
  assert.deepEqual(doc.removed.map((s) => s.siteId), [2]);
  assert.equal(doc.changed[0].changes[0].type, 'permissionChanged');
  assert.deepEqual(doc.changed[0].changes[0].lost, ['Create', 'Update', 'Delete', 'SendMail']);
  const text = JSON.stringify(doc);
  for (const word of ['connectionString', 'password', 'apiKey']) {
    assert.equal(text.includes(word), false);
  }
});
