import { NextResponse, type NextRequest } from "next/server";
import { appBasePath, appOrigin } from "@/lib/auth/config";
import {
  LEGACY_COOKIE_NAMES,
  NONCE_COOKIE,
  STATE_COOKIE,
  VERIFIER_COOKIE,
  clearLegacyCookies,
  clearTempCookies,
  setSessionCookie,
  tokenMaxAge,
  type AuthTokens,
} from "@/lib/auth/cookies";
import { exchangeCode, verifyIdToken } from "@/lib/auth/oidc";
import { problemResponse } from "@/lib/auth/problem";
import { sanitizeReturnTo } from "@/lib/auth/return-to";
import {
  SessionStoreUnavailable,
  newSessionId,
  writeSession,
  type SessionRecord,
} from "@/lib/auth/session-store";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";

const DEFAULT_ACCESS_LIFESPAN_SECONDS = 300;

/** state cookie'sinin `<rastgele>.<base64url(returnTo)>` biçiminden yolu çıkarır. */
function returnToFromState(state: string): string {
  const separator = state.indexOf(".");

  if (separator < 0) {
    return "/";
  }

  try {
    const decoded = Buffer.from(state.slice(separator + 1), "base64url").toString(
      "utf8",
    );

    return sanitizeReturnTo(decoded);
  } catch {
    return "/";
  }
}

/** `expires_in` varsa ondan, yoksa Keycloak varsayılan access ömründen epoch ms. */
function accessExpiry(tokens: AuthTokens): number {
  const seconds =
    typeof tokens.expires_in === "number" && tokens.expires_in > 0
      ? tokens.expires_in
      : DEFAULT_ACCESS_LIFESPAN_SECONDS;

  return Date.now() + seconds * 1000;
}

/** AC-11/AC-12 + P16/AC-1: kod → token → ID token doğrulama → Redis oturumu → `sid` çerezi. */
export async function GET(request: NextRequest): Promise<NextResponse> {
  const params = request.nextUrl.searchParams;
  const state = params.get("state") ?? "";
  const stateCookie = request.cookies.get(STATE_COOKIE)?.value ?? "";

  if (!stateCookie || state !== stateCookie) {
    const response = problemResponse(400, "auth.state_mismatch");
    clearTempCookies(response);
    return response;
  }

  const returnTo = returnToFromState(stateCookie);

  if (params.has("error")) {
    const response = problemResponse(401, "auth.login_failed");
    clearTempCookies(response);
    return response;
  }

  const code = params.get("code");
  const nonce = request.cookies.get(NONCE_COOKIE)?.value;
  const verifier = request.cookies.get(VERIFIER_COOKIE)?.value;

  if (!code || !nonce || !verifier) {
    const response = problemResponse(401, "auth.login_failed");
    clearTempCookies(response);
    return response;
  }

  let tokens: AuthTokens;

  try {
    tokens = await exchangeCode(code, verifier);
    await verifyIdToken(tokens.id_token, nonce);
  } catch {
    const response = problemResponse(401, "auth.login_failed");
    clearTempCookies(response);
    return response;
  }

  // D-P16-2: her login'de yeni sid (fixation yok); token'lar Redis'e yazılır.
  const sid = newSessionId();
  const maxAge = tokenMaxAge(tokens);
  const record: SessionRecord = {
    at: tokens.access_token,
    rt: tokens.refresh_token ?? "",
    id: tokens.id_token,
    atExp: accessExpiry(tokens),
    createdAt: Date.now(),
  };

  try {
    await writeSession(sid, record, maxAge);
  } catch (error) {
    if (error instanceof SessionStoreUnavailable) {
      // AC-6: depo yokken sessizce oturumsuz devam etmek yok.
      const response = problemResponse(503, "auth.unavailable");
      clearTempCookies(response);
      return response;
    }

    throw error;
  }

  const response = NextResponse.redirect(new URL(`${appBasePath}${returnTo}`, appOrigin), 302);
  clearTempCookies(response);
  setSessionCookie(response, sid, maxAge);

  // AC-7/D-P16-6: eski token çerezleri yalnız istekte varsa temizlenir.
  if (LEGACY_COOKIE_NAMES.some((name) => request.cookies.has(name))) {
    clearLegacyCookies(response);
  }

  return response;
}
