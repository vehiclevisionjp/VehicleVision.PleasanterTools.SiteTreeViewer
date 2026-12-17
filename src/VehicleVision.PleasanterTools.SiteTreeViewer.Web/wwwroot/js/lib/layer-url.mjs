// レイヤーの組み合わせを URL のクエリへ保存・復元する、画面側の純粋な関数（DOM に触れない）。
// 形式: ?layers=access,inheritance&p.access.userId=5（レイヤー ID のコンマ区切りと、引数 p.<レイヤー ID>.<引数名>）。

const LAYERS_KEY = 'layers';
const PARAM_PREFIX = 'p.';
const INTEGER = /^-?\d+$/;

/** 有効なレイヤーを、クエリ文字列（先頭の ? なし）にする。ローカルのレイヤー（差分）は、元のデータが URL にないため含めない。 */
export function encodeLayers(active, defs) {
  const params = new URLSearchParams();
  const kept = active.filter((l) => defs.find((d) => d.id === l.id && !d.local));
  if (kept.length === 0) {
    return '';
  }
  params.set(LAYERS_KEY, kept.map((l) => l.id).join(','));
  for (const l of kept) {
    for (const [name, value] of Object.entries(l.params ?? {})) {
      params.set(`${PARAM_PREFIX}${l.id}.${name}`, String(value));
    }
  }
  return params.toString();
}

/**
 * クエリ文字列から、復元するレイヤー（{ id, params }）を取り出す。
 * 未知のレイヤー・ローカルのレイヤー・重複・定義にない引数・整数でない引数の値は、捨てる（URL は利用者が書き換えられるため）。
 */
export function decodeLayers(search, defs) {
  const query = new URLSearchParams(search);
  const ids = (query.get(LAYERS_KEY) ?? '').split(',');
  const result = [];
  for (const id of ids) {
    const def = defs.find((d) => d.id === id && !d.local);
    if (!def || result.some((r) => r.id === id)) {
      continue;
    }
    const params = {};
    for (const p of def.parameters ?? []) {
      const value = query.get(`${PARAM_PREFIX}${id}.${p.name}`);
      if (value !== null && INTEGER.test(value)) {
        params[p.name] = value;
      }
    }
    result.push({ id, params });
  }
  return result;
}

/** 現在の URL の search を、レイヤーの組み合わせで置き換えた search（空でなければ先頭に ?）。ほかのクエリは残す。 */
export function replaceLayersInSearch(search, encoded) {
  const query = new URLSearchParams(search);
  for (const key of [...query.keys()]) {
    if (key === LAYERS_KEY || key.startsWith(PARAM_PREFIX)) {
      query.delete(key);
    }
  }
  const rest = query.toString();
  const merged = [rest, encoded].filter((s) => s !== '').join('&');
  return merged === '' ? '' : `?${merged}`;
}
