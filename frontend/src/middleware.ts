import createMiddleware from "next-intl/middleware";
import type { NextRequest } from "next/server";
import { LEGACY_COOKIE_NAMES, clearLegacyCookies } from "./lib/auth/cookies";
import { routing } from "./i18n/routing";

const intlMiddleware = createMiddleware(routing);

/**
 * P16/AC-7: sayfa isteklerinde eski `kirala.at/rt/id` çerezleri görülürse
 * silinir. Oturum yalnız opak `kirala.sid` ile kurulur; sessiz downgrade yok,
 * kullanıcı bir kez yeniden giriş yapar (D-P16-6).
 */
export default function middleware(request: NextRequest) {
  const response = intlMiddleware(request);

  if (LEGACY_COOKIE_NAMES.some((name) => request.cookies.has(name))) {
    clearLegacyCookies(response);
  }

  return response;
}

export const config = {
  matcher: ["/((?!api|_next|_vercel|.*\\..*).*)"],
};
