// 書き込みの共通の経路（Issue #33）の呼び出し側の足場。DOM には触れない。画面（#34 以降）が、これを使って
// 「状態の確認 → プレビュー → 確認（指紋を返す）→ 実行」を行う。経路は書き込みが有効なときだけ在る（無効なら 404）。
// API キー・クッキーは、サーバー側だけが持つ。ここには出てこない。

const JSON_HEADERS = { Accept: 'application/json', 'Content-Type': 'application/json' };

/** 書き込みの状態。経路が無い（404）なら、無効として扱う。 */
export async function getWriteStatus(fetchFn, base = 'api/write') {
  const response = await fetchFn(`${base}/status`, { headers: { Accept: 'application/json' } });
  if (response.status === 404) {
    return { enabled: false, available: false, operations: [] };
  }
  if (!response.ok) {
    return { enabled: true, available: false, operations: [], message: await readError(response) };
  }
  return response.json();
}

/** プレビュー。成功なら { ok: true, plan }（plan.digest が確認の指紋）、失敗なら { ok: false, status, message }。 */
export async function previewWrite(fetchFn, operation, request, base = 'api/write') {
  const response = await fetchFn(`${base}/${encodeURIComponent(operation)}/preview`, {
    method: 'POST', headers: JSON_HEADERS, body: JSON.stringify({ request }),
  });
  return response.ok ? { ok: true, plan: await response.json() } : { ok: false, status: response.status, message: await readError(response) };
}

/** 実行。確認の指紋（プレビューの digest）を必ず返す。 */
export async function executeWrite(fetchFn, operation, request, digest, base = 'api/write') {
  const response = await fetchFn(`${base}/${encodeURIComponent(operation)}/execute`, {
    method: 'POST', headers: JSON_HEADERS, body: JSON.stringify({ request, digest }),
  });
  if (response.ok) {
    return { ok: true, message: (await response.json()).message };
  }
  // 409 は、状態が変わった（または確認されていない）。プレビューからやり直す
  return { ok: false, status: response.status, retryPreview: response.status === 409, message: await readError(response) };
}

/** プレビューの 1 行の文言（変更前 → 変更後）。 */
export function describeChange(change) {
  return `${change.target}: ${change.field} ${change.before ?? '（なし）'} → ${change.after ?? '（なし）'}`;
}

async function readError(response) {
  try {
    const body = await response.json();
    return body.error ?? body.message ?? `エラー（${response.status}）`;
  } catch {
    return `エラー（${response.status}）`;
  }
}
