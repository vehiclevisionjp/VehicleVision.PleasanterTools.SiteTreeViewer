import assert from 'node:assert/strict';
import { test } from 'node:test';
import { describeChange, executeWrite, getWriteStatus, previewWrite } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/write-client.mjs';

const reply = (status, body) => async () => ({ status, ok: status >= 200 && status < 300, json: async () => body });

test('経路が無ければ（404）、書き込みは無効として扱う', async () => {
  assert.deepEqual(await getWriteStatus(reply(404, { error: 'Not found.' })), { enabled: false, available: false, operations: [] });
});

test('状態は、有効なら、そのまま返す', async () => {
  const status = { enabled: true, available: true, operations: [{ key: 'move', name: '移動' }] };
  assert.deepEqual(await getWriteStatus(reply(200, status)), status);
});

test('プレビューは、操作の識別子を経路へ入れ、要求を本文に載せる', async () => {
  let seen;
  const fetchFn = async (url, init) => { seen = { url, init }; return { status: 200, ok: true, json: async () => ({ digest: 'd' }) }; };
  const result = await previewWrite(fetchFn, 'site-move', { siteId: 1 });
  assert.equal(result.ok, true);
  assert.equal(seen.url, 'api/write/site-move/preview');
  assert.equal(seen.init.method, 'POST');
  assert.deepEqual(JSON.parse(seen.init.body), { request: { siteId: 1 } });
});

test('実行は、確認の指紋を返す。409 はプレビューからやり直す', async () => {
  let body;
  const ok = async (url, init) => { body = JSON.parse(init.body); return { status: 200, ok: true, json: async () => ({ message: '済' }) }; };
  assert.deepEqual(await executeWrite(ok, 'm', { a: 1 }, 'abc'), { ok: true, message: '済' });
  assert.deepEqual(body, { request: { a: 1 }, digest: 'abc' });

  const conflict = await executeWrite(reply(409, { error: '変わった' }), 'm', {}, 'abc');
  assert.equal(conflict.ok, false);
  assert.equal(conflict.retryPreview, true);
  assert.equal(conflict.message, '変わった');
  assert.equal((await executeWrite(reply(502, { message: '拒否' }), 'm', {}, 'abc')).message, '拒否');
});

test('変更の 1 行は、変更前後を示す', () => {
  assert.equal(describeChange({ target: 'サイト A', field: '親', before: '1', after: '9' }), 'サイト A: 親 1 → 9');
  assert.equal(describeChange({ target: 'サイト A', field: '承継元', before: null, after: '3' }), 'サイト A: 承継元 （なし） → 3');
});
