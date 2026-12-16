// スナップショット（Issue #10）の読み込みと検査。DOM にも通信にも触れない純粋な関数。
// スナップショットは、書き出しの一覧の JSON（schema: sitetreeviewer.sites）の「すべてのサイト」である。形式は _documents/書き出しの形式.md と _documents/スナップショットと差分.md。
// 読み込むファイルは信頼しない。大きさ・JSON・スキーマ・版・各項目の型と長さを検査し、項目を明示して写し直す（知らない項目は捨てる）。

import { SCHEMA, buildJson, stringifyJson } from './export-list.mjs';

/** 読み込める最大のバイト数。 */
export const MAX_BYTES = 20 * 1024 * 1024;
export const MAX_SITES = 100_000;
export const MAX_PERMISSIONS_PER_SITE = 5_000;
export const MAX_PATH_DEPTH = 1_000;
export const MAX_TEXT = 2_000;
/** 読み込める版（版 1 には tenantId が無い）。 */
export const SUPPORTED_VERSIONS = [1, 2];

// trash / parentTrash / holderTrash は、親・承継元がゴミ箱にある（missing / parentMissing / unknown は、見つからない）
const STATES = ['own', 'inherited', 'trash', 'missing'];
const RELATIONS = ['top', 'parentTrash', 'parentMissing', 'cut', 'kept', 'elsewhere', 'holderTrash', 'unknown'];
const PRINCIPALS = ['all', 'dept', 'group', 'user'];
const STATUSES = ['active', 'disabled', 'unknown'];
/** 権限種別のビット（Core の PermissionBits と同じ）。 */
export const PERMISSION_BITS = [
  { key: 'Read', bit: 1n },
  { key: 'Create', bit: 2n },
  { key: 'Update', bit: 4n },
  { key: 'Delete', bit: 8n },
  { key: 'SendMail', bit: 16n },
  { key: 'Export', bit: 32n },
  { key: 'Import', bit: 64n },
  { key: 'ManageSite', bit: 128n },
  { key: 'ManagePermission', bit: 256n },
];
const PERMISSION_KEYS = new Set(PERMISSION_BITS.map((p) => p.key));

class SnapshotError extends Error {}

const fail = (message) => {
  throw new SnapshotError(message);
};

const isObject = (v) => v !== null && typeof v === 'object' && !Array.isArray(v);

function text(value, label, { nullable = false } = {}) {
  if (value == null && nullable) {
    return null;
  }
  if (typeof value !== 'string') {
    return fail(`${label}が文字列ではない`);
  }
  if (value.length > MAX_TEXT) {
    return fail(`${label}が長すぎる（${MAX_TEXT} 文字まで）`);
  }
  return value;
}

function integer(value, label) {
  if (!Number.isSafeInteger(value)) {
    return fail(`${label}が整数ではない`);
  }
  return value;
}

function oneOf(value, list, label) {
  if (!list.includes(value)) {
    return fail(`${label}が未知の値である`);
  }
  return value;
}

function normalizePermission(raw, where) {
  if (!isObject(raw)) {
    return fail(`${where}の権限の行がオブジェクトではない`);
  }
  const names = raw.permissions;
  if (!Array.isArray(names) || names.length > PERMISSION_BITS.length || names.some((n) => !PERMISSION_KEYS.has(n))) {
    return fail(`${where}の権限の種類が不正である`);
  }
  return {
    principalType: oneOf(raw.principalType, PRINCIPALS, `${where}の権限の相手の種類`),
    principalId: integer(raw.principalId, `${where}の相手 ID`),
    principalName: text(raw.principalName, `${where}の相手の名前`),
    loginId: text(raw.loginId, `${where}のログイン ID`, { nullable: true }),
    status: oneOf(raw.status, STATUSES, `${where}の相手の状態`),
    permissionType: integer(raw.permissionType, `${where}の権限種別値`),
    permissions: [...names],
    pattern: text(raw.pattern, `${where}の権限パターン`, { nullable: true }),
  };
}

function normalizeSite(raw, index) {
  const where = `サイト（${index + 1} 件目）`;
  if (!isObject(raw)) {
    return fail(`${where}がオブジェクトではない`);
  }
  const inheritance = raw.inheritance;
  if (!isObject(inheritance)) {
    return fail(`${where}の承継の情報が無い`);
  }
  if (!Array.isArray(raw.path) || raw.path.length > MAX_PATH_DEPTH) {
    return fail(`${where}のパスが不正である`);
  }
  if (!Array.isArray(raw.permissions) || raw.permissions.length > MAX_PERMISSIONS_PER_SITE) {
    return fail(`${where}の権限の行が不正である`);
  }
  const siteId = integer(raw.siteId, `${where}のサイト ID`);
  return {
    siteId,
    title: text(raw.title, `${where}のサイト名`),
    siteType: text(raw.siteType, `${where}の種別`),
    path: raw.path.map((p, i) => text(p, `${where}のパスの ${i + 1} 番目`)),
    depth: integer(raw.depth, `${where}の階層`),
    parentSiteId: integer(raw.parentSiteId, `${where}の親サイト ID`),
    parentTitle: text(raw.parentTitle, `${where}の親のサイト名`, { nullable: true }),
    parentRelation: oneOf(raw.parentRelation, RELATIONS, `${where}の親との関係`),
    inheritance: {
      state: oneOf(inheritance.state, STATES, `${where}の承継状態`),
      fromSiteId: integer(inheritance.fromSiteId, `${where}の承継元サイト ID`),
      fromTitle: text(inheritance.fromTitle, `${where}の承継元のサイト名`, { nullable: true }),
    },
    permissions: raw.permissions.map((p) => normalizePermission(p, `サイト ${siteId}`)),
  };
}

