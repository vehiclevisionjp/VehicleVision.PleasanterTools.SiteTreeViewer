// 組織・グループ・利用者のツリー（Issue #96）の表示用の純粋な関数（DOM に依存しない。HTML の文字列を返す）。
// ツリーの中身はサーバー側（Core の OrgTree）。ここは、返ってきた結果を、アイコンと文言つきで並べるだけ（色だけに頼らない）。

const icon = (name, style = '') => `<span class="material-symbols-rounded" aria-hidden="true"${style ? ` style="${style}"` : ''}>${name}</span>`;

/** 組織・グループの切り替え。 */
export const TABS = [
  { id: 'dept', icon: 'apartment', label: '組織のツリー' },
  { id: 'group', icon: 'group', label: 'グループのツリー' },
];

/** 一覧の行数の上限（Core の OrgTree.Limit と同じ）。 */
export const LIMIT = 500;

const NONE_LABEL = '組織なし';
const MISSING_DEPT_LABEL = '所属の組織が見つからない';

/**
 * ノードの識別子。同じ利用者・グループは、複数の親の下に出るので、「親の識別子 + 種類（d 組織・g グループ・u 利用者。複製の節の下は cd・cu）と ID」にして、
 * 出現ごとに一意にする（展開の状態・選択が混ざらない）。
 */
export function nodeKey(parentKey, kind, id) {
  return `${parentKey ?? ''}/${kind}${id}`;
}

/** 親の識別子の経路に、同じグループがもう 1 度現れるか。現れるなら、開かない（循環）。 */
export function isLoop(parentKey, groupId) {
  return String(parentKey ?? '').split('/').includes(`g${groupId}`);
}

const chip = (text, name, title = '', muted = false) =>
  `<span class="stv-chip${muted ? ' is-muted' : ''}"${title ? ` title="${title}"` : ''}>${icon(name)}${text}</span>`;

const disabledChip = () => chip('無効', 'block');

function toggle(expandable, label, esc) {
  return expandable
    ? `<button type="button" class="stv-org-toggle" data-toggle aria-expanded="false" aria-label="${esc(label)}を開く">${icon('chevron_right')}</button>`
    : '<span class="stv-org-toggle is-leaf" aria-hidden="true"></span>';
}

function item(attrs, expandable, labelText, body, esc, extraClass = '') {
  return `<li class="stv-org-item${extraClass}" role="treeitem"${expandable ? ' aria-expanded="false"' : ''} ${attrs}>`
    + `<div class="stv-org-row">${toggle(expandable, labelText, esc)}${body}</div>`
    + (expandable ? '<ul class="stv-org-children" role="group" hidden></ul>' : '')
    + '</li>';
}

function label(type, id, iconName, text, esc, extra = '') {
  return `<button type="button" class="stv-org-label" data-select data-type="${esc(type)}" data-id="${Number(id)}">${icon(esc(iconName))}<span class="stv-org-name">${esc(text)}</span></button>${extra}`;
}

/** 組織のツリーの 1 段目（所属なし・見つからないも含む）。 */
export function deptNodeHtml(node, esc) {
  const none = node.kind === 'none';
  const missing = node.kind === 'missing';
  const name = none ? NONE_LABEL : missing ? MISSING_DEPT_LABEL : node.name;
  const iconName = none ? 'person_off' : missing ? 'help' : 'apartment';
  const counts = chip(`${Number(node.users)} 人`, 'person', node.disabled ? '' : `有効な利用者 ${Number(node.activeUsers)} 人`)
    + (node.activeUsers !== node.users ? chip(`無効 ${Number(node.users - node.activeUsers)}`, 'block') : '');
  const code = node.code ? `<span class="stv-org-sub">${esc(node.code)}</span>` : '';
  const body = label('dept', node.id, iconName, name, esc, `${code}${node.disabled ? disabledChip() : ''}${counts}`);
  return item(`data-kind="dept" data-id="${Number(node.id)}" data-node="${nodeKey('', 'd', node.id)}"`, node.users > 0, name, body, esc, node.disabled ? ' is-disabled' : '');
}

