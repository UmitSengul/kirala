import { NextResponse, type NextRequest } from "next/server";
import { appBasePath, appOrigin, authConfig } from "@/lib/auth/config";
import {
  SID_COOKIE,
  clearLegacyCookies,
  clearSessionCookie,
} from "@/lib/auth/cookies";
import { problemResponse } from "@/lib/auth/problem";
import {
  SessionStoreUnavailable,
  deleteSession,
  readSession,
} from "@/lib/auth/session-store";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";

/**
 * AC-15 + P16/AC-5: `sid` → oturumu oku (id_token_hint) → oturumu sil →
 * çerezleri temizle → Keycloak `end_session_endpoint`'e 302. `id_token_hint`
 * yoksa doğrudan `${AUTH_URL}/` döner. Redis hatasında fail-closed 503.
 */
export async function POST(request: NextRequest): Promise<NextResponse> {
  const sid = request.cookies.get(SID_COOKIE)?.value;
  let idToken: string | undefined;

  try {
    if (sid) {
      const record = await readSession(sid);
      idToken = record?.id;
      await deleteSession(sid);
    }
  } catch (error) {
    if (error instanceof SessionStoreUnavailable) {
      // AC-6: oturum silinemediyse "çıkıldı" demek yok.
      return problemResponse(503, "auth.unavailable");
    }

    throw error;
  }

  let response: NextResponse;

  if (idToken) {
    const url = new URL(authConfig.endSessionUrl);
    url.searchParams.set("client_id", authConfig.clientId);
    url.searchParams.set("id_token_hint", idToken);
    url.searchParams.set("post_logout_redirect_uri", `${authConfig.appUrl}/`);
    response = NextResponse.redirect(url, 302);
  } else {
    response = NextResponse.redirect(new URL(`${appBasePath}/`, appOrigin), 302);
  }

  clearSessionCookie(response);
  clearLegacyCookies(response);
  return response;
}
