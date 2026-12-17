// ボリュームのレイヤー（Issue #95）の、画面側の定義。サーバー側の ID（volume）と結びつく。凡例はアイコンと記号と文言（色だけに頼らない）。

export const VOLUME_LAYER_ID = 'volume';

export const volumeLayer = {
  id: VOLUME_LAYER_ID,
  legend: [
    { icon: 'database', text: 'ピル＝添付の合計容量（KB・MB・GB）。サブ行は「レコード数・添付の件数・印」。クリックで詳細欄（最終更新・種類別・拡張子別）' },
    { icon: 'history', text: '「⌛ N 日」＝ 最終更新から 365 日以上たったサイト。「○ なし」＝ レコードが 1 件もないサイト' },
    { icon: 'warning', text: '「▲ 大容量」＝ 添付の合計が 1 GB 以上のサイト（ピルは警告のアイコンになります）' },
  ],
};
