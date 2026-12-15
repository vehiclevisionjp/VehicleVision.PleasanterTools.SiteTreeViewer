// WebAuthn の JSON（Base64URL）と ArrayBuffer の変換。ログイン画面とアカウント画面が使う。
const b64uToBytes = (text) => {
  const base64 = text.replace(/-/g, '+').replace(/_/g, '/');
  const padded = base64 + '='.repeat((4 - (base64.length % 4)) % 4);
  return Uint8Array.from(atob(padded), (c) => c.charCodeAt(0));
};
const bytesToB64u = (buffer) => {
  let binary = '';
  for (const byte of new Uint8Array(buffer)) {
    binary += String.fromCharCode(byte);
  }
  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
};

export const passkeysSupported = () => typeof window.PublicKeyCredential !== 'undefined' && !!navigator.credentials;

/** サーバのオプション（JSON）で認証する。返すのは、サーバへ送る credential（JSON）。 */
export async function getAssertion(options) {
  const publicKey = {
    ...options,
    challenge: b64uToBytes(options.challenge),
    allowCredentials: (options.allowCredentials || []).map((c) => ({ ...c, id: b64uToBytes(c.id) })),
  };
  const credential = await navigator.credentials.get({ publicKey });
  return {
    id: credential.id,
    rawId: bytesToB64u(credential.rawId),
    type: credential.type,
    response: {
      authenticatorData: bytesToB64u(credential.response.authenticatorData),
      clientDataJSON: bytesToB64u(credential.response.clientDataJSON),
      signature: bytesToB64u(credential.response.signature),
      userHandle: credential.response.userHandle ? bytesToB64u(credential.response.userHandle) : null,
    },
    extensions: credential.getClientExtensionResults(),
  };
}

/** サーバのオプション（JSON）でパスキーを作る。 */
export async function createCredential(options) {
  const publicKey = {
    ...options,
    challenge: b64uToBytes(options.challenge),
    user: { ...options.user, id: b64uToBytes(options.user.id) },
    excludeCredentials: (options.excludeCredentials || []).map((c) => ({ ...c, id: b64uToBytes(c.id) })),
  };
  const credential = await navigator.credentials.create({ publicKey });
  return {
    id: credential.id,
    rawId: bytesToB64u(credential.rawId),
    type: credential.type,
    response: {
      attestationObject: bytesToB64u(credential.response.attestationObject),
      clientDataJSON: bytesToB64u(credential.response.clientDataJSON),
      transports: credential.response.getTransports ? credential.response.getTransports() : [],
    },
    extensions: credential.getClientExtensionResults(),
  };
}
