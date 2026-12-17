// 作成者・更新者のレイヤー（Issue #61）の、画面側の定義。サーバー側の ID（stamp）と結びつく。凡例はアイコンと文言（色だけに頼らない）。

export const STAMP_LAYER_ID = 'stamp';

export const stampLayer = {
  id: STAMP_LAYER_ID,
  legend: [
    { icon: 'history', text: 'サブ行の「更新: 名前」＝ サイトの更新者。詳細欄に、作成者・作成日時・更新者・更新日時を出す' },
    { icon: 'person_off', text: '「無効な利用者」＝ 作成者か更新者が無効な利用者のサイト。「利用者が見つからない」＝ 削除済み・別のテナントなどで、利用者の表にないサイト' },
    { icon: 'info', text: '日時は DB の値のまま（Pleasanter は UTC で保存）。サイト内のレコードの更新では、更新者は変わらない' },
  ],
};
