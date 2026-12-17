// レイヤーの引数の、画面側の純粋な関数（DOM に触れない）。

/** すべての引数が任意（required が false）のレイヤーは、選ばなくても読み込む。引数が無いレイヤーは、対象外（false）。 */
export function isOptionalLayer(def) {
  const params = def?.parameters ?? [];
  return params.length > 0 && params.every((p) => p.required === false);
}

/** サイトを選ぶ引数の選択肢（仮想のノードを除く。名前と ID）。ID 順。 */
export function siteOptions(nodes) {
  return nodes
    .filter((n) => !n.virtual && Number.isFinite(Number(n.id)))
    .map((n) => ({ id: Number(n.id), text: `${n.title}（ID ${n.id}）` }))
    .sort((a, b) => a.id - b.id);
}