/** 利用者（組織の下）。 */
export function userNodeHtml(user, esc, parentKey = '') {
  const body = label('user', user.userId, 'person', user.name || user.loginId, esc, `<span class="stv-org-sub">${esc(user.loginId)}</span>${user.disabled ? disabledChip() : ''}`);
  return item(`data-kind="user" data-id="${Number(user.userId)}" data-node="${esc(nodeKey(parentKey, 'u', user.userId))}"`, false, user.name, body, esc, user.disabled ? ' is-disabled' : '');
}

/** 件数の注記（"（上限 500 件。ほか N 件）"）。 */
export function moreHtml(total, shown, esc) {
  return total > shown
    ? `<li class="stv-org-more" role="none">${icon('more_horiz')}${esc(`ほか ${total - shown} 件（一覧は ${LIMIT} 件まで）`)}</li>`
    : '';
}

/** 組織の下の利用者の一覧。 */
export function deptUsersHtml(result, esc, parentKey = '') {
  return result.users.map((u) => userNodeHtml(u, esc, parentKey)).join('') + moreHtml(result.total, result.users.length, esc);
}

function groupChips(node, esc) {
  const parts = [];
  if (node.disabled) {
    parts.push(disabledChip());
  }
  if (node.inCycle) {
    parts.push(chip('循環', 'sync_problem', esc('入れ子が循環している')));
  }
  if (node.directUsers > 0) {
    parts.push(chip(`直接 ${Number(node.directUsers)}`, 'person', '直接の構成員の利用者'));
  }
  if (node.nestedGroups > 0) {
    parts.push(chip(`入れ子を含む ${Number(node.nestedUsers)}`, 'groups', `入れ子を含む構成員の利用者（重複は 1 人。子孫のグループ ${Number(node.nestedGroups)} 件）`));
  }
  if (node.copiesStale) {
    parts.push(chip('複製が不一致', 'warning', '保存された複製の行が、入れ子の定義と食い違っている'));
  }
  if (node.directDepts > 0) {
    parts.push(chip(`${Number(node.directDepts)}`, 'apartment', '直接の構成員の組織'));
  }
  if (node.childGroups > 0) {
    parts.push(chip(`${Number(node.childGroups)}`, 'account_tree', '入れ子の子グループ'));
  }
  return parts.join('');
}

/** グループ 1 つ。parentKey は、親の識別子（ここまでに開いてきたグループの経路。同じグループが現れたら、循環として開かない）。 */
export function groupNodeHtml(node, esc, parentKey = '') {
  const key = nodeKey(parentKey, 'g', node.groupId);
  if (node.missing) {
    const body = `<span class="stv-org-label is-static">${icon('help')}<span class="stv-org-name">${esc(`見つからないグループ（ID ${node.groupId}。別のテナントか削除済み）`)}</span></span>`;
    return item(`data-kind="group" data-id="${Number(node.groupId)}" data-node="${esc(key)}"`, false, '見つからないグループ', body, esc, ' is-disabled');
  }
  const loop = isLoop(parentKey, node.groupId);
  const hasContent = node.directUsers + node.directDepts + node.childGroups + node.nestedCopies > 0;
  const expandable = hasContent && !loop;
  const extra = (loop ? chip('循環（上位と同じ。開かない）', 'sync_problem', esc('入れ子の循環のため、ここでは開かない')) : '') + groupChips(node, esc);
  const body = label('group', node.groupId, 'group', node.name, esc, extra);
  return item(`data-kind="group" data-id="${Number(node.groupId)}" data-node="${esc(key)}"`, expandable, node.name, body, esc, node.disabled ? ' is-disabled' : '');
}

function memberChips(member, esc) {
  return (member.admin ? chip('管理者', 'admin_panel_settings', esc('グループの編集権限。サイトの権限には効かない')) : '')
    + (member.disabled ? disabledChip() : '');
}

function userMemberHtml(m, esc, parentKey, kind) {
  if (m.missing) {
    return `<li class="stv-org-item is-disabled" role="treeitem"><div class="stv-org-row"><span class="stv-org-toggle is-leaf" aria-hidden="true"></span><span class="stv-org-label is-static">${icon('help')}<span class="stv-org-name">${esc(`見つからない利用者（ID ${m.userId}。別のテナントか削除済み）`)}</span></span>${memberChips(m, esc)}</div></li>`;
  }
  const dept = m.deptName ? `<span class="stv-org-sub">${esc(m.deptName)}</span>` : '';
  const body = label('user', m.userId, 'person', m.name || m.loginId, esc, `<span class="stv-org-sub">${esc(m.loginId)}</span>${dept}${memberChips(m, esc)}`);
  return item(`data-kind="user" data-id="${Number(m.userId)}" data-node="${esc(nodeKey(parentKey, kind, m.userId))}"`, false, m.name, body, esc, m.disabled ? ' is-disabled' : '');
}

