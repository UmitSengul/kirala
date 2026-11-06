import { NextResponse, type NextRequest } from "next/server";
import { appOrigin, authConfig } from "./config";
import {
  LEGACY_COOKIE_NAMES,
  SID_COOKIE,
  clearLegacyCookies,
  clearSessionCookie,
  setSessionCookie,
  tokenMaxAge,
  type AuthTokens,
} from "./cookies";
import { refreshTokens } from "./oidc";
import { problemResponse } from "./problem";
import {
  DEFAULT_SESSION_TTL_SECONDS,
  SessionStoreUnavailable,
  acquireRefreshLock,
  deleteSession,
  readSession,
  releaseRefreshLock,
  touchSession,
  waitForNewAccessToken,
  writeSession,
  type SessionRecord,
} from "./session-store";

type ProxyOptions = {
  method: "GET" | "POST";
  path: string;
  body?: string | null;
};

const REQUEST_TIMEOUT_MS = 15_000;

/** AC-4: access token bu kadar kaldıysa (veya Booking 401 verdiyse) yenilenir. */
const ACCESS_EXPIRY_SKEW_MS = 5_000;

/** D-P16-4: `SET ... NX PX 5000`; kilit crash'te kendiliğinden düşer. */
const REFRESH_LOCK_MS = 5_000;

/** D-P16-4: kaybeden istek en çok 3 sn yeni access token bekler. */
const REFRESH_WAIT_MS = 3_000;

const DEFAULT_ACCESS_LIFESPAN_SECONDS = 300;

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

/** 401 her zaman çerezleri temizler (AC-3/AC-7); Redis'e yazmaz. */
function unauthenticated(): NextResponse {
  const response = problemResponse(401, "auth.unauthenticated");
  clearSessionCookie(response);
  clearLegacyCookies(response);
  return response;
}

async function sendUpstream(
  request: NextRequest,
  options: ProxyOptions,
  accessToken: string,
): Promise<Response> {
  try {
    return await forward(request, options, accessToken);
  } catch {
    return problemResponse(502, "booking.unavailable");
  }
}

function accessLifespanMs(tokens: AuthTokens): number {
  const seconds =
    typeof tokens.expires_in === "number" && tokens.expires_in > 0
      ? tokens.expires_in
      : DEFAULT_ACCESS_LIFESPAN_SECONDS;

  return seconds * 1000;
}

type RefreshResult = {
  record: SessionRecord;
  cookieMaxAge?: number;
};

/**
 * AC-4/D-P16-4: Redis kilidiyle tek uçuşlu refresh.
 * - Kilidi alan: oturumu yeniler, yazar, `sid` çerezini kayar.
 * - Alamayan: `waitForNewAccessToken` ile ≤3 sn bekler.
 * - Refresh grant'i başarısız: oturum silinir, `null` (çağıran 401).
 */
async function refreshSession(
  sid: string,
  stale: SessionRecord,
): Promise<RefreshResult | null> {
  const acquired = await acquireRefreshLock(sid, REFRESH_LOCK_MS);

  if (!acquired) {
    const updated = await waitForNewAccessToken(sid, stale.at, REFRESH_WAIT_MS);
    return updated ? { record: updated } : null;
  }

  try {
    // Kilit altında taze okuma: başka bir istek bizden önce yenilemiş olabilir.
    const latest = await readSession(sid);

    if (!latest) {
      return null;
    }

    if (
      latest.at !== stale.at &&
      latest.atExp > Date.now() + ACCESS_EXPIRY_SKEW_MS
    ) {
      return { record: latest };
    }

    let tokens: AuthTokens;

    try {
      tokens = await refreshTokens(latest.rt);
    } catch {
      // AC-4: refresh başarısız → oturum anında geçersiz.
      await deleteSession(sid);
      return null;
    }

    const maxAge = tokenMaxAge(tokens);
    const record: SessionRecord = {
      at: tokens.access_token,
      rt: tokens.refresh_token ?? latest.rt,
      id: tokens.id_token ?? latest.id,
      atExp: Date.now() + accessLifespanMs(tokens),
      createdAt: latest.createdAt,
    };

    await writeSession(sid, record, maxAge);
    return { record, cookieMaxAge: maxAge };
  } finally {
    // Kilit PX ile düşer; release hatası asıl sonucu maskelemesin.
    try {
      await releaseRefreshLock(sid);
    } catch {
      // yoksay: kilit en geç REFRESH_LOCK_MS içinde kendiliğinden açılır.
    }
  }
}

