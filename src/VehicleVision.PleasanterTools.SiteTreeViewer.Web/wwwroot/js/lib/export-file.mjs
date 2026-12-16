// 書き出すファイルの名前と、PNG の大きさ（純粋な関数）。

const pad = (n, w = 2) => String(n).padStart(w, '0');

/** 日時を含む既定のファイル名（ローカル時刻）。例: sitetree-tree-20261216-153045.svg */
export function exportFileName(kind, extension, date) {
  const stamp = `${date.getFullYear()}${pad(date.getMonth() + 1)}${pad(date.getDate())}-${pad(date.getHours())}${pad(date.getMinutes())}${pad(date.getSeconds())}`;
  return `sitetree-${kind}-${stamp}.${extension}`;
}

/** ローカルの時差つきの ISO 8601（例: 2026-12-16T15:30:45+09:00）。 */
export function isoLocal(date) {
  const offset = -date.getTimezoneOffset();
  const sign = offset >= 0 ? '+' : '-';
  const abs = Math.abs(offset);
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}${sign}${pad(Math.floor(abs / 60))}:${pad(abs % 60)}`;
}

// ブラウザの canvas の上限の目安（Chrome: 一辺 16384・面積 約 2.7 億画素。Safari はもっと小さい）
export const PNG_MAX_SIDE = 16384;
export const PNG_MAX_AREA = 150_000_000;

/**
 * 要求した倍率で収まらないときは、収まる倍率まで下げる。
 * @returns {{scale:number,width:number,height:number,reduced:boolean}}
 */
export function fitPngScale(width, height, requested, maxSide = PNG_MAX_SIDE, maxArea = PNG_MAX_AREA) {
  const limit = Math.min(maxSide / width, maxSide / height, Math.sqrt(maxArea / (width * height)));
  const scale = Math.min(requested, Math.floor(limit * 100) / 100);
  return { scale, width: Math.max(1, Math.floor(width * scale)), height: Math.max(1, Math.floor(height * scale)), reduced: scale < requested };
}
