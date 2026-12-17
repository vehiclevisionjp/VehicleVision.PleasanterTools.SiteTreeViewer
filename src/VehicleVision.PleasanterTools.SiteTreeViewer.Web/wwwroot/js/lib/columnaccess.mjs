// 項目の権限のレイヤー（Issue #55）の、画面側の定義。サーバー側の ID（columnaccess）と結びつく。
// 凡例はアイコンと文言（色だけに頼らない）。

export const COLUMN_ACCESS_LAYER_ID = 'columnaccess';

export const columnAccessLayer = {
  id: COLUMN_ACCESS_LAYER_ID,
  legend: [
    { icon: 'view_column', text: '列のアイコンの数 N ＝ 項目（列）の読み取り・作成・更新に、権限・アクセス制御の設定がある項目の数。クリックで内訳を詳細欄に出す' },
    { icon: 'visibility', text: '目 ＝ 読み取りの制限' },
    { icon: 'add_circle', text: '＋ ＝ 作成の制限' },
    { icon: 'edit', text: '鉛筆 ＝ 更新の制限' },
    { icon: 'info', text: '承継の対象ではない。サイトごとの設定（承継しているサイトも、そのサイト自身の設定だけを見る）' },
  ],
};