function deptMemberHtml(m, esc, parentKey, kind) {
  if (m.missing) {
    return `<li class="stv-org-item is-disabled" role="treeitem"><div class="stv-org-row"><span class="stv-org-toggle is-leaf" aria-hidden="true"></span><span class="stv-org-label is-static">${icon('help')}<span class="stv-org-name">${esc(`見つからない組織（ID ${m.deptId}。別のテナントか削除済み）`)}</span></span>${memberChips(m, esc)}</div></li>`;
  }
  const body = label('dept', m.deptId, 'apartment', m.name, esc, `${memberChips(m, esc)}${chip(`${Number(m.users)} 人`, 'person')}`);
  return item(`data-kind="dept" data-id="${Number(m.deptId)}" data-node="${esc(nodeKey(parentKey, kind, m.deptId))}"`, false, m.name, body, esc, m.disabled ? ' is-disabled' : '');
}

function section(title, iconName, note, listHtml, esc) {
  return `<li class="stv-org-section" role="none"><div class="stv-org-section-head">${icon(esc(iconName))}<strong>${esc(title)}</strong>${note ? `<span class="stv-org-sub">${esc(note)}</span>` : ''}</div><ul class="stv-org-list" role="group">${listHtml}</ul></li>`;
}

/**
 * グループを開いたときの中身。直接の構成員・入れ子の子グループ・入れ子から複製された行を、節で分ける。
 * 複製された行は、直接の構成員ではない（評価の時に展開されない）ので、別の節にして、混ぜない。
 * parentKey は、開いたグループ自身の識別子（子のノードの識別子の元になる）。
 */
export function groupChildrenHtml(expansion, esc, parentKey = '') {
  const own = parentKey || nodeKey('', 'g', expansion.group.groupId);
  const sections = [];
  if (expansion.children.length > 0) {
    sections.push(section('入れ子の子グループ', 'account_tree', '', expansion.children.map((c) => groupNodeHtml(c, esc, own)).join('') + moreHtml(expansion.childrenTotal, expansion.children.length, esc), esc));
  }
  const direct = expansion.depts.map((d) => deptMemberHtml(d, esc, own, 'd')).join('')
    + moreHtml(expansion.deptsTotal, expansion.depts.length, esc)
    + expansion.users.map((u) => userMemberHtml(u, esc, own, 'u')).join('')
    + moreHtml(expansion.usersTotal, expansion.users.length, esc);
  if (direct !== '') {
    sections.push(section('直接の構成員', 'group', '', direct, esc));
  }
  const copies = expansion.copyDepts.map((d) => deptMemberHtml(d, esc, own, 'cd')).join('')
    + moreHtml(expansion.copyDeptsTotal, expansion.copyDepts.length, esc)
    + expansion.copyUsers.map((u) => userMemberHtml(u, esc, own, 'cu')).join('')
    + moreHtml(expansion.copyUsersTotal, expansion.copyUsers.length, esc);
  if (copies !== '') {
    sections.push(section('入れ子から複製された構成員', 'content_copy', 'Pleasanter が保存した複製の行。直接の構成員ではない', copies, esc));
  }
  return sections.join('');
}

const stat = (iconName, text, value, esc) => `<li>${icon(esc(iconName), 'vertical-align:middle')} ${esc(text)}: <strong>${esc(String(value))}</strong></li>`;

