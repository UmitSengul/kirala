import { NextResponse, type NextRequest } from "next/server";
import { appOrigin } from "@/lib/auth/config";
import {
  NONCE_COOKIE,
  STATE_COOKIE,
  VERIFIER_COOKIE,
  clearTempCookies,
  setAuthCookies,
} from "@/lib/auth/cookies";
import { exchangeCode, verifyIdToken } from "@/lib/auth/oidc";
import { problemResponse } from "@/lib/auth/problem";
import { sanitizeReturnTo } from "@/lib/auth/return-to";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";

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

/** AC-11/AC-12: state → kod → token → ID token doğrulama → oturum çerezi. */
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

  try {
    const tokens = await exchangeCode(code, verifier);
    await verifyIdToken(tokens.id_token, nonce);

    const response = NextResponse.redirect(new URL(returnTo, appOrigin), 302);
    clearTempCookies(response);
    setAuthCookies(response, tokens);
    return response;
  } catch {
    const response = problemResponse(401, "auth.login_failed");
    clearTempCookies(response);
    return response;
  }
}
