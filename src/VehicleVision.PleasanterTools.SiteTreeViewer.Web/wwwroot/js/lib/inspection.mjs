// 点検ビューの表示用の純粋な関数（DOM に依存しない。HTML の文字列を返す）。
// 判定そのものはサーバー側（Core の SiteInspector）。ここは、返ってきた所見を、アイコンと文言つきで並べるだけ。

/** 所見の理由ごとの、アイコンと文言（色だけに頼らない）。tone は vv-badge の色。 */
const REASONS = {
  Empty: { icon: 'lock_open', label: '権限なし', tone: 'warning' },
  // 見つからない（物理的に削除済み、または存在しない）と、ゴミ箱にある（戻せる）を、アイコンと文言で区別する
  Missing: { icon: 'search_off', label: '見つからない', tone: 'danger' },
  Deleted: { icon: 'delete', label: 'ゴミ箱にある', tone: 'warning' },
  ParentCycle: { icon: 'sync_problem', label: '親子の輪', tone: 'danger' },
  InheritCycle: { icon: 'sync_problem', label: '承継元の輪', tone: 'danger' },
  Disabled: { icon: 'person_off', label: '無効', tone: 'warning' },
  NoTarget: { icon: 'help', label: '対象なし', tone: 'warning' },
  Unreadable: { icon: 'report', label: '設定を読めない', tone: 'danger' },
};

export function reasonView(reason) {
  return REASONS[reason] ?? { icon: 'warning', label: String(reason), tone: 'warning' };
}

/** 全項目の所見の合計。 */
export function totalFindings(report) {
  return (report?.items ?? []).reduce((sum, item) => sum + item.findings.length, 0);
}

/** サイト名の表示（名前が空なら ID）。 */
export function siteLabel(finding) {
  return finding.title && finding.title !== '' ? finding.title : `ID ${finding.siteId}`;
}

const icon = (name, style = '') => `<span class="material-symbols-rounded" aria-hidden="true"${style ? ` style="${style}"` : ''}>${name}</span>`;

function rowHtml(finding, esc) {
  const r = reasonView(finding.reason);
  const related = finding.relatedSiteId != null
    ? ` <button type="button" class="stv-link" data-open="${Number(finding.relatedSiteId)}">${icon('arrow_forward', 'font-size:16px;vertical-align:middle')} ID ${Number(finding.relatedSiteId)}</button>`
    : '';
  return `<tr><td><button type="button" class="stv-link" data-open="${Number(finding.siteId)}">${esc(siteLabel(finding))}</button></td><td>${Number(finding.siteId)}</td><td><span class="vv-badge vv-badge-${r.tone}">${icon(r.icon, 'font-size:16px;vertical-align:middle')} ${esc(r.label)}</span> ${esc(finding.detail)}${related}</td></tr>`;
}

function itemHtml(item, esc) {
  const head = `<h2>${icon(esc(item.icon), 'vertical-align:middle')} ${esc(item.name)}（${item.findings.length} 件）</h2><p class="vv-page-description">${esc(item.description)}</p>`;
  if (item.findings.length === 0) {
    return `<section data-kind="${esc(item.kind)}">${head}<div class="vv-empty">${icon('check_circle', 'vertical-align:middle')} 問題はありません。</div></section>`;
  }
  const rows = item.findings.map((f) => rowHtml(f, esc)).join('');
  return `<section data-kind="${esc(item.kind)}">${head}<div class="vv-table-wrap"><table class="vv-table stv-inspect-table"><caption class="visually-hidden">${esc(item.name)}</caption><thead><tr><th scope="col">サイト名</th><th scope="col">ID</th><th scope="col">内容</th></tr></thead><tbody>${rows}</tbody></table></div></section>`;
}

/** 点検ビューの本文（概要＋項目ごとの一覧）。esc は HTML のエスケープ関数。 */
export function renderInspection(report, esc) {
  const total = totalFindings(report);
  const summary = `<p>サイト ${report.summary.sites} 件、リンク ${report.summary.links} 本を点検。見つかった問題 <strong>${total}</strong> 件。</p>`;
  const counts = `<ul class="stv-inspect-counts">${report.items
    .map((i) => `<li>${icon(esc(i.icon), 'vertical-align:middle')} ${esc(i.name)}: <strong>${i.findings.length}</strong></li>`)
    .join('')}</ul>`;
  return `${summary}${counts}${report.items.map((i) => itemHtml(i, esc)).join('')}`;
}
