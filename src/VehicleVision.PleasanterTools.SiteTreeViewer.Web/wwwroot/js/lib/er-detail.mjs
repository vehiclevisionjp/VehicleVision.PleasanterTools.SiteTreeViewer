// ER ビューの詳細欄（選んだサイトの、リンク列・ルックアップ・被リンク）の HTML。純粋な関数（DOM に触れない）。
// レイヤーの節（承継状態・権限・アクセス・点検）は、ツリーの詳細欄と同じものを layerHtml で受け取って、続けて出す。
import { lookupText, missingInfo, missingLabel } from './er-model.mjs';

const icon = (name) => `<span class="material-symbols-rounded" aria-hidden="true">${name}</span>`;
const ORIGIN = { Links: '設定のリンク（Links）', ChoicesText: '列の選択肢（[[サイト ID]]）' };

/**
 * @param {{model:object,node:object,typeInfo:(t:string)=>{icon:string,label:string},esc:(s:string)=>string,layerHtml?:string}} p
 */
export function erDetailHtml({ model, node, typeInfo, esc, layerHtml = '' }) {
  const byKey = new Map(model.nodes.map((n) => [n.key, n]));
  const out = model.edges.filter((e) => e.from === node.key);
  const incoming = model.edges.filter((e) => e.to === node.key && e.from !== node.key);
  const scopeText = node.kind === 'external' ? '範囲の外（淡く表示）' : node.kind === 'missing' ? `リンク先が${missingLabel(node.reason)}` : '範囲の中';
  const info = node.kind === 'missing' ? missingInfo(node.reason) : typeInfo(node.type);
  const dt = (iconName, label, value) => `<dt>${icon(iconName)}${esc(label)}</dt><dd>${value}</dd>`;

  const base = [
    dt(info.icon, '種別', esc(info.label)),
    dt('tag', 'サイト ID', esc(String(node.id))),
    dt('filter_center_focus', '範囲', esc(scopeText)),
  ];
  if (node.path) {
    base.push(dt('folder', '場所', esc(node.path)));
  }
  if (node.kind === 'missing') {
    base.push(...goneRows(node, dt, esc));
  }
  if (node.unreadable) {
    base.push(dt('warning', '設定', `読めない（${esc(node.unreadable)}）`));
  }
  let actions = '';
  if (node.kind !== 'missing') {
    actions = `<p class="stv-er-actions"><button type="button" class="vv-btn vv-btn-sm" data-er-tree="${node.id}">${icon('account_tree')} ツリーで見る</button> <button type="button" class="vv-btn vv-btn-sm" data-er-scope-site="${node.id}">${icon('hub')} このサイトと隣を範囲にする</button></p>`;
  }
  let html = `<h2>${esc(node.kind === 'missing' ? `${node.title}（ID ${node.id}）` : node.title)}</h2><div class="stv-sections">`;
  html += `<section data-section="base"><h3>サイト</h3><dl class="stv-items">${base.join('')}</dl>${actions}</section>`;

  if (node.kind !== 'missing') {
    html += `<section data-section="er-out"><h3>${icon('arrow_forward')} リンク列（このサイトから）</h3>`;
    html += out.length === 0 ? '<p class="stv-note">リンク列はありません。</p>' : `<ul class="stv-er-links">${out.map((e) => outItem(e, byKey, esc)).join('')}</ul>`;
    html += '<p class="stv-note">多重度は、このサイトが N、リンク先が 1 です。</p></section>';
  }
  html += `<section data-section="er-in"><h3>${icon('arrow_back')} リンクされている（このサイトへ）</h3>`;
  html += incoming.length === 0
    ? '<p class="stv-note">表示中の範囲に、このサイトへのリンクはありません。</p>'
    : `<ul class="stv-er-links">${incoming.map((e) => {
      const from = byKey.get(e.from);
      return `<li>${icon('link')} <button type="button" class="stv-link" data-er-select="${esc(from.key)}">${esc(from.title)}</button> の <strong>${esc(e.column)}</strong>${e.lookups.length > 0 ? ` ${icon('manage_search')}` : ''}</li>`;
    }).join('')}</ul>`;
  html += '</section>';
  return `${html}${layerHtml}</div>`;
}

function outItem(e, byKey, esc) {
  const to = byKey.get(e.to);
  const target = e.broken
    ? `<span class="stv-er-broken">${icon(missingInfo(e.reason).icon)} ${esc(missingLabel(e.reason))}（${e.gone?.title ? `「${esc(e.gone.title)}」・` : ''}ID ${to.id}）</span>`
    : `<button type="button" class="stv-link" data-er-select="${esc(to.key)}">${esc(to.title)}</button>${to.kind === 'external' ? ' <span class="stv-note">（範囲外）</span>' : ''}`;
  let item = `<li>${icon('link')} <strong>${esc(e.column)}</strong> → ${target}${e.self ? ' <span class="stv-note">（自己参照）</span>' : ''}<div class="stv-note">${esc(ORIGIN[e.origin] ?? e.origin)}</div>`;
  if (e.lookups.length > 0) {
    item += `<ul class="stv-er-lookups">${e.lookups.map((l) => `<li>${icon('manage_search')} ${esc(lookupText(l))}（${l.type === 'DisplayName' ? '表示名' : '値'}${l.overwrite ? '' : '・入力済みは上書きしない'}）</li>`).join('')}</ul>`;
  }
  return `${item}</li>`;
}

/** リンク先が見つからないサイトの、状態の行。ゴミ箱にあるときは、取れた範囲で、削除前のタイトル・削除した時刻と利用者・戻せることも出す。 */
function goneRows(node, dt, esc) {
  const rows = [dt('info', '状態', node.reason === 'Deleted' ? 'ゴミ箱にある（Pleasanter のゴミ箱から戻せる）' : '見つからない（物理的に削除済み、または存在しない）')];
  if (node.reason === 'Deleted' && node.gone) {
    if (node.gone.title) {
      rows.push(dt('article', '削除前のタイトル', esc(node.gone.title)));
    }
    if (node.gone.deletedAt) {
      rows.push(dt('schedule', '削除した時刻', esc(node.gone.deletedAt)));
    }
    if (node.gone.deletedBy) {
      rows.push(dt('person', '削除した利用者', esc(node.gone.deletedBy)));
    }
  }
  return rows;
}
