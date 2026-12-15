// カードに収まるように文字列を切り詰める（全角は 1em、半角は 0.55em と見積もる）。純粋な関数。

export function estimateWidth(text, fontSize) {
  let em = 0;
  for (const ch of text) {
    em += /[\u0000-\u007f｡-ﾟ]/.test(ch) ? 0.55 : 1;
  }
  return em * fontSize;
}

export function fitText(text, fontSize, maxWidth) {
  if (estimateWidth(text, fontSize) <= maxWidth) {
    return text;
  }
  let out = '';
  for (const ch of text) {
    if (estimateWidth(`${out}${ch}…`, fontSize) > maxWidth) {
      break;
    }
    out += ch;
  }
  return `${out}…`;
}
