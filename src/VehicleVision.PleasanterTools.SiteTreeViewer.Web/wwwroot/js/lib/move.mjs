// サイトの移動（#34）の、画面から切り離した判定と整形。DOM には触れない（node のテストあり）。
// 移動先の候補は、サイト自身・子孫（循環になる）と、フォルダ（種類が Sites）以外を除く。トップ（ID 0）は選べる。

export const MOVE_OPERATION = 'move-site';
const TOP_ID = 0;

/** @param {{children:any[]}} node */
function collectSubtree(node, into = new Set()) {
  into.add(node.id);
  for (const child of node.children) {
    collectSubtree(child, into);
  }
  return into;
}

/**
 * 移動先の候補を、ツリーの順に並べる。
 * @param {{nodes:Map<number,any>}} tree buildTree の結果（nodes に、ID 0 の仮想のトップを含む）
 * @param {number} siteId 移動するサイト
 * @returns {{id:number,title:string,depth:number,current:boolean}[]} current は、現在の親（選んでも変更がない）
 */
export function moveCandidates(tree, siteId) {
  const site = tree.nodes.get(siteId);
  if (!site || site.virtual) {
    return [];
  }
  const excluded = collectSubtree(site);
  const out = [];
  const walk = (node, depth) => {
    if (excluded.has(node.id)) {
      return;
    }
    if (node.virtual || node.type === 'Sites') {
      out.push({ id: node.id, title: node.title, depth, current: node.id === (site.parentNode?.id ?? TOP_ID) });
    }
    for (const child of node.children) {
      walk(child, depth + 1);
    }
  };
  walk(tree.nodes.get(TOP_ID), 0);
  return out;
}

/** 候補の表示名（深さをインデントで示す）。 */
export function candidateLabel(candidate) {
  const indent = '　'.repeat(candidate.depth);
  const suffix = candidate.id === TOP_ID ? '' : `（ID ${candidate.id}）`;
  return `${indent}${candidate.title}${suffix}${candidate.current ? ' ← 現在の親' : ''}`;
}

/** 移動の要求。 */
export function moveRequest(siteId, parentId) {
  return { siteId: Number(siteId), parentId: Number(parentId) };
}

/**
 * プレビューの HTML（変更の一覧・注意・実行できない理由）。文字列はすべて esc を通す。
 * @param {{summary:string,changes:{target:string,field:string,before:string|null,after:string|null}[],notices:string[],blockers:string[],executable:boolean}} plan
 */
export function renderMovePlan(plan, esc) {
  const rows = plan.changes
    .map((c) => `<tr><th scope="row">${esc(c.field)}</th><td>${esc(c.before ?? '（なし）')}</td><td aria-hidden="true">→</td><td>${esc(c.after ?? '（なし）')}</td></tr>`)
    .join('');
  let html = `<p class="stv-move-summary">${esc(plan.summary)}</p>`;
  if (rows) {
    html += `<table class="stv-move-changes"><thead><tr><th scope="col">項目</th><th scope="col">移動前</th><th scope="col"><span class="visually-hidden">から</span></th><th scope="col">移動後</th></tr></thead><tbody>${rows}</tbody></table>`;
  }
  if (plan.blockers.length > 0) {
    html += `<div class="vv-alert vv-alert-danger" role="alert"><div><span class="vv-alert-title">実行できない</span>${plan.blockers.map((b) => `<p>${esc(b)}</p>`).join('')}</div></div>`;
  }
  if (plan.notices.length > 0) {
    html += `<div class="vv-alert vv-alert-warning"><div><span class="vv-alert-title">実行の前に確認すること</span>${plan.notices.map((n) => `<p>${esc(n)}</p>`).join('')}</div></div>`;
  }
  return html;
}

/** 書き込みの状態から、移動の操作を出せるか。無効（経路が無い）・移動の操作が登録されていなければ、出さない。 */
export function moveOffered(status) {
  return Boolean(status?.enabled) && (status.operations ?? []).some((o) => o.key === MOVE_OPERATION);
}