/** 詳細欄。 */
export function detailHtml(detail, esc) {
  const type = detail.type;
  const none = type === 'none';
  const missing = type === 'missing';
  const iconName = { dept: 'apartment', none: 'person_off', missing: 'help', group: 'group', user: 'person' }[type] ?? 'info';
  const name = none ? NONE_LABEL : missing ? MISSING_DEPT_LABEL : detail.name || detail.loginId || '';
  const badges = (detail.disabled ? `<span class="vv-badge vv-badge-warning">${icon('block', 'font-size:16px;vertical-align:middle')} 無効</span>` : '')
    + (detail.group?.inCycle ? ` <span class="vv-badge vv-badge-warning">${icon('sync_problem', 'font-size:16px;vertical-align:middle')} 循環</span>` : '');
  const stats = [];
  if (detail.code) {
    stats.push(stat('tag', '組織コード', detail.code, esc));
  }
  if (detail.loginId) {
    stats.push(stat('badge', 'ログイン ID', detail.loginId, esc));
  }
  if (type === 'user') {
    stats.push(stat('apartment', '所属', detail.deptName || NONE_LABEL, esc));
  }
  if (detail.users != null) {
    stats.push(stat('person', '所属人数', `${detail.users}（有効 ${detail.activeUsers}）`, esc));
  }
  if (detail.group) {
    const g = detail.group;
    stats.push(stat('person', '直接の構成員（利用者）', g.directUsers, esc));
    stats.push(stat('apartment', '直接の構成員（組織）', g.directDepts, esc));
    stats.push(stat('groups', '入れ子を含む構成員（利用者。重複は 1 人）', g.nestedUsers, esc));
    stats.push(stat('account_tree', '入れ子の子グループ（直接 / 子孫すべて）', `${g.childGroups} / ${g.nestedGroups}`, esc));
    stats.push(stat('arrow_upward', '入れ子の親グループ', g.parentGroups, esc));
    stats.push(stat('content_copy', '入れ子から複製された行', g.nestedCopies, esc));
    stats.push(stat('admin_panel_settings', '管理者（グループの編集権限）', g.admins, esc));
  }
  if (detail.parentGroups?.length > 0) {
    stats.push(stat('arrow_upward', '親グループ', detail.parentGroups.join('・'), esc));
  }
  const memberships = detail.memberships?.length > 0
    ? `<h3>${icon('group', 'vertical-align:middle')} 直接の構成員として属するグループ</h3><ul class="stv-org-memberships">${detail.memberships.map((m) => `<li>${icon('group')}${esc(m.name)}${m.admin ? chip('管理者', 'admin_panel_settings') : ''}${m.disabled ? disabledChip() : ''}</li>`).join('')}</ul>`
    : '';
  const canUse = ['dept', 'group', 'user'].includes(type) && detail.id > 0;
  const use = canUse
    ? `<h3>${icon('lock', 'vertical-align:middle')} このノードを使うサイト</h3><p>権限の行があるサイト <strong>${Number(detail.permissionSites)}</strong> 件（ゴミ箱のサイトは含めない）。</p><button type="button" class="vv-btn vv-btn-sm" data-access data-type="${esc(type)}" data-id="${Number(detail.id)}">${icon('manage_search')} アクセスのビューで、アクセスできるサイトを見る</button>`
    : '';
  const notes = detail.notes?.length > 0 ? `<ul class="stv-notes">${detail.notes.map((n) => `<li>${icon('info')}${esc(n)}</li>`).join('')}</ul>` : '';
  return `<h2>${icon(esc(iconName), 'vertical-align:middle')} ${esc(name)} ${badges}</h2>${stats.length ? `<ul class="stv-inspect-counts">${stats.join('')}</ul>` : ''}${notes}${memberships}${use}`;
}

/** 1 段目の見出し（テナント）。 */
export function rootHtml(tab, tree, esc, tenantLabel = 'テナント') {
  const count = tab === 'dept' ? `組織 ${tree.depts}・利用者 ${tree.users}` : `グループ ${tree.groups}`;
  return `<ul class="stv-org-tree" role="tree" aria-label="${tab === 'dept' ? '組織のツリー' : 'グループのツリー'}"><li class="stv-org-item stv-org-root" role="treeitem" aria-expanded="true"><div class="stv-org-row">${icon('domain')}<strong class="stv-org-name">${esc(tenantLabel)}</strong>${chip(esc(count), 'summarize')}</div>`
    + `<ul class="stv-org-children" role="group">${tab === 'dept' ? tree.nodes.map((n) => deptNodeHtml(n, esc)).join('') : tree.roots.map((n) => groupNodeHtml(n, esc, '')).join('')}</ul></li></ul>`;
}
