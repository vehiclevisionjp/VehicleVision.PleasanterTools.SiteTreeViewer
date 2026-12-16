// 無効な権限の対象のレイヤー（Issue #47）の、DOM に触れない部分。詳細欄の節から、権限の編集への導線を決める。

export const INVALID_LAYER_ID = 'invalidprincipal';

/**
 * 詳細欄の節が、そのサイト自身の権限の行か。承継しているサイトの節は、各行が承継元のサイトへのリンク（siteId）を持つ。
 * 権限の編集を開けるのは、自身の行の節だけ（承継しているサイトは、承継元で編集する）。
 */
export function isOwnSection(section) {
  const items = section?.items ?? [];
  return items.length > 0 && !items.some((item) => item.siteId != null);
}

/** 権限の編集を開くボタン（書き込みが有効なときだけ、呼び出し側が足す）。 */
export function editButtonHtml() {
  return '<p><button type="button" class="vv-btn vv-btn-sm" data-invalid-edit><span class="material-symbols-rounded" aria-hidden="true">edit</span> 権限の編集を開く</button></p>';
}
