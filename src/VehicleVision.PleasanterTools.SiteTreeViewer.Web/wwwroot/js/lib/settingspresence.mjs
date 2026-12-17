// 設定の有無のレイヤー（Issue #57）の、画面側の定義。サーバー側の ID（settings）と結びつく。凡例はアイコンと文言（色だけに頼らない）。

export const SETTINGS_PRESENCE_LAYER_ID = 'settings';

export const settingsPresenceLayer = {
  id: SETTINGS_PRESENCE_LAYER_ID,
  legend: [
    { icon: 'tune', text: '「設定 N」＝ 既定と違う設定がある区分の数（カードの下辺のピル。クリックで詳細欄）。サブ行に区分の名前' },
    { icon: 'error', text: '「不明」＝ 設定の JSON を読めないサイト' },
    { icon: 'info', text: '詳細欄に、区分（エディタ・一覧・絞り込み・ビュー・通知・リマインダー・プロセス・ステータスコントロール・エクスポート）ごとの件数と停止中の件数を出す。中身は読まない・出さない' },
  ],
};
