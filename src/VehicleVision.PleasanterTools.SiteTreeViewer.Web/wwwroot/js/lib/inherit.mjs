// 権限の承継の切断・復活（Issue #35）の、DOM に触れない部分。要求の組み立てと表示の文字列。
// 検証（締め出し・空・管理側の権限など）の正本はサーバー側（プレビューの Blockers）。

export const MODES = [
  { value: 'copy', label: '承継元の権限を複製する（読み取りの可否は変わらない）' },
  { value: 'operator-only', label: '操作用の利用者だけにする（ほかは権限を失う）' },
];

/** 切断の要求。 */
export const buildDisconnect = (siteId, mode = 'copy') => ({ siteId, action: 'disconnect', mode });

/** 復活の要求。holderId は、承継元のサイトの絶対 ID（親ではない）。 */
export const buildReconnect = (siteId, holderId) => ({ siteId, action: 'reconnect', holderId: Number(holderId) });

/** 現在の承継の説明。 */
export function describeHolder(view) {
  if (!view.inherits) {
    return '独自の権限を持っている（承継していない）。';
  }
  return view.holderMissing
    ? `ID ${view.holderId} のサイトの権限を承継している（そのサイトは見つからない）。`
    : `「${view.holderTitle}」（ID ${view.holderId}）の権限を承継している。`;
}

/** 承継元の候補の選択肢（文字列の HTML）。 */
export function candidateOptions(candidates, esc) {
  return candidates.map((c) => `<option value="${esc(c.id)}">${esc(c.title)}（ID ${esc(c.id)}）</option>`).join('');
}

/** 実行の確認の文言。 */
export const confirmText = (plan) => `${plan.summary}。Pleasanter の権限の承継を実際に変更します。よろしいですか。`;
