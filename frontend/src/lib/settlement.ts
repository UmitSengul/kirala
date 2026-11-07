/**
 * P20-C (D-P27-7): satıcı panelinin sunucu tarafı Settlement çağrıları. Access token yalnız
 * sunucuda kullanılır (`lib/seller.ts` deseni); tarayıcıya sızmaz. Talep mutasyonu BFF üzerinden
 * (`/api/seller/payouts`) gider.
 */

/** Settlement `CurrencySummary` (P20-B alanları + P20-C `availableAmount`). */
export type SettlementCurrency = {
  currency: string;
  grossSales: number;
  refunds: number;
  commission: number;
  commissionReversed: number;
  netEarnings: number;
  availableAmount: number;
};

/** Açık (`requested`) payout talebi; panelde forma alternatif olarak gösterilir. */
export type OpenPayout = {
  id: string;
  amount: number;
  currency: string;
  requestedAt: string;
};

export type SettlementSummary = {
  vendorId: string;
  currencies: SettlementCurrency[];
  openPayouts: OpenPayout[];
};

/** Settlement `LedgerEntryDto` (P20-B). */
export type SettlementLedgerEntry = {
  id: string;
  bookingId: string;
  vendorId: string;
  marketId: string;
  kind: string;
  gross: number;
  commission: number;
  vendorAmount: number;
  currency: string;
  commissionRate: number;
  occurredAt: string;
  sourceEventId: string;
  createdAt: string;
};

export type SettlementLedgerPage = {
  vendorId: string;
  page: number;
  pageSize: number;
  total: number;
  items: SettlementLedgerEntry[];
};

const baseUrl = (
  process.env.SETTLEMENT_API_URL ??
  process.env.NEXT_PUBLIC_API_URL ??
  "http://localhost:5087"
).replace(/\/+$/, "");

const timeoutMs = Number(process.env.API_TIMEOUT_MS ?? 5000);

/** 401: access token süresi dolmuş/geçersiz; sayfa "oturum süresi doldu" paneli gösterir. */
export class SettlementUnauthorizedError extends Error {
  constructor() {
    super("settlement.unauthorized");
  }
}

/** 401 dışındaki her hata (ağ, 5xx, bozuk gövde) hakediş bölümünde hata paneli üretir. */
export class SettlementUnavailableError extends Error {
  constructor(reason: string) {
    super(`settlement.unavailable: ${reason}`);
  }
}

async function requestJson<T>(path: string, accessToken: string, locale: string): Promise<T> {
  let response: Response;

  try {
    response = await fetch(`${baseUrl}${path}`, {
      headers: {
        Authorization: `Bearer ${accessToken}`,
        "Accept-Language": locale,
      },
      cache: "no-store",
      signal: AbortSignal.timeout(timeoutMs),
    });
  } catch {
    throw new SettlementUnavailableError("network");
  }

  if (response.status === 401) {
    throw new SettlementUnauthorizedError();
  }

  if (!response.ok) {
    throw new SettlementUnavailableError(`status ${response.status}`);
  }

  try {
    return (await response.json()) as T;
  } catch {
    throw new SettlementUnavailableError("invalid_json");
  }
}

/** AC-1/AC-2: satıcının kendi hakediş özeti (kimlik token `sub`'ından gelir). */
export function fetchSettlementSummary(
  accessToken: string,
  locale: string,
): Promise<SettlementSummary> {
  return requestJson<SettlementSummary>("/api/settlement/me/summary", accessToken, locale);
}

/** AC-7: hakediş bölümünde son defter satırları (varsayılan 10). */
export function fetchSettlementLedger(
  accessToken: string,
  locale: string,
  pageSize = 10,
): Promise<SettlementLedgerPage> {
  return requestJson<SettlementLedgerPage>(
    `/api/settlement/me/ledger?page=1&pageSize=${pageSize}`,
    accessToken,
    locale,
  );
}