/**
 * 解析済みの JSON を、検査して、項目を明示して写し直す。
 * @returns {{schema:{name:string,version:number},exportedAt:string,tenantId:number|null,scope:{kind:string,label:string},sites:object[]}}
 * @throws {SnapshotError} 形式が不正なとき（message は利用者に出せる固定の文言と数値だけ）
 */
export function normalizeSnapshot(raw) {
  if (!isObject(raw)) {
    return fail('JSON のトップがオブジェクトではない');
  }
  const schema = raw.schema;
  if (!isObject(schema) || schema.name !== SCHEMA.name) {
    return fail(`スナップショットではない（schema.name が ${SCHEMA.name} ではない）`);
  }
  if (!Number.isInteger(schema.version) || !SUPPORTED_VERSIONS.includes(schema.version)) {
    return fail(
      Number.isInteger(schema.version) && schema.version > SCHEMA.version
        ? `新しい版（${schema.version}）で作られたファイルである。このアプリを更新してから読み込むこと`
        : '読み込めない版である');
  }
  if (!isObject(raw.scope) || raw.scope.kind !== 'all') {
    return fail('「すべてのサイト」の書き出しだけを読み込める（範囲が全体ではない）');
  }
  if (!Array.isArray(raw.sites)) {
    return fail('sites が配列ではない');
  }
  if (raw.sites.length > MAX_SITES) {
    return fail(`サイトが多すぎる（${MAX_SITES} 件まで）`);
  }
  const sites = raw.sites.map(normalizeSite);
  const seen = new Set();
  for (const s of sites) {
    if (seen.has(s.siteId)) {
      return fail(`サイト ID ${s.siteId} が重複している`);
    }
    seen.add(s.siteId);
  }
  return {
    schema: { name: schema.name, version: schema.version },
    exportedAt: text(raw.exportedAt, 'exportedAt'),
    tenantId: schema.version >= 2 && raw.tenantId != null ? integer(raw.tenantId, 'tenantId') : null,
    scope: { kind: 'all', label: text(raw.scope.label, 'scope.label') },
    sites,
  };
}

/**
 * ファイルの文字列から、スナップショットを読む。サイズ・JSON・スキーマ・版を検査する。
 * @param {string} body ファイルの内容
 * @returns {{ok:true,snapshot:object}|{ok:false,error:string}}
 */
export function parseSnapshot(body) {
  if (typeof body !== 'string' || body.length === 0) {
    return { ok: false, error: 'ファイルが空である' };
  }
  // 文字数の上限（UTF-8 では 1 文字が最大 4 バイトなので、バイトの検査は呼び出し側が file.size で先に行う）
  if (body.length > MAX_BYTES) {
    return { ok: false, error: `ファイルが大きすぎる（${Math.floor(MAX_BYTES / 1024 / 1024)} MB まで）` };
  }
  let raw;
  try {
    raw = JSON.parse(body.charCodeAt(0) === 0xfeff ? body.slice(1) : body);
  } catch {
    return { ok: false, error: 'JSON として読めない' };
  }
  try {
    return { ok: true, snapshot: normalizeSnapshot(raw) };
  } catch (error) {
    if (error instanceof SnapshotError) {
      return { ok: false, error: error.message };
    }
    throw error;
  }
}

/** ファイルの大きさを、読む前に検査する。 */
export function checkFileSize(size) {
  if (!Number.isFinite(size) || size <= 0) {
    return 'ファイルが空である';
  }
  return size > MAX_BYTES ? `ファイルが大きすぎる（${Math.floor(MAX_BYTES / 1024 / 1024)} MB まで）` : null;
}

/**
 * 現在の状態（GET /api/export/sites の本文）を、スナップショットの JSON の文書にする。
 * 一覧の書き出し（範囲はすべてのサイト）と同じ形式である。項目は buildJson が明示して写す（認証情報・接続文字列などは含まない）。
 */
export function buildSnapshotDocument(data, tenantId, exportedAt) {
  return buildJson(data, null, { kind: 'all', label: 'すべてのサイト', rootSiteId: null }, exportedAt, tenantId);
}

export const stringifySnapshot = stringifyJson;

/** 現在の状態を、読み込んだファイルと同じ形のスナップショットにする（通信した結果なので、大きさの検査はしない）。 */
export function snapshotFromCurrent(data, tenantId, exportedAt) {
  return normalizeSnapshot(buildSnapshotDocument(data, tenantId, exportedAt));
}

/**
 * 2 つのスナップショットのテナントを照らす。
 * 'same'（同じ）・'different'（違う）・'unknown'（どちらかが不明。版 1 のファイル、またはテナントを絞っていない）。
 */
export function compareTenants(a, b) {
  if (a == null || b == null) {
    return 'unknown';
  }
  return a === b ? 'same' : 'different';
}
