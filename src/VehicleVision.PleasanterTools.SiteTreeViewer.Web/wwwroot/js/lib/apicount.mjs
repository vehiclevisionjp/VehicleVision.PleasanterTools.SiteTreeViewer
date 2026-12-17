// API 呼び出し数のレイヤー（Issue #59）の、画面側の定義。サーバー側の ID（apicount）と結びつく。凡例はアイコンと文言（色だけに頼らない）。

export const API_COUNT_LAYER_ID = 'apicount';

export const apiCountLayer = {
  id: API_COUNT_LAYER_ID,
  legend: [
    { icon: 'api', text: '「API N」＝ API の呼び出し数（ApiCount）が 1 以上のサイト（カードの下辺のピル。クリックで詳細欄）。サブ行に集計日' },
    { icon: 'event', text: '数は 1 日ごとの値です。集計日が古い数は、その日の値で、今日の値ではありません' },
    { icon: 'info', text: '上限（1 サイトあたりの呼び出し数）が無制限のときは、数えないので、印は付きません' },
  ],
};
