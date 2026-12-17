// 権限の差分レイヤーの画面側の登録（凡例）。印・詳細欄はサーバーが返す NodeMark・DetailSection で描く。
import { registerLayer } from './layers.mjs';

export const permissionDiffLegend = [
  { icon: 'compare_arrows', text: '比べる相手のサイトを選ぶと、各サイトの権限が、そのサイトとどう違うかを出す（承継しているサイトは、承継元の行で比べる）' },
  { icon: 'difference', text: '「差 N」＝ 基準と権限が違う相手の数。薄いサイトは、基準と同じ権限。クリックで、行ごとの違いを詳細欄に出す' },
  { icon: 'content_cut', text: '承継しているサイトの詳細欄に、承継を切ったときに変わる内容を出す（選ばなくても出る）' },
  { icon: 'history_toggle_off', text: '「未使用 N」＝ 承継しているのに、サイト自身の権限の行が DB に残っている（切ると置き換わる）' },
];

registerLayer({ id: 'permissiondiff', legend: permissionDiffLegend });
