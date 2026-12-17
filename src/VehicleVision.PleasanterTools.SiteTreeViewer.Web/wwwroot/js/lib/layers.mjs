// レイヤーの画面側の登録。サーバー側の定義（/api/layers）と、同じ ID で結びつく。
// 新しいレイヤーは registerLayer を 1 回呼ぶだけ（ベースのツリーは触らない。_documents/レイヤーの足し方.md）。

import { exposureLayer } from './exposure.mjs';
import { scriptLayer } from './scripts.mjs';
import { apiCountLayer } from './apicount.mjs';
import { volumeLayer } from './volume.mjs';
import { settingsPresenceLayer } from './settingspresence.mjs';
import { aggregateLayer } from './aggregate.mjs';
import { columnAccessLayer } from './columnaccess.mjs';
import { siteStateLayer } from './sitestate.mjs';
import { stampLayer } from './stamp.mjs';

const registry = new Map();

/**
 * @param {{id:string, legend?:{icon:string,text:string}[]}} definition
 *   legend: 凡例の項目（HTML に出す。アイコンと文言）。印の描画（まとまり・枝・ピル・丸印・薄く）は、サーバーが返す NodeMark の項目で決まる。
 */
export function registerLayer(definition) {
  if (!definition?.id) {
    throw new Error('layer id is required');
  }
  registry.set(definition.id, { legend: [], ...definition });
}

export function getLayerUi(id) {
  return registry.get(id) ?? { id, legend: [] };
}

/** 複数レイヤーの印を、有効にした順に重ねて 1 サイト分へ合成する（後のレイヤーが、同じ項目を上書き）。 */
export function mergeMarks(marks) {
  const merged = { subLabels: [], badges: [] };
  for (const m of marks) {
    if (!m) {
      continue;
    }
    if (m.subLabel) {
      merged.subLabels.push(m.subLabel);
    }
    if (m.badge) {
      merged.badges.push(m.badge);
    }
    for (const key of ['group', 'branch', 'branchSymbol', 'branchSymbolLabel', 'corner']) {
      if (m[key] != null) {
        merged[key] = m[key];
      }
    }
    if (m.dim) {
      merged.dim = true;
    }
  }
  return merged;
}

registerLayer({
  id: 'inheritance',
  legend: [
    { icon: 'horizontal_rule', text: '実線（太め）＝承継元の色で、権限を承継している枝' },
    { icon: 'more_horiz', text: '灰色の点線＝独自の権限を持つサイトの枝' },
    { icon: 'content_cut', text: '親の承継を切っている（独自の権限を持つ）。枝に ✂' },
    { icon: 'north_east', text: '親とは別のサイトから承継している。枝に ↗' },
    { icon: 'delete', text: '承継元がゴミ箱にある（ゴミ箱から戻せる）。枝に ✕' },
    { icon: 'search_off', text: '承継元が見つからない（物理的に削除済み、または存在しない）。枝に ？' },
  ],
});
registerLayer({
  id: 'permissions',
  legend: [{ icon: 'key', text: '「権限 N」＝ 独自の権限の行数。クリックで中身を詳細欄に出す' }],
});
registerLayer(exposureLayer);
registerLayer(scriptLayer);
registerLayer(apiCountLayer);
registerLayer(volumeLayer);
registerLayer(settingsPresenceLayer);
registerLayer(aggregateLayer);
registerLayer(columnAccessLayer);
registerLayer(siteStateLayer);
registerLayer(stampLayer);
registerLayer({
  id: 'access',
  legend: [
    { icon: 'check', text: 'チェック ＝ アクセス可（読み取りできる）' },
    { icon: 'lock', text: 'ロック ＝ アクセス不可（薄く表示）' },
    { icon: 'help', text: '？ ＝ 判定できない（承継元が見つからない・相手を解決できない権限の行）' },
  ],
});
registerLayer({
  id: 'inspection',
  legend: [
    { icon: 'warning', text: '警告 ＝ 点検で問題が見つかったサイト（カードの右上。サブ行に項目名）。詳細欄に内容' },
    { icon: 'fact_check', text: '一覧は「点検」ビュー' },
  ],
});
registerLayer({
  id: 'invalidprincipal',
  legend: [
    { icon: 'person_off', text: '「無効 N」＝ 権限の行のうち、存在しない・無効な相手を指す行の数（カードの右上にも印。内訳は、印へ合わせた時の表示と詳細欄に出す）' },
    { icon: 'person', text: '利用者・グループ・組織の別と、「存在しない」「無効」の別は、詳細欄に行ごとに出す' },
    { icon: 'block', text: '相手の指定がない行は「相手の指定なし」。承継しているサイトには、承継元の行の件数を出す' },
  ],
});
registerLayer({
  id: 'recordperm',
  legend: [
    { icon: 'lock_person', text: '「N 件」＝ 権限の行を持つレコードの数（サイトの権限は数えない。詳細欄に行数）' },
    { icon: 'delete', text: '「ゴミ箱 N」＝ ゴミ箱のレコードにだけ権限の行が残るサイト' },
  ],
});
registerLayer({
  id: 'diff',
  legend: [
    { icon: 'check', text: 'チェック ＝ 追加されたサイト' },
    { icon: 'content_cut', text: 'はさみ ＝ 承継を切断した（承継 → 独自設定）' },
    { icon: 'link', text: 'リンク ＝ 承継を復活した（独自設定 → 承継）' },
    { icon: 'link_off', text: 'リンク切れ ＝ 承継元を付け替えた・見つからなくなった' },
    { icon: 'key', text: '鍵 ＝ 権限が増減した（サブ行に増減の数。詳細欄に中身）' },
    { icon: 'info', text: 'ｉ ＝ 名前・親・種別が変わった' },
    { icon: 'horizontal_rule', text: '薄いサイト ＝ 変更なし。削除されたサイトは「スナップショット」ビューの一覧で見る' },
  ],
});
