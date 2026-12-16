// アクセスの逆引き（Issue #9）の表示用の純粋な関数（DOM に依存しない。HTML の文字列を返す）。
// 評価そのものはサーバー側（Core の AccessReverse）。ここは、返ってきた結果を、アイコンと文言つきで並べるだけ（色だけに頼らない）。

/** 権限のビット（Core の PermissionBits.Keys の識別子）ごとの、アイコンと文言。 */
const PERMISSIONS = {
  Read: { icon: 'visibility', label: '読み取り' },
  Create: { icon: 'add_circle', label: '作成' },
  Update: { icon: 'edit', label: '更新' },
  Delete: { icon: 'delete', label: '削除' },
  SendMail: { icon: 'mail', label: 'メール送信' },
  Export: { icon: 'file_download', label: 'エクスポート' },
  Import: { icon: 'file_upload', label: 'インポート' },
  ManageSite: { icon: 'settings', label: 'サイト管理' },
  ManagePermission: { icon: 'admin_panel_settings', label: '権限管理' },
};

/** 理由の種類（Core の AccessReason.Kind）ごとの、アイコンと文言。 */
const KINDS = {
  self: { icon: 'person', label: '本人' },
  dept: { icon: 'apartment', label: '組織' },
  group: { icon: 'group', label: 'グループ' },
  nested: { icon: 'account_tree', label: '入れ子のグループ' },
  all: { icon: 'public', label: '全ユーザー' },
};

/** 逆引きの対象の種類。 */
export const TARGET_TYPES = [
  { id: 'user', icon: 'person', label: '利用者' },
  { id: 'dept', icon: 'apartment', label: '組織' },
  { id: 'group', icon: 'group', label: 'グループ' },
];

export function permissionView(key) {
  return PERMISSIONS[key] ?? { icon: 'key', label: String(key) };
}

export function kindView(kind) {
  return KINDS[kind] ?? { icon: 'rule', label: String(kind) };
}

/** テナントの指定を、API の経路へ付ける（null なら付けない）。 */
export function withTenant(path, tenantId) {
  if (tenantId == null || tenantId === '') {
    return path;
  }
  return `${path}${path.includes('?') ? '&' : '?'}tenantId=${encodeURIComponent(tenantId)}`;
}

/** 読み取りのビット（1）を含む理由だけ。 */
export function readReasons(site) {
  return (site.reasons ?? []).filter((r) => (r.permissions ?? []).includes('Read'));
}

/** 理由の種類ごとの、アクセスできるサイトの数（種類が複数なら、それぞれに数える）と、判定できないサイトの数。 */
export function summarize(result) {
  const byKind = {};
  let unknown = 0;
  for (const site of result.sites) {
    if (site.state === 'unknown') {
      unknown += 1;
      continue;
    }
    for (const kind of new Set(readReasons(site).map((r) => r.kind))) {
      byKind[kind] = (byKind[kind] ?? 0) + 1;
    }
  }
  return { ok: result.sites.filter((s) => s.state === 'ok').length, unknown, byKind };
}

/** 絞り込み。kind が空でなければ、その種類の（読み取りのある）理由を持つサイトだけ。query はサイト名・経路・ID の部分一致。 */
export function filterSites(sites, { kind = '', query = '' } = {}) {
  const q = query.trim().toLowerCase();
  return sites.filter((s) => {
    if (kind !== '' && !(s.state === 'ok' && readReasons(s).some((r) => r.kind === kind))) {
      return false;
    }
    return q === '' || s.path.toLowerCase().includes(q) || String(s.siteId) === q;
  });
}

const icon = (name, style = '') => `<span class="material-symbols-rounded" aria-hidden="true"${style ? ` style="${style}"` : ''}>${name}</span>`;

function permissionChips(keys, esc) {
  return (keys ?? [])
    .map((k) => {
      const p = permissionView(k);
      return `<span class="stv-chip" title="${esc(p.label)}">${icon(esc(p.icon))}${esc(p.label)}</span>`;
    })
    .join('');
}

