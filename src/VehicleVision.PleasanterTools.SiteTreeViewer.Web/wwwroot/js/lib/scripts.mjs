// スクリプトのレイヤー（Issue #54）の、画面側の定義。サーバー側の ID（scripts）と結びつく。凡例はアイコンと文言（色だけに頼らない）。

export const SCRIPT_LAYER_ID = 'scripts';

export const scriptLayer = {
  id: SCRIPT_LAYER_ID,
  legend: [
    { icon: 'code', text: '「有効 N」＝ 働くスクリプト・サーバースクリプトの合計（カードの下辺のピル。クリックで詳細欄）。サブ行に「スクリプト N・サーバー N（停止 N）」' },
    { icon: 'code_off', text: '「停止中」＝ 働くものが 0 件のサイト（すべて停止中・本文なし・動く場所なし）。サブ行は「スクリプト停止」など' },
    { icon: 'error', text: '「不明」＝ 設定の JSON を読めないサイト（設定に Scripts・ServerScripts を含むものだけ）' },
    { icon: 'info', text: '詳細欄に、タイトル・状態・動く場所（サーバースクリプトは契機）を出す。スクリプトの本文は読まない・出さない' },
  ],
};
