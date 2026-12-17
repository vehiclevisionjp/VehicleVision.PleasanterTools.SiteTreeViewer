import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, statSync } from 'node:fs';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';

// wwwroot/js の全ファイルの構文を確かめる。app.js はどのテストからも読み込まれず、
// マージの競合の解消で構文が壊れても、ほかのテストでは気づけないため。
const root = new URL('../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/', import.meta.url);

function* files(dir) {
  for (const name of readdirSync(dir)) {
    const path = join(dir, name);
    if (statSync(path).isDirectory()) {
      yield* files(path);
    } else if (/\.(mjs|js)$/.test(name)) {
      yield path;
    }
  }
}

test('wwwroot/js の全ファイルが、構文として読める', () => {
  const dir = root.pathname.replace(/^\/([A-Za-z]:)/, '$1');
  const bad = [];
  for (const file of files(decodeURIComponent(dir))) {
    const r = spawnSync(process.execPath, ['--check', file], { encoding: 'utf8' });
    if (r.status !== 0) {
      bad.push(`${file}\n${r.stderr}`);
    }
  }
  assert.deepEqual(bad, []);
});
