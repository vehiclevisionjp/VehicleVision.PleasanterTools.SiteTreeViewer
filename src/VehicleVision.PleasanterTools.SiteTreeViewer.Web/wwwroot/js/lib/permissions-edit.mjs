// サイトの権限の編集（Issue #36）の、DOM に触れない部分。差分の計算・要求の組み立て・表示の文字列。
// 検証（空・管理側の権限・締め出し）の正本はサーバー側（プレビューの Blockers）。ここは、送る差分を作るだけ。

/** 権限の種類のビット（Pleasanter の Permissions.Types）。 */
export const BIT_DEFS = [
  [1, '読み取り'], [2, '作成'], [4, '更新'], [8, '削除'], [16, 'メール送信'], [32, 'エクスポート'], [64, 'インポート'], [128, 'サイト管理'], [256, '権限管理'],
];

export const KIND_DEFS = [
  { type: 'user', label: '利用者', icon: 'person' },
  { type: 'group', label: 'グループ', icon: 'group' },
  { type: 'dept', label: '組織', icon: 'apartment' },
];

export const keyOf = (row) => `${row.type}:${row.id}`;

/** チェックの集合（ビットの配列）から和。 */
export const sumBits = (bits) => bits.reduce((a, b) => a | b, 0);

/** 和が持つビット。 */
export const hasBit = (value, bit) => (value & bit) === bit;

/**
 * 元の行と編集後の行から、サーバーへ送る差分（追加・削除・変更）を作る。
 * 権限の種類が 0（チェックが 1 つも無い）の行は、差分に入れない（呼び出し側が、プレビューの前に知らせる）。
 */
export function diffRows(original, draft) {
  const before = new Map(original.map((r) => [keyOf(r), r]));
  const after = new Map(draft.map((r) => [keyOf(r), r]));
  const add = [];
  const change = [];
  const remove = [];
  for (const [key, row] of after) {
    const old = before.get(key);
    if (!old) {
      add.push({ type: row.type, id: row.id, bits: row.bits });
    } else if (old.bits !== row.bits) {
      change.push({ type: row.type, id: row.id, bits: row.bits });
    }
  }
  for (const [key, row] of before) {
    if (!after.has(key)) {
      remove.push({ type: row.type, id: row.id });
    }
  }
  return { add, remove, change };
}

export const isUnchanged = (diff) => diff.add.length + diff.remove.length + diff.change.length === 0;

/** サーバーへ送る要求（操作 site-permissions）。 */
export function buildRequest(siteId, original, draft) {
  return { siteId, ...diffRows(original, draft) };
}

/** 権限の種類が空の行（送れない）。 */
export const emptyRows = (draft) => draft.filter((r) => !r.bits);

/** 相手の名前。candidates は { users, groups, depts }（それぞれ api/users・api/access/principals の形）。 */
export function nameOf(row, candidates) {
  if (row.type === 'user') {
    if (row.id === -1) {
      return 'すべてのユーザー';
    }
    const u = (candidates.users ?? []).find((x) => x.userId === row.id);
    return u ? `${u.name}（${u.loginId}）${u.disabled ? ' [無効]' : ''}` : `不明な利用者（ID ${row.id}）`;
  }
  if (row.type === 'group') {
    const g = (candidates.groups ?? []).find((x) => x.groupId === row.id);
    return g ? `${g.groupName}${g.disabled ? ' [無効]' : ''}` : `不明なグループ（ID ${row.id}）`;
  }
  const d = (candidates.depts ?? []).find((x) => x.deptId === row.id);
  return d ? `${d.deptName}${d.disabled ? ' [無効]' : ''}` : `不明な組織（ID ${row.id}）`;
}

