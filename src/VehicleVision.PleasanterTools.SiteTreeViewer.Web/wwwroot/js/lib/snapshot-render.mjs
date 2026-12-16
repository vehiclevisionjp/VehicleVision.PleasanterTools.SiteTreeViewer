// スナップショットの差分ビューの表示用の純粋な関数（DOM に依存しない。HTML の文字列を返す）。
// 読み込んだファイルの文字列は信頼しないため、画面に出すものは、必ず esc（HTML のエスケープ）を通す。

import { CHANGE, CHANGE_LABEL, describeChange } from './snapshot-diff.mjs';

const icon = (name) => `<span class="material-symbols-rounded" aria-hidden="true">${name}</span>`;

/** 差分のまとまり（見出し・アイコン・どの変更を含むか）。 */
export const SECTIONS = [
  { id: 'added', icon: 'check', title: '追加されたサイト' },
  { id: 'removed', icon: 'delete', title: '削除されたサイト' },
  { id: 'inherit', icon: 'link', title: '承継の切断・復活・変更', types: [CHANGE.inheritCut, CHANGE.inheritRestored, CHANGE.inheritRetargeted, CHANGE.inheritBroken, CHANGE.inheritOther] },
  { id: 'permission', icon: 'key', title: '権限の増減', types: [CHANGE.permissionAdded, CHANGE.permissionRemoved, CHANGE.permissionChanged] },
  { id: 'other', icon: 'info', title: '名前・親・種別の変更', types: [CHANGE.renamed, CHANGE.moved, CHANGE.typeChanged] },
];

const TYPE_ICON = {
  inheritCut: 'content_cut', inheritRestored: 'link', inheritRetargeted: 'link_off', inheritBroken: 'link_off', inheritOther: 'link_off',
  permissionAdded: 'key', permissionRemoved: 'key', permissionChanged: 'key', renamed: 'info', moved: 'info', typeChanged: 'info',
};

/** サイトのボタン（ツリーにあるサイトだけ、ツリーへ移るボタンにする）。 */
function siteCell(s, esc, inTree) {
  const label = s.title !== '' ? s.title : `ID ${s.siteId}`;
  const name = inTree(s.siteId)
    ? `<button type="button" class="stv-link" data-goto-site="${Number(s.siteId)}">${esc(label)}</button>`
    : esc(label);
  return `${name}<div class="stv-path">ID ${Number(s.siteId)} ・ ${esc(s.path.join(' / '))}</div>`;
}

function table(caption, head, rows) {
  if (rows.length === 0) {
    return `<div class="vv-empty">${icon('check_circle')} 該当はありません。</div>`;
  }
  return `<div class="vv-table-wrap"><table class="vv-table"><caption class="visually-hidden">${caption}</caption><thead><tr>${head.map((h) => `<th scope="col">${h}</th>`).join('')}</tr></thead><tbody>${rows.join('')}</tbody></table></div>`;
}

function changeRows(diff, types, esc, inTree) {
  const rows = [];
  for (const c of diff.changed) {
    const mine = c.changes.filter((x) => types.includes(x.type));
    if (mine.length === 0) {
      continue;
    }
    const lines = mine
      .map((x) => `<li class="stv-reason">${icon(TYPE_ICON[x.type])}<span class="stv-chip">${esc(CHANGE_LABEL[x.type])}</span> ${esc(describeChange(x))}</li>`)
      .join('');
    const derived = c.derived && mine.some((x) => x.type.startsWith('permission'))
      ? `<p class="stv-note">${icon('subdirectory_arrow_right')} 承継元（ID ${Number(c.derivedFromSiteId)}）の変更に由来する</p>`
      : '';
    rows.push(`<tr><td>${siteCell(c, esc, inTree)}</td><td><ul class="stv-reasons">${lines}</ul>${derived}</td></tr>`);
  }
  return rows;
}

/** 件数（まとまりごと）。 */
export function sectionCount(diff, section) {
  if (section.id === 'added') {
    return diff.added.length;
  }
  if (section.id === 'removed') {
    return diff.removed.length;
  }
  return diff.changed.filter((c) => c.changes.some((x) => section.types.includes(x.type))).length;
}

/**
 * 差分の一覧（まとまりごとの見出しと表）。
 * @param {object} diff diffSnapshots の結果
 * @param {(s:string)=>string} esc HTML のエスケープ
 * @param {(siteId:number)=>boolean} inTree 現在のツリーにあるサイトか
 */
export function renderDiff(diff, esc, inTree) {
  const summary = `<ul class="stv-diff-summary" aria-label="差分の件数">${SECTIONS
    .map((s) => `<li><a href="#snapshot-${s.id}">${icon(s.icon)} ${esc(s.title)}: <strong>${sectionCount(diff, s)}</strong></a></li>`)
    .join('')}</ul>`;
  const body = SECTIONS.map((s) => {
    let content;
    if (s.id === 'added' || s.id === 'removed') {
      const list = s.id === 'added' ? diff.added : diff.removed;
      content = table(s.title, ['サイト', '種別'], list.map((x) => `<tr><td>${siteCell(x, esc, s.id === 'removed' ? () => false : inTree)}</td><td>${esc(x.siteType)}</td></tr>`));
    } else {
      content = table(s.title, ['サイト', '内容'], changeRows(diff, s.types, esc, inTree));
    }
    return `<section id="snapshot-${s.id}" class="stv-diff-section"><h2>${icon(s.icon)} ${esc(s.title)}（${sectionCount(diff, s)} 件）</h2>${content}</section>`;
  }).join('');
  return `${summary}${body}`;
}

/** 読み込んだスナップショットの概要（ファイル名・作成日時・テナント・サイト数）。 */
export function renderMeta(label, snapshot, esc, fileName = null) {
  const tenant = snapshot.tenantId == null ? 'テナント不明' : `テナント ID ${Number(snapshot.tenantId)}`;
  return `<p class="stv-snap-meta">${icon('description')} <strong>${esc(label)}</strong>${fileName ? `: ${esc(fileName)}` : ''} ・ 作成 ${esc(snapshot.exportedAt)} ・ ${esc(tenant)} ・ サイト ${snapshot.sites.length} 件</p>`;
}
