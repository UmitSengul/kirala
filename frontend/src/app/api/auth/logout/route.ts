import { NextResponse, type NextRequest } from "next/server";
import { appOrigin, authConfig } from "@/lib/auth/config";
import { ID_COOKIE, clearAuthCookies } from "@/lib/auth/cookies";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";

/**
 * AC-15: çerezleri siler; id_token varsa Keycloak `end_session_endpoint`'e
 * `id_token_hint` + `post_logout_redirect_uri` ile 302 yapar. `id_token_hint`
 * yoksa doğrudan `${AUTH_URL}/` döner.
 */
export async function POST(request: NextRequest): Promise<NextResponse> {
  const idToken = request.cookies.get(ID_COOKIE)?.value;

  let response: NextResponse;

  if (idToken) {
    const url = new URL(authConfig.endSessionUrl);
    url.searchParams.set("client_id", authConfig.clientId);
    url.searchParams.set("id_token_hint", idToken);
    url.searchParams.set("post_logout_redirect_uri", `${authConfig.appUrl}/`);
    response = NextResponse.redirect(url, 302);
  } else {
    response = NextResponse.redirect(new URL("/", appOrigin), 302);
  }

  clearAuthCookies(response);
  return response;
}
