// 集計・コピーのレイヤー（Issue #60）の、画面側の定義。サーバー側の ID（aggregate）と結びつく。凡例はアイコンと文言（色だけに頼らない）。

export const AGGREGATE_LAYER_ID = 'aggregate';

export const aggregateLayer = {
  id: AGGREGATE_LAYER_ID,
  legend: [
    { icon: 'functions', text: '「関係 N」＝ そのサイトがつながる集計・コピーの件数の合計（カードの下辺のピル。クリックで詳細欄）。サブ行に「集計先・集計元・コピー元・コピー先」の件数' },
    { icon: 'warning', text: '右上の警告 ＝ 働かない集計（元サイトのリンクに、集計先とリンク列の組がない）、または集計先・リンク先がゴミ箱にある・見つからない' },
    { icon: 'error', text: '「不明」＝ 設定の JSON を読めないサイト' },
    { icon: 'info', text: '集計は元サイトの設定に、コピーは Links のルックアップに由来する。詳細欄に、種別・列・状態を出す' },
  ],
};
