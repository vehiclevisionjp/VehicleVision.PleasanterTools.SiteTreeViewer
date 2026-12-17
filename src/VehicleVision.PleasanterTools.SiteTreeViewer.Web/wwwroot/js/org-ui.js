// 組織・グループのビュー（#org）。テナント → 組織 → 利用者、テナント → グループ → 構成員（入れ子）を、ツリーで見る（Issue #96）。
// 中身はサーバー側。ここは、ノードを開いたときの読み込みと、選択・表示だけ。
import { TABS, deptUsersHtml, detailHtml, groupChildrenHtml, rootHtml } from './lib/org.mjs';

/**
 * @param {{getJson:(path:string)=>Promise<any>, esc:(s:string)=>string, openAccess:(type:string,id:number)=>void, tenantLabel:()=>string}} options
 */
export function initOrg({ getJson, esc, openAccess, tenantLabel }) {
  const root = document.getElementById('org');
  const ui = { tab: 'dept', trees: {}, message: '', detail: null, detailMessage: '' };

  async function load(tab) {
    ui.message = '';
    try {
      ui.trees[tab] = await getJson(tab === 'dept' ? 'api/org/depts' : 'api/org/groups');
    } catch (error) {
      ui.message = `読み込みに失敗しました: ${error.message}`;
    }
  }

  function draw() {
    const tabs = TABS.map((t) => `<label class="stv-radio"><input type="radio" name="org-tab" value="${t.id}"${ui.tab === t.id ? ' checked' : ''}><span class="material-symbols-rounded" aria-hidden="true">${esc(t.icon)}</span>${esc(t.label)}</label>`).join('');
    const tree = ui.trees[ui.tab];
    const notes = tree?.notes?.length ? `<ul class="stv-notes">${tree.notes.map((n) => `<li><span class="material-symbols-rounded" aria-hidden="true">info</span>${esc(n)}</li>`).join('')}</ul>` : '';
    const message = ui.message ? `<div class="vv-alert vv-alert-danger" role="alert">${esc(ui.message)}</div>` : '';
    const body = tree
      ? (ui.tab === 'dept' ? tree.nodes.length : tree.roots.length) === 0
        ? `<div class="vv-empty"><span class="material-symbols-rounded" aria-hidden="true">inbox</span> ${ui.tab === 'dept' ? '組織も利用者もありません。' : 'グループはありません。'}</div>`
        : rootHtml(ui.tab, tree, esc, tenantLabel())
      : '<p class="stv-detail-empty" role="status">読み込み中です。</p>';
    const detail = ui.detail ? detailHtml(ui.detail, esc) : ui.detailMessage ? `<div class="vv-alert vv-alert-danger" role="alert">${esc(ui.detailMessage)}</div>` : '<p class="stv-detail-empty">ノードを選ぶと、ここに詳細を出します。</p>';
    root.innerHTML = `<fieldset class="stv-access-types stv-org-tabs"><legend class="visually-hidden">ツリーの種類</legend>${tabs}</fieldset>${message}${notes}`
      + `<div class="stv-org-layout"><div class="stv-org-pane">${body}</div><section class="stv-detail stv-org-detail" id="org-detail" aria-label="ノードの詳細" aria-live="polite">${detail}</section></div>`;
  }

  async function expand(li) {
    const children = li.querySelector(':scope > .stv-org-children');
    const toggle = li.querySelector(':scope > .stv-org-row > .stv-org-toggle');
    if (!children || !toggle) {
      return;
    }
    const open = li.getAttribute('aria-expanded') === 'true';
    if (open) {
      li.setAttribute('aria-expanded', 'false');
      toggle.setAttribute('aria-expanded', 'false');
      children.hidden = true;
      return;
    }
    if (!li.dataset.loaded) {
      children.innerHTML = '<li class="stv-org-more" role="none">読み込み中です。</li>';
      children.hidden = false;
      try {
        const id = li.dataset.id;
        if (li.dataset.kind === 'dept') {
          children.innerHTML = deptUsersHtml(await getJson(`api/org/dept-users?id=${encodeURIComponent(id)}`), esc, li.dataset.node ?? '');
        } else {
          children.innerHTML = groupChildrenHtml(await getJson(`api/org/group?id=${encodeURIComponent(id)}`), esc, li.dataset.node ?? '');
        }
        li.dataset.loaded = '1';
      } catch (error) {
        children.innerHTML = `<li class="stv-org-more" role="none">読み込みに失敗しました: ${esc(error.message)}</li>`;
        return;
      }
    }
    li.setAttribute('aria-expanded', 'true');
    toggle.setAttribute('aria-expanded', 'true');
    children.hidden = false;
  }

  async function select(button) {
    const type = button.dataset.type;
    const id = button.dataset.id;
    ui.detailMessage = '';
    try {
      ui.detail = await getJson(`api/org/detail?type=${encodeURIComponent(type)}&id=${encodeURIComponent(id)}`);
    } catch (error) {
      ui.detail = null;
      ui.detailMessage = `詳細の読み込みに失敗しました: ${error.message}`;
    }
    const box = document.getElementById('org-detail');
    if (box) {
      box.innerHTML = ui.detail ? detailHtml(ui.detail, esc) : `<div class="vv-alert vv-alert-danger" role="alert">${esc(ui.detailMessage)}</div>`;
    }
    for (const el of root.querySelectorAll('.stv-org-label.is-selected, .stv-org-label.is-same')) {
      el.classList.remove('is-selected', 'is-same');
    }
    // 同じ利用者・グループは、複数の親の下に出る。ほかの出現も強調する
    for (const el of root.querySelectorAll(`.stv-org-label[data-type="${type}"][data-id="${id}"]`)) {
      el.classList.add(el === button ? 'is-selected' : 'is-same');
    }
  }

  root.addEventListener('change', async (e) => {
    if (e.target.name === 'org-tab') {
      ui.tab = e.target.value;
      ui.detail = null;
      ui.detailMessage = '';
      if (!ui.trees[ui.tab]) {
        draw();
        await load(ui.tab);
      }
      draw();
    }
  });
  root.addEventListener('click', (e) => {
    const toggleButton = e.target.closest('[data-toggle]');
    if (toggleButton) {
      expand(toggleButton.closest('li'));
      return;
    }
    const access = e.target.closest('[data-access]');
    if (access) {
      openAccess(access.dataset.type, Number(access.dataset.id));
      return;
    }
    const label = e.target.closest('[data-select]');
    if (label) {
      select(label);
    }
  });

  return {
    async show() {
      // 開くたびに、最新の状態を読む（テナントの切り替えは、ページを読み込み直す）
      ui.trees = {};
      ui.detail = null;
      draw();
      await load(ui.tab);
      draw();
    },
  };
}
