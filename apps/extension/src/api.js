/**
 * The extension's only route to the Core API.
 *
 * Every call goes through here so that the base URL, authentication and error
 * handling have exactly one definition. A failure is thrown as a code and its values,
 * never as a sentence: the popup words it, in the language it is showing.
 *
 * The extension signs in with a password and holds a bearer token. The token is signed
 * by the API, so it cannot be written by hand.
 *
 * The token is kept in chrome.storage.local, which is readable by this extension
 * only -- not by any page it runs on. The password is never stored.
 */

const DEFAULT_BASE_URL = 'http://127.0.0.1:8081';

export async function getSettings() {
  const stored = await chrome.storage.local.get([
    'baseUrl', 'userIdentifier', 'collectionId', 'accessToken', 'tokenExpiresAt',
  ]);
  return {
    baseUrl: stored.baseUrl || DEFAULT_BASE_URL,
    userIdentifier: stored.userIdentifier || '',
    collectionId: stored.collectionId || '',
    accessToken: stored.accessToken || '',
    tokenExpiresAt: stored.tokenExpiresAt || 0,
  };
}

/** True when a token is present and has not expired. */
export async function isSignedIn() {
  const { accessToken, tokenExpiresAt } = await getSettings();
  return Boolean(accessToken) && Date.now() < tokenExpiresAt;
}

/**
 * Exchanges an identifier and password for a token.
 *
 * The password is used for this one request and then dropped. Storing it so the
 * extension could re-authenticate silently would put a reusable credential in
 * extension storage, which is a worse trade than asking the user to sign in again
 * when the token expires.
 */
export async function signIn(identifier, password, register = false) {
  const { baseUrl } = await getSettings();
  const path = register ? '/api/v1/auth/register' : '/api/v1/auth/login';

  let response;
  try {
    response = await fetch(`${baseUrl}${path}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ identifier, password }),
    });
  } catch (cause) {
    throw new VoxError('client.unreachable', { baseUrl }, cause);
  }

  if (!response.ok) throw await failureFrom(response);

  const token = await response.json();
  await chrome.storage.local.set({
    accessToken: token.accessToken,
    userIdentifier: token.identifier,
    // Expire a minute early, so a request is not sent with a token that dies in
    // flight and comes back as a confusing 401 mid-save.
    tokenExpiresAt: Date.now() + (token.expiresInSeconds - 60) * 1000,
  });

  return token.identifier;
}

export async function signOut() {
  await chrome.storage.local.remove(['accessToken', 'tokenExpiresAt']);
}

/** The API's error body as a VoxError: its stable code, and what the message needs. */
async function failureFrom(response) {
  let body = {};
  try {
    body = (await response.json()) ?? {};
  } catch { /* a non-JSON error body is not worth a second failure */ }

  return new VoxError(body.code, {
    title: body.title,
    status: response.status,
    // The sign-in throttle puts the wait in the body; the per-address limit only in
    // the header.
    seconds: body.retryAfterSeconds ?? (Number(response.headers.get('Retry-After')) || 60),
    violations: body.errors?.length ?? 0,
  });
}

export async function saveSettings(settings) {
  await chrome.storage.local.set(settings);
}

async function request(path, options = {}) {
  const { baseUrl, accessToken, tokenExpiresAt } = await getSettings();

  // Health is deliberately exempt. It needs no identity on the server, and
  // requiring one here meant a user who had not signed in yet saw the API
  // reported as unreachable -- sending them to look at the wrong problem.
  if (!options.anonymous) {
    if (!accessToken) {
      throw new VoxError('client.not_signed_in');
    }

    if (Date.now() >= tokenExpiresAt) {
      await signOut();
      throw new VoxError('client.session_expired');
    }
  }

  let response;
  try {
    response = await fetch(`${baseUrl}${path}`, {
      ...options,
      headers: {
        'Content-Type': 'application/json',
        ...(accessToken && !options.anonymous
          ? { Authorization: `Bearer ${accessToken}` }
          : {}),
        ...(options.headers || {}),
      },
    });
  } catch (cause) {
    // fetch rejects identically for "server down", "wrong port" and "blocked by
    // CORS", so the message asks about the stack and the address rather than guessing.
    throw new VoxError('client.unreachable', { baseUrl }, cause);
  }

  if (!response.ok) throw await failureFrom(response);

  return response.json();
}

/**
 * `code` is the API's error code, or a `client.*` dictionary key for a failure the
 * extension noticed itself. `values` fill the message.
 */
export class VoxError extends Error {
  constructor(code, values = {}, cause) {
    super(code ?? `HTTP ${values.status}`);
    this.code = code;
    this.values = values;
    this.cause = cause;
  }
}

export const api = {
  health: () => request('/health', { anonymous: true }),

  listCollections: () => request('/api/v1/collections'),

  createCollection: (titleEn, titleRo) =>
    request('/api/v1/collections', {
      method: 'POST',
      body: JSON.stringify({ titleEn, titleRo: titleRo || null, description: null }),
    }),

  extract: (capture, language, limit, minScore) =>
    request('/api/v1/extract', {
      method: 'POST',
      body: JSON.stringify({
        html: capture.html,
        url: capture.url,
        language: language || null,
        isSelection: capture.isSelection,
        limit,
        minScore,
      }),
    }),

  saveTerms: (collectionId, payload) =>
    request(`/api/v1/collections/${encodeURIComponent(collectionId)}/terms`, {
      method: 'POST',
      body: JSON.stringify(payload),
    }),
};