async function handleWithSession(
  request: NextRequest,
  options: ProxyOptions,
  sid: string,
): Promise<NextResponse> {
  const found = await readSession(sid);

  if (!found) {
    return unauthenticated();
  }

  // D-P16-3: kayan TTL; kalan süre yarısın altındaysa çerez Max-Age de tazelenir.
  const extended = await touchSession(sid, DEFAULT_SESSION_TTL_SECONDS);
  let cookieMaxAge: number | undefined = extended
    ? DEFAULT_SESSION_TTL_SECONDS
    : undefined;

  let active = found;
  let refreshedOnce = false;

  if (active.atExp <= Date.now() + ACCESS_EXPIRY_SKEW_MS) {
    const refreshed = await refreshSession(sid, active);

    if (!refreshed) {
      return unauthenticated();
    }

    active = refreshed.record;
    cookieMaxAge = refreshed.cookieMaxAge ?? cookieMaxAge;
    refreshedOnce = true;
  }

  let upstream = await sendUpstream(request, options, active.at);

  if (upstream.status === 401) {
    if (refreshedOnce) {
      // Taze token da reddedildi: ikinci grant denemesi oturumu riske atar.
      await deleteSession(sid);
      return unauthenticated();
    }

    const refreshed = await refreshSession(sid, active);

    if (!refreshed) {
      return unauthenticated();
    }

    active = refreshed.record;
    cookieMaxAge = refreshed.cookieMaxAge ?? cookieMaxAge;
    upstream = await sendUpstream(request, options, active.at);

    if (upstream.status === 401) {
      // Yeni token da reddedildi: oturum güvenilir değil, anında sil.
      await deleteSession(sid);
      return unauthenticated();
    }
  }

  const response = await relay(upstream);

  if (cookieMaxAge !== undefined) {
    setSessionCookie(response, sid, cookieMaxAge);
  }

  return response;
}

/**
 * AC-13/14/16 + P16 AC-3/4/6/7: rezervasyon proxy'si.
 * - POST'ta Origin zorunlu ve `AUTH_URL` origin'iyle birebir eşleşmeli (403 auth.csrf).
 * - `kirala.sid` yoksa 401 auth.unauthenticated; eski token çerezleri temizlenir.
 * - Oturum yoksa 401 + `sid` çerezi silinir.
 * - Access süresi yakınsa/Booking 401 dönerse Redis kilidiyle tek uçuş refresh.
 * - Redis hatası → 503 auth.unavailable (fail-closed).
 */
export async function proxyBooking(
  request: NextRequest,
  options: ProxyOptions,
): Promise<NextResponse> {
  if (options.method === "POST" && !hasValidOrigin(request)) {
    return problemResponse(403, "auth.csrf");
  }

  const sid = request.cookies.get(SID_COOKIE)?.value;
  const hasLegacy = LEGACY_COOKIE_NAMES.some((name) => request.cookies.has(name));

  if (!sid) {
    // AC-7: eski çerezlerle gelen tarayıcı oturumsuz sayılır ve çerezler silinir.
    const response = problemResponse(401, "auth.unauthenticated");

    if (hasLegacy) {
      clearLegacyCookies(response);
    }

    return response;
  }

  try {
    const response = await handleWithSession(request, options, sid);

    // AC-7: geçerli `sid` olsa bile görülen eski token çerezleri silinir.
    if (hasLegacy) {
      clearLegacyCookies(response);
    }

    return response;
  } catch (error) {
    if (error instanceof SessionStoreUnavailable) {
      // AC-6/D-P16-5: token'sız geçiş veya sessiz 500 yok.
      return problemResponse(503, "auth.unavailable");
    }

    throw error;
  }
}
