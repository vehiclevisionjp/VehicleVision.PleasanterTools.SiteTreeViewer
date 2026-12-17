// サイトの状態のレイヤー（Issue #58）の、画面側の定義。サーバー側の ID（sitestate）と結びつく。凡例はアイコンと文言（色だけに頼らない）。

export const SITE_STATE_LAYER_ID = 'sitestate';

export const siteStateLayer = {
  id: SITE_STATE_LAYER_ID,
  legend: [
    { icon: 'lock', text: '「ロック中」＝ テーブルがロックされているサイト（カードの下辺のピル）。詳細欄にロックした利用者と時刻' },
    { icon: 'tune', text: '「状態 N」＝ ロック以外の状態の数（キャッシュ有効・履歴を一覧に表示・ロック許可）。サブ行に内訳' },
    { icon: 'cached', text: 'キャッシュ ＝ サイトの設定のキャッシュが有効（パラメーターで無効なら働かない）' },
    { icon: 'history', text: '履歴を一覧に表示 ＝ 一覧に履歴を出す設定。履歴の中身は読まない' },
    { icon: 'lock_open', text: 'ロック許可 ＝ ロックを許可しているが、いまはロックされていない' },
  ],
};