function reasonHtml(reason, esc) {
  const k = kindView(reason.kind);
  const read = (reason.permissions ?? []).includes('Read');
  return `<li class="stv-reason${read ? '' : ' is-noread'}">${icon(esc(reason.icon || k.icon))}<span class="stv-reason-label">${esc(reason.label)}</span>${permissionChips(reason.permissions, esc)}${read ? '' : '<span class="stv-chip is-muted">読み取りなし</span>'}</li>`;
}

function rowHtml(site, esc) {
  const ok = site.state === 'ok';
  const state = ok
    ? `<span class="vv-badge vv-badge-success">${icon('check', 'font-size:16px;vertical-align:middle')} アクセス可</span>`
    : `<span class="vv-badge vv-badge-warning">${icon('help', 'font-size:16px;vertical-align:middle')} 判定できない</span>`;
  const reasons = `<ul class="stv-reasons">${(site.reasons ?? []).map((r) => reasonHtml(r, esc)).join('')}${(site.unresolved ?? [])
    .map((u) => `<li class="stv-reason">${icon('help')}<span class="stv-reason-label">未確認: ${esc(u)}</span></li>`)
    .join('')}</ul>`;
  return `<tr><td><button type="button" class="stv-link" data-open="${Number(site.siteId)}">${esc(site.title || `ID ${site.siteId}`)}</button><div class="stv-path">${esc(site.path)}（ID ${Number(site.siteId)}）</div></td><td>${state}</td><td>${reasons}</td><td>${permissionChips(site.permissions, esc)}</td></tr>`;
}

/** 逆引きの結果の本文（概要・絞り込みの種類・一覧・注記）。 */
export function renderReverse(result, esc, filter = {}) {
  const sum = summarize(result);
  const shown = filterSites(result.sites, filter);
  const status = result.target.status === 'disabled' ? ` <span class="vv-badge vv-badge-warning">${icon('block', 'font-size:16px;vertical-align:middle')} 無効</span>` : '';
  const head = `<h2>${icon(esc(TARGET_TYPES.find((t) => t.id === result.target.type)?.icon ?? 'person'), 'vertical-align:middle')} ${esc(result.target.name)}${status}</h2>`;
  const summary = `<p>テナントのサイト ${result.total} 件のうち、アクセスできるサイト <strong>${sum.ok}</strong> 件${sum.unknown > 0 ? `、判定できないサイト <strong>${sum.unknown}</strong> 件` : ''}。</p>`;
  const kinds = Object.keys(sum.byKind).length
    ? `<ul class="stv-inspect-counts">${Object.entries(sum.byKind)
      .map(([k, n]) => `<li>${icon(esc(kindView(k).icon), 'vertical-align:middle')} ${esc(kindView(k).label)}: <strong>${n}</strong></li>`)
      .join('')}</ul>`
    : '';
  const notes = result.notes.length ? `<ul class="stv-notes">${result.notes.map((n) => `<li>${icon('info')}${esc(n)}</li>`).join('')}</ul>` : '';
  const table = shown.length === 0
    ? `<div class="vv-empty">${icon('lock', 'vertical-align:middle')} ${result.sites.length === 0 ? 'アクセスできるサイトはありません。' : '絞り込みに合うサイトはありません。'}</div>`
    : `<div class="vv-table-wrap"><table class="vv-table stv-access-table"><caption class="visually-hidden">アクセスできるサイト</caption><thead><tr><th scope="col">サイト</th><th scope="col">結果</th><th scope="col">理由</th><th scope="col">権限</th></tr></thead><tbody>${shown.map((s) => rowHtml(s, esc)).join('')}</tbody></table></div>`;
  return `${head}${summary}${kinds}${notes}${table}`;
}

/** 評価の前提と、未確認の範囲（常に出す）。 */
export function renderScope(scope, esc) {
  const list = (items, name) => `<ul class="stv-notes" aria-label="${name}">${items.map((n) => `<li>${icon('info')}${esc(n)}</li>`).join('')}</ul>`;
  return `<details class="stv-scope" open><summary>${icon('rule', 'vertical-align:middle')} 評価の前提と、未確認の範囲</summary><h3>${icon('check_circle', 'vertical-align:middle')} 評価の前提</h3>${list(scope.rules, '評価の前提')}<h3>${icon('help', 'vertical-align:middle')} 未確認の範囲（ここに出る可否は、これらを含まない）</h3>${list(scope.unverified, '未確認の範囲')}</details>`;
}
