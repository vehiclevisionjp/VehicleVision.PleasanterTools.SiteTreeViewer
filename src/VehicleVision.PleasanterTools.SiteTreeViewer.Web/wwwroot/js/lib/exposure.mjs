// 公開・全ユーザーのレイヤー（Issue #48）の、画面側の定義。サーバー側の ID（exposure）と結びつく。
// 凡例はアイコンと文言（色だけに頼らない）。印の強さの順は、サーバー（ExposureLayer）と同じ。

export const EXPOSURE_LAYER_ID = 'exposure';

export const exposureLayer = {
  id: EXPOSURE_LAYER_ID,
  legend: [
    { icon: 'admin_panel_settings', text: '管理者 ＝ 全ユーザーに、サイト管理・権限管理を含む権限を付与している（赤の丸印。最も強い）' },
    { icon: 'edit', text: '鉛筆 ＝ 全ユーザーに、作成・更新・削除・インポートのいずれかを付与している（赤の丸印）' },
    { icon: 'public', text: '地球 ＝ 公開。ログインなしで読み取れる（黄の丸印。読み取りのみ）' },
    { icon: 'groups', text: '人々 ＝ 全ユーザーに、読み取り（とメール送信・エクスポート）を付与している（灰の丸印）' },
    { icon: 'info', text: '丸印の強さの順は、管理・更新以上・公開・読み取り。両方あるサイトは、強い印を出し、サブ行に両方を書く。詳細欄に根拠の行を出す' },
  ],
};
