// 利用者の使用状況ビュー（#usage）。全体の指標・組織別・利用者の表を出す（Issue #94）。
// 集計はサーバー側。ここは、しきい値の選択と、絞り込みと、表示だけ。
import { DAY_CHOICES, USER_FILTERS, USER_SORTS, filterUsers, renderDepts, renderMetrics, renderNotes, renderUsers } from './lib/usage.mjs';

/**
 * @param {{getJson:(path:string)=>Promise<any>, esc:(s:string)=>string, openAccess:(userId:number)=>void}} options
 */
export function initUsage({ getJson, esc, openAccess }) {
  const root = document.getElementById('usage');
  const ui = { recent: 30, long: 90, filter: '', deptId: '', query: '', sort: 'recent', report: null, message: '', loading: false };

  const choices = (selected) => [...new Set([...DAY_CHOICES, selected])].sort((a, b) => a - b)
    .map((d) => `<option value="${d}"${d === selected ? ' selected' : ''}>${d} 日</option>`).join('');
  const options = (items, selected) => items.map((o) => `<option value="${esc(o.id)}"${o.id === selected ? ' selected' : ''}>${esc(o.label)}</option>`).join('');

  function resultHtml() {
    const users = filterUsers(ui.report.users, ui);
    return `<p class="stv-usage-count" role="status">${users.length} 人を表示（全体 ${ui.report.users.length} 人）</p>${renderUsers(users, esc, { withAccess: true })}`;
  }

  function draw() {
    const message = ui.message ? `<div class="vv-alert vv-alert-danger" role="alert">${esc(ui.message)}</div>` : '';
    const controls = `<div class="stv-access-form"><label>短い期間 <select class="vv-select" id="usage-recent">${choices(ui.recent)}</select></label>`
      + `<label>長い期間 <select class="vv-select" id="usage-long">${choices(ui.long)}</select></label></div>`;
    if (!ui.report) {
      root.innerHTML = `${controls}${message}<p class="stv-detail-empty" role="status">${ui.loading ? '読み込み中' : '利用者の使用状況を読み込めませんでした。'}</p>`;
      return;
    }
    const deptOptions = ui.report.depts.map((d) => `<option value="${d.deptId}"${String(d.deptId) === String(ui.deptId) ? ' selected' : ''}>${esc(d.deptName)}</option>`).join('');
    const filters = `<div class="stv-access-form"><label>絞り込み <select class="vv-select" id="usage-filter">${options(USER_FILTERS, ui.filter)}</select></label>`
      + `<label>組織 <select class="vv-select" id="usage-dept"><option value="">すべて</option>${deptOptions}</select></label>`
      + `<label>並べ替え <select class="vv-select" id="usage-sort">${options(USER_SORTS, ui.sort)}</select></label>`
      + `<label class="stv-search"><span class="material-symbols-rounded" aria-hidden="true">search</span><span class="visually-hidden">利用者の絞り込み</span><input class="vv-input" id="usage-query" type="search" placeholder="名前・ログイン ID" value="${esc(ui.query)}" autocomplete="off"></label></div>`;
    root.innerHTML = `${controls}${message}${renderMetrics(ui.report, esc)}${renderDepts(ui.report, esc, ui.deptId)}<h2><span class="material-symbols-rounded" aria-hidden="true" style="vertical-align:middle">groups</span> 利用者</h2>${filters}<div id="usage-result">${resultHtml()}</div>${renderNotes(ui.report, esc)}`;
  }

  async function load() {
    ui.message = '';
    ui.loading = true;
    try {
      ui.report = await getJson(`api/usage/users?recent=${ui.recent}&long=${ui.long}`);
    } catch (error) {
      ui.report = null;
      ui.message = `読み込みに失敗しました: ${error.message}`;
    }
    ui.loading = false;
    draw();
  }

  // 入力欄の再描画で、フォーカスを失わないよう、結果の部分だけを差し替える
  function refreshResult() {
    const box = document.getElementById('usage-result');
    if (box && ui.report) {
      box.innerHTML = resultHtml();
    }
  }

  root.addEventListener('change', (e) => {
    if (e.target.id === 'usage-recent' || e.target.id === 'usage-long') {
      const value = Number(e.target.value);
      if (e.target.id === 'usage-recent') {
        ui.recent = value;
        ui.long = Math.max(ui.long, value);
      } else {
        ui.long = value;
        ui.recent = Math.min(ui.recent, value);
      }
      load();
    } else if (e.target.id === 'usage-filter') {
      ui.filter = e.target.value;
      refreshResult();
    } else if (e.target.id === 'usage-dept') {
      ui.deptId = e.target.value;
      draw();
    } else if (e.target.id === 'usage-sort') {
      ui.sort = e.target.value;
      refreshResult();
    }
  });
  root.addEventListener('input', (e) => {
    if (e.target.id === 'usage-query') {
      ui.query = e.target.value;
      refreshResult();
    }
  });
  root.addEventListener('click', (e) => {
    const dept = e.target.closest('[data-dept]');
    if (dept) {
      ui.deptId = String(ui.deptId) === dept.dataset.dept ? '' : dept.dataset.dept;
      draw();
      return;
    }
    const access = e.target.closest('[data-access-user]');
    if (access) {
      openAccess(Number(access.dataset.accessUser));
    }
  });

  return {
    async show() {
      await load();
    },
  };
}
