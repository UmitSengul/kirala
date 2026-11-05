import {
  createHash,
  createPublicKey,
  randomBytes,
  verify as verifySignature,
  type JsonWebKey as NodeJsonWebKey,
} from "node:crypto";
import { authConfig, callbackUrl } from "./config";
import type { AuthTokens } from "./cookies";

type Jwk = {
  kid?: string;
  kty?: string;
  alg?: string;
  use?: string;
  n?: string;
  e?: string;
};

type JwtHeader = { alg?: string; kid?: string };
type IdTokenClaims = Record<string, unknown> & {
  iss?: unknown;
  aud?: unknown;
  nonce?: unknown;
  exp?: unknown;
};

const JWKS_TTL_MS = 5 * 60_000;
const REQUEST_TIMEOUT_MS = 10_000;

let jwksCache: { keys: Jwk[]; fetchedAt: number } | undefined;

/** Kriptografik rastgele değer (state/nonce/verifier). */
export function randomToken(bytes = 32): string {
  return randomBytes(bytes).toString("base64url");
}

/** PKCE S256: base64url(sha256(verifier)). */
export function codeChallenge(verifier: string): string {
  return createHash("sha256").update(verifier).digest("base64url");
}

/** AC-10: Keycloak authorize adresi (PKCE + state + nonce). */
export function buildAuthorizeUrl(state: string, nonce: string, verifier: string): string {
  const url = new URL(authConfig.authorizeUrl);
  url.searchParams.set("client_id", authConfig.clientId);
  url.searchParams.set("redirect_uri", callbackUrl);
  url.searchParams.set("response_type", "code");
  url.searchParams.set("scope", authConfig.scope);
  url.searchParams.set("state", state);
  url.searchParams.set("nonce", nonce);
  url.searchParams.set("code_challenge", codeChallenge(verifier));
  url.searchParams.set("code_challenge_method", "S256");
  return url.toString();
}

async function tokenRequest(form: Record<string, string>): Promise<Record<string, unknown>> {
  const response = await fetch(authConfig.tokenUrl, {
    method: "POST",
    headers: {
      "Content-Type": "application/x-www-form-urlencoded",
      Accept: "application/json",
    },
    body: new URLSearchParams(form),
    cache: "no-store",
    signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS),
  });

  if (!response.ok) {
    throw new Error(`token endpoint returned ${response.status}`);
  }

  return (await response.json()) as Record<string, unknown>;
}

/** AC-11: authorization code → token (PKCE verifier ile). */
export async function exchangeCode(code: string, verifier: string): Promise<AuthTokens> {
  const json = await tokenRequest({
    grant_type: "authorization_code",
    client_id: authConfig.clientId,
    redirect_uri: callbackUrl,
    code,
    code_verifier: verifier,
  });

  const tokens = json as unknown as AuthTokens;

  if (typeof tokens.access_token !== "string" || typeof tokens.id_token !== "string") {
    throw new Error("token response missing access_token/id_token");
  }

  return tokens;
}

/** AC-14: refresh_token grant (client_id public istemci). */
export async function refreshTokens(refreshToken: string): Promise<AuthTokens> {
  const json = await tokenRequest({
    grant_type: "refresh_token",
    client_id: authConfig.clientId,
    refresh_token: refreshToken,
  });

  const tokens = json as unknown as AuthTokens;

  if (typeof tokens.access_token !== "string") {
    throw new Error("refresh response missing access_token");
  }

  return tokens;
}

function decodeSegment<T>(segment: string): T {
  return JSON.parse(Buffer.from(segment, "base64url").toString("utf8")) as T;
}

async function loadJwks(force = false): Promise<Jwk[]> {
  if (!force && jwksCache && Date.now() - jwksCache.fetchedAt < JWKS_TTL_MS) {
    return jwksCache.keys;
  }

  const response = await fetch(authConfig.jwksUrl, {
    cache: "no-store",
    signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS),
  });

  if (!response.ok) {
    throw new Error(`jwks endpoint returned ${response.status}`);
  }

  const body = (await response.json()) as { keys?: Jwk[] };
  const keys = Array.isArray(body.keys) ? body.keys : [];

  if (keys.length === 0) {
    throw new Error("jwks response has no keys");
  }

  jwksCache = { keys, fetchedAt: Date.now() };
  return keys;
}

function audienceOf(claims: IdTokenClaims): string[] {
  if (typeof claims.aud === "string") {
    return [claims.aud];
  }

  return Array.isArray(claims.aud)
    ? claims.aud.filter((value): value is string => typeof value === "string")
    : [];
}

/**
 * AC-11/AC-12: ID token doğrulaması — RSA-SHA256 imza (JWKS `kid`), `iss`,
 * `aud` (client_id), `nonce` ve `exp`. Herhangi bir hata çağırana fırlar;
 * callback bunu `401 auth.login_failed` yapar.
 */
export async function verifyIdToken(idToken: string, expectedNonce: string): Promise<void> {
  const parts = idToken.split(".");

  if (parts.length !== 3) {
    throw new Error("malformed id token");
  }

  const header = decodeSegment<JwtHeader>(parts[0]);

  if (header.alg !== "RS256" || typeof header.kid !== "string") {
    throw new Error("unexpected id token header");
  }

  let keys = await loadJwks();
  let jwk = keys.find((key) => key.kid === header.kid && key.kty === "RSA");

  if (!jwk) {
    // Anahtar rotasyonu: bir kez zorla yenile.
    keys = await loadJwks(true);
    jwk = keys.find((key) => key.kid === header.kid && key.kty === "RSA");
  }

  if (!jwk) {
    throw new Error("unknown id token signing key");
  }

  const publicKey = createPublicKey({
    key: jwk as unknown as NodeJsonWebKey,
    format: "jwk",
  });

  const valid = verifySignature(
    "RSA-SHA256",
    Buffer.from(`${parts[0]}.${parts[1]}`),
    publicKey,
    Buffer.from(parts[2], "base64url"),
  );

  if (!valid) {
    throw new Error("id token signature invalid");
  }

  const claims = decodeSegment<IdTokenClaims>(parts[1]);

  if (claims.iss !== authConfig.issuer) {
    throw new Error("id token issuer mismatch");
  }

  if (!audienceOf(claims).includes(authConfig.clientId)) {
    throw new Error("id token audience mismatch");
  }

  if (claims.nonce !== expectedNonce) {
    throw new Error("id token nonce mismatch");
  }

  if (typeof claims.exp !== "number" || claims.exp * 1000 <= Date.now()) {
    throw new Error("id token expired");
  }
}
