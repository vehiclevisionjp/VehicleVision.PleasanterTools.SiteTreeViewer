// 親・承継元・リンク先が、ゴミ箱にあるのか、見つからないのかの区別（画面から切り離した純粋な関数。DOM に触れない）。
//  - trash（ゴミ箱にある）: Pleasanter のゴミ箱（Sites_deleted）にある。ゴミ箱から戻せる。
//  - missing（見つからない）: Sites にも Sites_deleted にもない。物理的に削除済み、または存在しない。アプリからは戻せない。
// 判定と文言（説明）はサーバー（Core の GoneSites）。ここは、アイコンと、サーバーの値が無いときの代わりの文言だけを持つ。

/** 状態ごとのアイコンと短い呼び方。色だけに頼らず、アイコンと文言で区別する。 */
export const GONE_STATES = Object.freeze({
  trash: { icon: 'delete', label: 'ゴミ箱にある' },
  missing: { icon: 'search_off', label: '見つからない' },
});

export const goneState = (state) => GONE_STATES[state] ?? GONE_STATES.missing;

/** サーバーが返す説明が無いときの、見つからないサイトの説明。 */
export const missingDescription = (siteId) => `見つからない（ID ${siteId}。物理的に削除済み、または存在しない）`;

/** サイトの親が「ツリーに無い」ときの、親の状態（GET /api/tree の gone の 1 件）。無い・親がいるときは null。 */
export function parentGoneOf(node) {
  return node?.parentGone ?? null;
}

/** カードのサブ行に添える、親の異常（先頭の「・」つき）。親が見つかるなら空文字。 */
export function orphanSuffix(node) {
  if (!node?.orphan) {
    return '';
  }
  if (node.parentCycle) {
    return '・親子が輪になっている';
  }
  return node.parentGone?.state === 'trash' ? '・親がゴミ箱にある' : '・親が見つからない';
}

/** 詳細欄の「親」の項目（親がツリーに無いとき）。親が見つかる・最上位なら null。 */
export function orphanParentItem(node) {
  if (!node?.orphan) {
    return null;
  }
  if (node.parentCycle) {
    return { label: '親', value: `親子が輪になっている（ID ${node.parentId}）`, icon: 'sync_problem' };
  }
  const gone = node.parentGone ?? { state: 'missing', description: missingDescription(node.parentId) };
  return { label: '親', value: gone.description ?? missingDescription(node.parentId), icon: goneState(gone.state).icon };
}

/** 点検・リンク切れの理由の符号（Deleted / Missing）から、状態（trash / missing）へ。Deleted は、ゴミ箱にある。 */
export const reasonState = (reason) => (reason === 'Deleted' ? 'trash' : 'missing');

/** 理由の符号の、短い呼び方（ゴミ箱にある / 見つからない）。 */
export const reasonLabel = (reason) => goneState(reasonState(reason)).label;
