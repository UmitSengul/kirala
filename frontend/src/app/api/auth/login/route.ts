import { NextResponse, type NextRequest } from "next/server";
import { setTempCookie, NONCE_COOKIE, STATE_COOKIE, VERIFIER_COOKIE } from "@/lib/auth/cookies";
import { buildAuthorizeUrl, randomToken } from "@/lib/auth/oidc";
import { sanitizeReturnTo } from "@/lib/auth/return-to";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";

/**
 * AC-10: OIDC Authorization Code + PKCE başlangıcı.
 * `state` rastgele değer + base64url(returnTo) taşır; callback state'i birebir
 * karşılaştırıp returnTo'yu buradan okur. state/nonce/verifier httpOnly ve
 * 600 saniyelik çerezlerdedir.
 */
export async function GET(request: NextRequest): Promise<NextResponse> {
  const returnTo = sanitizeReturnTo(request.nextUrl.searchParams.get("returnTo"));
  const state = `${randomToken()}.${Buffer.from(returnTo, "utf8").toString("base64url")}`;
  const nonce = randomToken();
  const verifier = randomToken(48);

  const response = NextResponse.redirect(
    buildAuthorizeUrl(state, nonce, verifier),
    302,
  );

  setTempCookie(response, STATE_COOKIE, state);
  setTempCookie(response, NONCE_COOKIE, nonce);
  setTempCookie(response, VERIFIER_COOKIE, verifier);

  return response;
}
