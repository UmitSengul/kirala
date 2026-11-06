import { createHash } from "node:crypto";
import { NextResponse, type NextRequest } from "next/server";
import { appOrigin, authConfig } from "./config";
import {
  ACCESS_COOKIE,
  REFRESH_COOKIE,
  clearAuthCookies,
  setRefreshedAuthCookies,
  type AuthTokens,
} from "./cookies";
import { refreshTokens } from "./oidc";
import { problemResponse } from "./problem";

type ProxyOptions = {
  method: "GET" | "POST";
  path: string;
  body?: string | null;
};

const REQUEST_TIMEOUT_MS = 15_000;

/**
 * AC-5/D-P11-2: aynı refresh token için eşzamanlı istekler **tek** refresh
 * grant'ini paylaşır (single-flight). Anahtar token'ın SHA-256 özetidir; ham
 * token ne Map'te ne de log'da tutulur. Kayıt grant bitince `finally` ile silinir.
 */
const refreshFlights = new Map<string, Promise<AuthTokens>>();

function refreshFlightKey(refreshToken: string): string {
  return createHash("sha256").update(refreshToken).digest("hex");
}

function refreshTokensSingleFlight(refreshToken: string): Promise<AuthTokens> {
  const key = refreshFlightKey(refreshToken);
  const pending = refreshFlights.get(key);

  if (pending) {
    return pending;
  }

  const flight = refreshTokens(refreshToken);

  refreshFlights.set(key, flight);

  // Uçuşu başlatan çağrı dışındaki bekleyenler aynı promise'i await eder.
  // Hata çağırana aynen fırlar; buradaki catch yalnız unhandled rejection'ı engeller.
  void flight
    .finally(() => {
      if (refreshFlights.get(key) === flight) {
        refreshFlights.delete(key);
      }
    })
    .catch(() => undefined);

  return flight;
}

/** AC-16/D-P6-8: durum değiştiren isteklerde Origin uygulama origin'i olmalı. */
function hasValidOrigin(request: NextRequest): boolean {
  return request.headers.get("origin") === appOrigin;
}

/** AC-13: Booking'e yalnız gereken başlıklar iletilir; çerez/tarayıcı sızmaz. */
function forwardHeaders(request: NextRequest, accessToken: string): Headers {
  const headers = new Headers();
  headers.set("Authorization", `Bearer ${accessToken}`);

  const market =
    request.headers.get("x-market") ??
    request.cookies.get("market")?.value?.toUpperCase();
  if (market) {
    headers.set("X-Market", market);
  }

  const idempotencyKey = request.headers.get("idempotency-key");
  if (idempotencyKey) {
    headers.set("Idempotency-Key", idempotencyKey);
  }

  const contentType = request.headers.get("content-type");
  if (contentType) {
    headers.set("Content-Type", contentType);
  }

  headers.set(
    "Accept-Language",
    request.headers.get("accept-language") ?? "en",
  );

  return headers;
}

async function forward(
  request: NextRequest,
  options: ProxyOptions,
  accessToken: string,
): Promise<Response> {
  return fetch(`${authConfig.bookingApiUrl}${options.path}`, {
    method: options.method,
    headers: forwardHeaders(request, accessToken),
    body:
      options.method === "POST" && options.body !== null && options.body !== undefined
        ? options.body
        : undefined,
    cache: "no-store",
    redirect: "manual",
    signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS),
  });
}

/** Yanıt durumu + content-type + gövde aynen döner (AC-13). */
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

/**
 * AC-13/14/16: rezervasyon proxy'si.
 * - POST'ta Origin zorunlu ve `AUTH_URL` origin'iyle birebir eşleşmeli (403 auth.csrf).
 * - `kirala.at` yoksa 401 auth.unauthenticated.
 * - Booking 401 dönerse bir kez refresh; başarısızsa çerezler silinir + 401.
 */
export async function proxyBooking(
  request: NextRequest,
  options: ProxyOptions,
): Promise<NextResponse> {
  if (options.method === "POST" && !hasValidOrigin(request)) {
    return problemResponse(403, "auth.csrf");
  }

  const accessToken = request.cookies.get(ACCESS_COOKIE)?.value;

  if (!accessToken) {
    return problemResponse(401, "auth.unauthenticated");
  }

  let upstream: Response;

  try {
    upstream = await forward(request, options, accessToken);
  } catch {
    return problemResponse(502, "booking.unavailable");
  }

  let refreshed: AuthTokens | null = null;

  if (upstream.status === 401) {
    const refreshToken = request.cookies.get(REFRESH_COOKIE)?.value;

    if (!refreshToken) {
      // AC-14: refresh yok → upstream 401'i aynen döndür, çerezleri sil.
      const response = await relay(upstream);
      clearAuthCookies(response);
      return response;
    }

    try {
      refreshed = await refreshTokensSingleFlight(refreshToken);
    } catch {
      // AC-14: refresh başarısız → upstream 401'i aynen döndür, çerezleri sil.
      const response = await relay(upstream);
      clearAuthCookies(response);
      return response;
    }

    try {
      upstream = await forward(request, options, refreshed.access_token);
    } catch {
      return problemResponse(502, "booking.unavailable");
    }
  }

  const response = await relay(upstream);

  if (refreshed) {
    setRefreshedAuthCookies(response, refreshed);
  }

  return response;
}