/** 追加できる相手の選択肢（すでに行がある相手を除く）。 */
export function addOptions(type, candidates, draft) {
  const taken = new Set(draft.map(keyOf));
  const list = type === 'user'
    ? [{ id: -1, text: 'すべてのユーザー' }, ...(candidates.users ?? []).map((u) => ({ id: u.userId, text: `${u.name}（${u.loginId}）${u.disabled ? ' [無効]' : ''}` }))]
    : type === 'group'
      ? (candidates.groups ?? []).map((g) => ({ id: g.groupId, text: `${g.groupName}${g.disabled ? ' [無効]' : ''}` }))
      : (candidates.depts ?? []).map((d) => ({ id: d.deptId, text: `${d.deptName}${d.disabled ? ' [無効]' : ''}` }));
  return list.filter((o) => !taken.has(`${type}:${o.id}`));
}

/** 編集の表（行ごとにビットのチェックと削除）。 */
export function renderRows(draft, original, candidates, esc) {
  const originalMap = new Map(original.map((r) => [keyOf(r), r]));
  const head = `<tr><th scope="col">相手</th>${BIT_DEFS.map(([, label]) => `<th scope="col" class="stv-perm-bit">${esc(label)}</th>`).join('')}<th scope="col"><span class="visually-hidden">操作</span></th></tr>`;
  const body = draft.map((row, index) => {
    const kind = KIND_DEFS.find((k) => k.type === row.type);
    const old = originalMap.get(keyOf(row));
    const state = !old ? '追加' : old.bits !== row.bits ? '変更' : '';
    const checks = BIT_DEFS.map(([bit, label]) => `<td class="stv-perm-bit"><input type="checkbox" data-perm-bit="${bit}" data-perm-row="${index}" aria-label="${esc(label)}"${hasBit(row.bits, bit) ? ' checked' : ''}></td>`).join('');
    return `<tr><th scope="row"><span class="material-symbols-rounded" aria-hidden="true">${esc(kind?.icon ?? 'person')}</span> ${esc(kind?.label ?? row.type)}: ${esc(nameOf(row, candidates))}${state ? ` <span class="stv-chip">${state}</span>` : ''}</th>${checks}<td><button type="button" class="vv-btn vv-btn-sm" data-perm-remove="${index}"><span class="material-symbols-rounded" aria-hidden="true">delete</span> 削除</button></td></tr>`;
  }).join('');
  return `<div class="stv-perm-scroll"><table class="stv-perm-table"><thead>${head}</thead><tbody>${body || `<tr><td colspan="${BIT_DEFS.length + 2}">権限の行がない</td></tr>`}</tbody></table></div>`;
}

/** プレビューの結果（変更・注意・実行を止める理由）。 */
export function renderPlan(plan, esc) {
  const changes = plan.changes.map((c) => `<li><span class="material-symbols-rounded" aria-hidden="true">${c.before == null ? 'add_circle' : c.after == null ? 'remove_circle' : 'edit'}</span><span>${esc(c.field)}: ${esc(c.before ?? '（なし）')} → ${esc(c.after ?? '（なし）')}</span></li>`).join('');
  const blockers = plan.blockers.map((b) => `<li><span class="material-symbols-rounded" aria-hidden="true">block</span><span>${esc(b)}</span></li>`).join('');
  const notices = plan.notices.map((n) => `<li><span class="material-symbols-rounded" aria-hidden="true">info</span><span>${esc(n)}</span></li>`).join('');
  return `<div class="stv-perm-plan"><p><strong>${esc(plan.summary)}</strong></p>${changes ? `<ul class="stv-notes">${changes}</ul>` : ''}${notices ? `<ul class="stv-notes">${notices}</ul>` : ''}`
    + `${blockers ? `<div class="vv-alert vv-alert-danger" role="alert"><div><p>実行できない理由</p><ul class="stv-notes">${blockers}</ul></div></div>` : ''}</div>`;
}

/** 実行の確認の文言（確認の操作に出す）。 */
export const confirmText = (plan) => `${plan.summary}。Pleasanter の権限を実際に変更します。よろしいですか。`;
