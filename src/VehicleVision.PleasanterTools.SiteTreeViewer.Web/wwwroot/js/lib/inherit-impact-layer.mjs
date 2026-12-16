// 承継の影響範囲レイヤーの画面側の登録（凡例）。印・詳細欄はサーバーが返す NodeMark・DetailSection で描く。
import { registerLayer } from './layers.mjs';

export const inheritImpactLegend = [
  { icon: 'device_hub', text: '「承継の子 N」＝ このサイトを承継元にしているサイトの数（直接のみ）。クリックで、子の一覧と影響を詳細欄に出す' },
  { icon: 'block', text: '「削除不可」＝ 削除の範囲（サイトと子孫）の外に承継の子があり、Pleasanter が削除させない' },
  { icon: 'how_to_reg', text: '詳細欄に、権限の変更・付け替え・削除で読み取りができなくなる可能性のある利用者を出す' },
];

registerLayer({ id: 'inheritimpact', legend: inheritImpactLegend });
