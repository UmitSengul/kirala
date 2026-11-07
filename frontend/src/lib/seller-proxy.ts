import { NextResponse, type NextRequest } from "next/server";
import { appOrigin } from "./auth/config";
import {
  LEGACY_COOKIE_NAMES,
  SID_COOKIE,
  clearLegacyCookies,
  clearSessionCookie,
} from "./auth/cookies";
import { problemResponse } from "./auth/problem";
import {
  SessionStoreUnavailable,
  deleteSession,
  readSession,
} from "./auth/session-store";

/**
 * P20-A (D-P25-8): satıcı BFF'i. Booking proxy'sinden ayrıdır: RSC refresh yapmaz; upstream 401 →
 * oturum çerezi temizlenir ve 401 döner. Upstream gövdesi (`code`/`errors` dahil) aynen iletilir.
 * P20-C (D-P27-7): `target: "settlement"` ile hakediş uçlarına gider; `Idempotency-Key` aynen aktarılır.
 */
type SellerProxyOptions = {
  method: "GET" | "POST" | "PUT" | "DELETE";
  path: string;
  body?: string | null;
  target?: "catalog" | "settlement";
};

const REQUEST_TIMEOUT_MS = 15_000;

const catalogBaseUrl = (
  process.env.CATALOG_API_URL ??
  process.env.NEXT_PUBLIC_API_URL ??
  "http://localhost:5080"
).replace(/\/+$/, "");

const settlementBaseUrl = (
  process.env.SETTLEMENT_API_URL ??
  process.env.NEXT_PUBLIC_API_URL ??
  "http://localhost:5087"
).replace(/\/+$/, "");

/** D-P25-8: durum değiştiren isteklerde mevcut `Origin` kontrolü (proxy deseniyle aynı). */
function hasValidOrigin(request: NextRequest): boolean {
  return request.headers.get("origin") === appOrigin;
}

function forwardHeaders(request: NextRequest, accessToken: string): Headers {
  const headers = new Headers();
  headers.set("Authorization", `Bearer ${accessToken}`);

  const market =
    request.headers.get("x-market") ??
    request.cookies.get("market")?.value?.toUpperCase();
  if (market) {
    headers.set("X-Market", market);
  }

  const contentType = request.headers.get("content-type");
  if (contentType) {
    headers.set("Content-Type", contentType);
  }

  // D-P27-4: anahtar istemcide üretilir; BFF yalnız iletir (yeniden üretmez).
  const idempotencyKey = request.headers.get("idempotency-key");
  if (idempotencyKey) {
    headers.set("Idempotency-Key", idempotencyKey);
  }

  headers.set(
    "Accept-Language",
    request.headers.get("accept-language") ?? "en",
  );

  return headers;
}

async function relay(upstream: Response): Promise<NextResponse> {
  const body = await upstream.arrayBuffer();
  const headers = new Headers();
  const contentType = upstream.headers.get("content-type");

  if (contentType) {
    headers.set("Content-Type", contentType);
  }

  headers.set("Cache-Control", "no-store");

  return new NextResponse(body.byteLength > 0 ? body : null, {
    status: upstream.status,
    headers,
  });
}

/** 401 her zaman çerezleri temizler; token'sız geçiş yok. */
function unauthenticated(): NextResponse {
  const response = problemResponse(401, "auth.unauthenticated");
  clearSessionCookie(response);
  clearLegacyCookies(response);
  return response;
}

/**
 * `sid` yoksa 401; Redis'te oturum yoksa 401 (çerez temizlenir). Catalog'a Bearer + `X-Market`
 * ile gidilir. Catalog 401 → çerez temizle + 401. Diğer Catalog yanıtları aynen döner.
 */
export async function proxySeller(
  request: NextRequest,
  options: SellerProxyOptions,
): Promise<NextResponse> {
  if (options.method !== "GET" && !hasValidOrigin(request)) {
    return problemResponse(403, "auth.csrf");
  }

  const sid = request.cookies.get(SID_COOKIE)?.value;
  const hasLegacy = LEGACY_COOKIE_NAMES.some((name) => request.cookies.has(name));

  if (!sid) {
    const response = problemResponse(401, "auth.unauthenticated");

    if (hasLegacy) {
      clearLegacyCookies(response);
    }

    return response;
  }

  try {
    const session = await readSession(sid);

    if (!session) {
      return unauthenticated();
    }

    let upstream: Response;
    const baseUrl =
      options.target === "settlement" ? settlementBaseUrl : catalogBaseUrl;

    try {
      upstream = await fetch(`${baseUrl}${options.path}`, {
        method: options.method,
        headers: forwardHeaders(request, session.at),
        body:
          options.method !== "GET" &&
          options.body !== null &&
          options.body !== undefined
            ? options.body
            : undefined,
        cache: "no-store",
        redirect: "manual",
        signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS),
      });
    } catch {
      return problemResponse(
        502,
        options.target === "settlement"
          ? "settlement.unavailable"
          : "catalog.unavailable",
      );
    }

    if (upstream.status === 401) {
      try {
        await deleteSession(sid);
      } catch {
        // Redis hatası 401 kararını değiştirmez; çerez yine temizlenir.
      }

      return unauthenticated();
    }

    const response = await relay(upstream);

    if (hasLegacy) {
      clearLegacyCookies(response);
    }

    return response;
  } catch (error) {
    if (error instanceof SessionStoreUnavailable) {
      // D-P25-8: sessiz token'sız geçiş yok.
      return problemResponse(503, "auth.unavailable");
    }

    throw error;
  }
}
