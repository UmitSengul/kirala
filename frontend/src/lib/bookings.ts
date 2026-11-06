/**
 * P14 (D-P14-3): "Rezervasyonlarım" sayfası Booking API'sini doğrudan çağırır; BFF GET ucu yok.
 * `kirala.at` httpOnly çerezinden gelen access token yalnız sunucu tarafında kullanılır.
 */

export type BookingPeriod = {
  start: string;
  end: string;
};

export type BookingTotal = {
  amount: number;
  currency: string;
};

/** Booking API `BookingResponse` (booking.yaml); iç alanlar (customerId/holdId/…) yoktur. */
export type Booking = {
  id: string;
  status: string;
  itemId: string;
  market: string;
  currency: string;
  period: BookingPeriod;
  total: BookingTotal;
};

const baseUrl = (
  process.env.BOOKING_API_URL ?? "http://localhost:5082"
).replace(/\/+$/, "");

const timeoutMs = Number(process.env.API_TIMEOUT_MS ?? 5000);

/** 401: access token süresi dolmuş/geçersiz; sayfa "oturum süresi doldu" paneli gösterir. */
export class BookingsUnauthorizedError extends Error {
  constructor() {
    super("bookings.unauthorized");
  }
}

/** 401 dışındaki her hata (ağ, 5xx, bozuk gövde) sayfada hata paneli üretir. */
export class BookingsUnavailableError extends Error {
  constructor(reason: string) {
    super(`bookings.unavailable: ${reason}`);
  }
}

export async function fetchBookings(
  accessToken: string,
  locale: string,
): Promise<Booking[]> {
  let response: Response;

  try {
    response = await fetch(`${baseUrl}/api/bookings`, {
      headers: {
        Authorization: `Bearer ${accessToken}`,
        "Accept-Language": locale,
      },
      cache: "no-store",
      signal: AbortSignal.timeout(timeoutMs),
    });
  } catch {
    throw new BookingsUnavailableError("network");
  }

  if (response.status === 401) {
    throw new BookingsUnauthorizedError();
  }

  if (!response.ok) {
    throw new BookingsUnavailableError(`status ${response.status}`);
  }

  try {
    return (await response.json()) as Booking[];
  } catch {
    throw new BookingsUnavailableError("invalid_json");
  }
}
