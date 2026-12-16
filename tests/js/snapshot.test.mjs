import test from 'node:test';
import assert from 'node:assert/strict';
import { parseSnapshot, checkFileSize, MAX_BYTES, buildSnapshotDocument, snapshotFromCurrent, compareTenants, stringifySnapshot } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/snapshot.mjs';
import { perm, site, snapshot } from './snapshot-fixtures.mjs';

const parse = (obj) => parseSnapshot(JSON.stringify(obj));

test('正しいスナップショットを読める（BOM つきも）', () => {
  const doc = snapshot([site()]);
  assert.equal(parse(doc).ok, true);
  assert.equal(parseSnapshot('﻿' + JSON.stringify(doc)).ok, true);
  assert.equal(parse(doc).snapshot.tenantId, 1);
});

test('版 1（tenantId なし）も読め、テナントは不明になる', () => {
  const doc = snapshot([site()], { schema: { name: 'sitetreeviewer.sites', version: 1 } });
  delete doc.tenantId;
  const r = parse(doc);
  assert.equal(r.ok, true);
  assert.equal(r.snapshot.tenantId, null);
});

test('不正なファイルを拒否する', () => {
  const cases = {
    空: '',
    '壊れた JSON': '{"schema":',
    配列: '[]',
    'schema が違う': JSON.stringify(snapshot([], { schema: { name: 'other', version: 2 } })),
    '新しい版': JSON.stringify(snapshot([], { schema: { name: 'sitetreeviewer.sites', version: 99 } })),
    '範囲が全体でない': JSON.stringify(snapshot([], { scope: { kind: 'subtree', label: 'x' } })),
    'sites が配列でない': JSON.stringify(snapshot([], { sites: {} })),
    '点検の書き出し': JSON.stringify({ schema: { name: 'sitetreeviewer.inspection', version: 1 }, scope: { kind: 'all' }, findings: [] }),
  };
  for (const [name, body] of Object.entries(cases)) {
    const r = parseSnapshot(body);
    assert.equal(r.ok, false, name);
    assert.equal(typeof r.error, 'string', name);
  }
});

test('項目の型・値・長さが不正なら拒否する', () => {
  const bad = [
    site({ siteId: '1' }),
    site({ siteId: 1.5 }),
    site({ title: 5 }),
    site({ title: 'あ'.repeat(2001) }),
    site({ parentRelation: 'bogus' }),
    site({ inheritance: { state: 'bogus', fromSiteId: 1, fromTitle: null } }),
    site({ inheritance: null }),
    site({ path: 'a' }),
    site({ permissions: [perm({ principalType: 'root' })] }),
    site({ permissions: [perm({ permissions: ['Hack'] })] }),
    site({ permissions: [perm({ permissionType: 'x' })] }),
    site({ permissions: [perm({ status: 'x' })] }),
    null,
  ];
  for (const s of bad) {
    assert.equal(parse(snapshot([s])).ok, false, JSON.stringify(s)?.slice(0, 60));
  }
  assert.equal(parse(snapshot([site(), site()])).ok, false, 'サイト ID の重複');
});

test('知らない項目（認証情報など）は、読み込み後に残らない', () => {
  const dirty = site({ connectionString: 'Server=x', password: 'p', apiKey: 'k' });
  dirty.permissions = [perm({ passwordHash: 'h', session: 's' })];
  const r = parse(snapshot([dirty], { secret: 'x' }));
  assert.equal(r.ok, true);
  const text = JSON.stringify(r.snapshot);
  for (const word of ['Server=x', 'passwordHash', 'apiKey', 'session', 'secret']) {
    assert.equal(text.includes(word), false, word);
  }
});

test('__proto__ を持つ JSON でも、プロトタイプを汚さない', () => {
  const r = parseSnapshot('{"__proto__":{"polluted":true},"schema":{"name":"sitetreeviewer.sites","version":2},"exportedAt":"x","scope":{"kind":"all","label":"x"},"sites":[]}');
  assert.equal(r.ok, true);
  assert.equal({}.polluted, undefined);
  assert.equal(r.snapshot.polluted, undefined);
});

test('大きさの上限（読む前に file.size で検査）', () => {
  assert.equal(checkFileSize(0) !== null, true);
  assert.equal(checkFileSize(MAX_BYTES + 1) !== null, true);
  assert.equal(checkFileSize(1024), null);
});

test('保存するスナップショットは、項目が固定で、API に余計な項目があっても写らない', () => {
  const api = {
    connectionString: 'Server=x;Password=p',
    sites: [{
      siteId: 1, parentSiteId: 0, parentTitle: null, title: '営業部門', siteType: 'Sites', path: ['営業部門'], depth: 0,
      inheritanceState: 'own', inheritFromSiteId: 1, inheritFromTitle: '営業部門', parentRelation: 'top', apiKey: 'k', session: 's',
      permissions: [{ principalType: 'user', principalId: 2, principalName: '田中 太郎', loginId: 'tanaka', status: 'active', permissionType: 31, permissions: ['Read'], pattern: null, passwordHash: 'h' }],
    }],
  };
  const doc = buildSnapshotDocument(api, 7, '2026-12-16T10:00:00+09:00');
  assert.deepEqual(Object.keys(doc), ['schema', 'exportedAt', 'tenantId', 'scope', 'sites']);
  assert.deepEqual(doc.schema, { name: 'sitetreeviewer.sites', version: 2 });
  assert.equal(doc.tenantId, 7);
  assert.equal(doc.scope.kind, 'all');
  assert.deepEqual(Object.keys(doc.sites[0]), ['siteId', 'title', 'siteType', 'path', 'depth', 'parentSiteId', 'parentTitle', 'parentRelation', 'inheritance', 'permissions']);
  assert.deepEqual(Object.keys(doc.sites[0].permissions[0]), ['principalType', 'principalId', 'principalName', 'loginId', 'status', 'permissionType', 'permissions', 'pattern']);
  const text = stringifySnapshot(doc);
  for (const word of ['Server=', 'Password', 'apiKey', 'passwordHash', 'session', 'connectionString']) {
    assert.equal(text.includes(word), false, word);
  }
  // 保存したものを、そのまま読み込める
  assert.equal(parseSnapshot(text).ok, true);
  assert.equal(snapshotFromCurrent(api, null, 'x').tenantId, null);
});

test('テナントの照合', () => {
  assert.equal(compareTenants(1, 1), 'same');
  assert.equal(compareTenants(1, 2), 'different');
  assert.equal(compareTenants(null, 1), 'unknown');
  assert.equal(compareTenants(1, null), 'unknown');
});
