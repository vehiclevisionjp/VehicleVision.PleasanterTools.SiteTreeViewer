import assert from 'node:assert/strict';
import { test } from 'node:test';
import { buildDisconnect, buildReconnect, candidateOptions, confirmText, describeHolder } from '../../src/VehicleVision.PleasanterTools.SiteTreeViewer.Web/wwwroot/js/lib/inherit.mjs';

const esc = (s) => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;');

test('切断の要求は、方式の既定が copy', () => {
  assert.deepEqual(buildDisconnect(5), { siteId: 5, action: 'disconnect', mode: 'copy' });
  assert.equal(buildDisconnect(5, 'operator-only').mode, 'operator-only');
});

test('復活の要求は、承継元の ID を数値にする', () => {
  assert.deepEqual(buildReconnect(5, '12'), { siteId: 5, action: 'reconnect', holderId: 12 });
});

test('承継の説明と候補の選択肢', () => {
  assert.match(describeHolder({ inherits: false }), /独自/);
  assert.match(describeHolder({ inherits: true, holderId: 3, holderTitle: '親' }), /「親」（ID 3）/);
  assert.match(describeHolder({ inherits: true, holderId: 3, holderMissing: true }), /見つからない/);
  assert.equal(candidateOptions([{ id: 1, title: 'a<b' }], esc), '<option value="1">a&lt;b（ID 1）</option>');
  assert.match(confirmText({ summary: '要約' }), /要約。/);
});
