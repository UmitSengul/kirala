"use client";

import { useRef, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { withBasePath } from "@/lib/base-path";

type BookingResult = {
  id: string;
  status: string;
  total: { amount: number; currency: string };
};

type Problem = {
  code?: string;
};

const STATUS_KEYS: Record<string, string> = {
  PendingPayment: "pendingPayment",
  Confirmed: "confirmed",
  PickedUp: "pickedUp",
  Returned: "returned",
  Completed: "completed",
  Cancelled: "cancelled",
  Expired: "expired",
  LateReturned: "lateReturned",
};

const ERROR_KEYS: Record<string, string> = {
  "availability.conflict": "conflict",
  "availability.unavailable": "unavailable",
  "auth.forbidden": "forbidden",
  "auth.unauthenticated": "unauthenticated",
  "catalog.unavailable": "unavailable",
  "payment.unavailable": "unavailable",
  "period.in_past": "invalid",
  "period.invalid": "invalid",
  "request.invalid": "invalid",
};

function isoDate(date: Date): string {
  return date.toISOString().slice(0, 10);
}

function defaultRange(): { start: string; end: string } {
  const start = new Date();
  start.setUTCHours(0, 0, 0, 0);
  start.setUTCDate(start.getUTCDate() + 1);

  const end = new Date(start);
  end.setUTCDate(end.getUTCDate() + 3);

  return { start: isoDate(start), end: isoDate(end) };
}

function toPeriodIso(date: string): string {
  return new Date(`${date}T00:00:00.000Z`).toISOString();
}

/**
 * AC-17: minimal rezervasyon formu. Tarih aralığı (varsayılan yarın → +3 gün),
 * `POST /api/bookings`; 401'de login'e yönlendirir, hata problem `code`'u gösterir.
 */
export function BookingForm({
  itemId,
  market,
  returnTo,
}: {
  itemId: string;
  market: string;
  returnTo: string;
}) {
  const t = useTranslations("booking");
  const locale = useLocale();
  const initial = useRef(defaultRange());
  const idempotencyKey = useRef<string | null>(null);

  const [start, setStart] = useState(initial.current.start);
  const [end, setEnd] = useState(initial.current.end);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [result, setResult] = useState<BookingResult | null>(null);

  const today = isoDate(new Date());

  async function handleSubmit(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError(null);
    setResult(null);

    if (new Date(toPeriodIso(end)) <= new Date(toPeriodIso(start))) {
      setError("period.invalid");
      return;
    }

    if (!idempotencyKey.current) {
      idempotencyKey.current = crypto.randomUUID();
    }

    setSubmitting(true);

    try {
      const response = await fetch(withBasePath("/api/bookings"), {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          "X-Market": market,
          "Idempotency-Key": idempotencyKey.current,
        },
        body: JSON.stringify({
          itemId,
          period: {
            start: toPeriodIso(start),
            end: toPeriodIso(end),
          },
        }),
      });

      if (response.status === 401) {
        window.location.assign(
          withBasePath(`/api/auth/login?returnTo=${encodeURIComponent(returnTo)}`),
        );
        return;
      }

      const payload = (await response.json().catch(() => null)) as
        | (BookingResult & Problem)
        | null;

      if (!response.ok) {
        setError(payload?.code ?? "request.failed");
        return;
      }

      if (payload && typeof payload.id === "string") {
        setResult(payload);
        idempotencyKey.current = null;
      }
    } catch {
      setError("network.failed");
    } finally {
      setSubmitting(false);
    }
  }

  const errorKey = error ? ERROR_KEYS[error] : undefined;
  const errorText = errorKey ? t(`errors.${errorKey}`) : t("errors.default");
  const statusKey = result ? STATUS_KEYS[result.status] : undefined;
  const total = result
    ? new Intl.NumberFormat(locale, {
        style: "currency",
        currency: result.total.currency,
      }).format(result.total.amount)
    : null;

  return (
    <section className="mt-8 rounded-2xl border border-[var(--line)] bg-white p-5">
      <h2 className="text-lg font-bold">{t("title")}</h2>

      <form onSubmit={handleSubmit} className="mt-4 grid gap-4 sm:grid-cols-2">
        <label className="grid gap-1 text-sm font-semibold">
          {t("start")}
          <input
            type="date"
            name="start"
            required
            min={today}
            value={start}
            onChange={(event) => setStart(event.target.value)}
            className="rounded-xl border border-[var(--line)] px-3 py-2 font-normal"
          />
        </label>

        <label className="grid gap-1 text-sm font-semibold">
          {t("end")}
          <input
            type="date"
            name="end"
            required
            min={start}
            value={end}
            onChange={(event) => setEnd(event.target.value)}
            className="rounded-xl border border-[var(--line)] px-3 py-2 font-normal"
          />
        </label>

        <div className="sm:col-span-2">
          <button
            type="submit"
            disabled={submitting}
            className="rounded-xl bg-[var(--brand)] px-5 py-2.5 text-sm font-bold text-white disabled:opacity-60"
          >
            {submitting ? t("submitting") : t("submit")}
          </button>
        </div>
      </form>

      {error ? (
        <p
          role="alert"
          className="mt-4 rounded-xl border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800"
        >
          {errorText}{" "}
          <span className="font-mono text-xs">({error})</span>
        </p>
      ) : null}

      {result ? (
        <div
          data-booking-result
          className="mt-4 rounded-2xl border border-[var(--line)] bg-[var(--surface)] p-4"
        >
          <p className="font-bold">{t("resultTitle")}</p>
          <dl className="mt-3 grid gap-2 text-sm">
            <div className="flex justify-between gap-4">
              <dt className="text-[var(--muted)]">{t("resultId")}</dt>
              <dd className="font-mono text-xs">{result.id}</dd>
            </div>
            <div className="flex justify-between gap-4">
              <dt className="text-[var(--muted)]">{t("resultStatus")}</dt>
              <dd className="font-semibold">
                {statusKey ? t(`status.${statusKey}`) : result.status}
              </dd>
            </div>
            <div className="flex justify-between gap-4">
              <dt className="text-[var(--muted)]">{t("resultTotal")}</dt>
              <dd className="font-semibold">{total}</dd>
            </div>
          </dl>
        </div>
      ) : null}
    </section>
  );
}
