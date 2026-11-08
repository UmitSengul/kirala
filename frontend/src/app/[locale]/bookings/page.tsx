import { getTranslations, setRequestLocale } from "next-intl/server";
import { BookingCancelButton } from "@/components/booking-cancel-button";
import { Badge } from "@/components/ui/badge";
import { Link } from "@/i18n/navigation";
import { getSession, type Session } from "@/lib/auth/session";
import { SessionStoreUnavailable } from "@/lib/auth/session-store";
import {
  BookingsUnauthorizedError,
  fetchBookings,
  type Booking,
} from "@/lib/bookings";
import { fetchItem } from "@/lib/catalog";
import { isMarket } from "@/lib/market";
import { withBasePath } from "@/lib/base-path";

/** API durum adı → `bookings.status.*` mesaj anahtarı. */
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

const CANCELLABLE_STATUSES = new Set(["PendingPayment", "Confirmed"]);

/**
 * AC-5 (P14/D-P14-3): sunucu bileşeni. Oturum yoksa giriş bağlantısı, token süresi dolmuşsa
 * "oturum süresi doldu" paneli; liste Booking API'sinden doğrudan (BFF GET ucu yok) çekilir.
 */
export default async function BookingsPage({
  params,
}: {
  params: Promise<{ locale: string }>;
}) {
  const { locale } = await params;
  setRequestLocale(locale);

  const t = await getTranslations({ locale, namespace: "bookings" });
  const returnTo = `/${locale}/bookings`;
  const signInHref = withBasePath(`/api/auth/login?returnTo=${encodeURIComponent(returnTo)}`);

  let session: Session;

  try {
    session = await getSession({ throwOnUnavailable: true });
  } catch (error) {
    // AC-6: Redis yokken sessiz "oturum yok" değil; hata paneli + retry.
    if (error instanceof SessionStoreUnavailable) {
      return (
        <section className="px-6 py-12">
          <div className="mx-auto max-w-3xl">
            <h1 className="text-3xl font-extrabold tracking-tight md:text-4xl">
              {t("title")}
            </h1>
            <div
              role="alert"
              className="mt-6 rounded-2xl border border-red-200 bg-red-50 p-8 text-center"
            >
              <p className="text-red-900">{t("error")}</p>
              <a
                href={returnTo}
                className="mt-5 inline-block rounded-xl border border-[var(--line)] bg-white px-4 py-2.5 text-sm font-semibold"
              >
                {t("retry")}
              </a>
            </div>
          </div>
        </section>
      );
    }

    throw error;
  }

  const accessToken = session.accessToken;

  if (!session.signedIn || !accessToken) {
    return (
      <section className="px-6 py-12">
        <div className="mx-auto max-w-3xl">
          <h1 className="text-3xl font-extrabold tracking-tight md:text-4xl">
            {t("title")}
          </h1>
          <div className="mt-6 rounded-2xl border border-[var(--line)] bg-white p-8 text-center">
            <p className="text-[var(--muted)]">{t("signInPrompt")}</p>
            <a
              href={signInHref}
              className="mt-5 inline-block rounded-xl bg-[var(--brand)] px-4 py-2.5 text-sm font-bold text-white"
            >
              {t("signIn")}
            </a>
          </div>
        </div>
      </section>
    );
  }

  const sessionExpiredPanel = (
    <section className="px-6 py-12">
      <div className="mx-auto max-w-3xl">
        <h1 className="text-3xl font-extrabold tracking-tight md:text-4xl">
          {t("title")}
        </h1>
        <div
          role="alert"
          className="mt-6 rounded-2xl border border-amber-200 bg-amber-50 p-8 text-center"
        >
          <p className="text-amber-900">{t("sessionExpired")}</p>
          <a
            href={signInHref}
            className="mt-5 inline-block rounded-xl bg-[var(--brand)] px-4 py-2.5 text-sm font-bold text-white"
          >
            {t("signIn")}
          </a>
        </div>
      </div>
    </section>
  );

  // P16/AC-3: sunucu bileşeni refresh **etmez** (RSC'de yazma yok); access
  // süresi dolduysa dürüstçe "oturum süresi doldu" paneli gösterilir. Kullanıcı
  // bir sonraki BFF isteğinde proxy kilidiyle yeniler.
  if ((session.accessTokenExpiresAt ?? 0) <= Date.now()) {
    return sessionExpiredPanel;
  }

  let bookings: Booking[];

  try {
    bookings = await fetchBookings(accessToken, locale);
  } catch (error) {
    if (error instanceof BookingsUnauthorizedError) {
      return sessionExpiredPanel;
    }

    return (
      <section className="px-6 py-12">
        <div className="mx-auto max-w-3xl">
          <h1 className="text-3xl font-extrabold tracking-tight md:text-4xl">
            {t("title")}
          </h1>
          <div
            role="alert"
            className="mt-6 rounded-2xl border border-red-200 bg-red-50 p-8 text-center"
          >
            <p className="text-red-900">{t("error")}</p>
            <a
              href={returnTo}
              className="mt-5 inline-block rounded-xl border border-[var(--line)] bg-white px-4 py-2.5 text-sm font-semibold"
            >
              {t("retry")}
            </a>
          </div>
        </div>
      </section>
    );
  }

  // D-P14-4: aynı ürün için tek Catalog çağrısı; hata/eksik → yer tutucu (sayfa düşmez).
  const itemTitles = new Map<string, Promise<string>>();
  const titleFor = (booking: Booking): Promise<string> => {
    const key = `${booking.market}:${booking.itemId}`;
    const cached = itemTitles.get(key);

    if (cached) {
      return cached;
    }

    const pending = (async () => {
      if (!isMarket(booking.market)) {
        return t("itemFallback");
      }

      try {
        const item = await fetchItem(booking.itemId, booking.market, locale);
        return item?.title ?? t("itemFallback");
      } catch {
        return t("itemFallback");
      }
    })();

    itemTitles.set(key, pending);
    return pending;
  };

  const titles = await Promise.all(bookings.map((booking) => titleFor(booking)));
  const dateFormat = new Intl.DateTimeFormat(locale, { dateStyle: "medium" });

  return (
    <section className="px-6 py-12">
      <div className="mx-auto max-w-4xl">
        <h1 className="text-3xl font-extrabold tracking-tight md:text-4xl">
          {t("title")}
        </h1>

        {bookings.length === 0 ? (
          <p
            data-bookings-empty
            className="mt-8 rounded-2xl border border-dashed border-[var(--line)] bg-white p-10 text-center text-[var(--muted)]"
          >
            {t("empty")}
          </p>
        ) : (
          <ul data-bookings-list className="mt-8 grid gap-4">
            {bookings.map((booking, index) => {
              const statusKey = STATUS_KEYS[booking.status];
              const statusLabel = statusKey
                ? t(`status.${statusKey}`)
                : booking.status;
              const period = `${dateFormat.format(
                new Date(booking.period.start),
              )} – ${dateFormat.format(new Date(booking.period.end))}`;
              const total = new Intl.NumberFormat(locale, {
                style: "currency",
                currency: booking.total.currency,
              }).format(booking.total.amount);

              return (
                <li
                  key={booking.id}
                  data-booking-id={booking.id}
                  data-booking-status={booking.status}
                  className="flex flex-col gap-4 rounded-2xl border border-[var(--line)] bg-white p-5 sm:flex-row sm:items-center sm:justify-between"
                >
                  <div className="min-w-0">
                    <Link
                      href={`/items/${booking.itemId}`}
                      className="text-lg font-bold hover:text-[var(--brand)] hover:underline"
                    >
                      {titles[index]}
                    </Link>
                    <p className="mt-1 text-sm text-[var(--muted)]">{period}</p>
                    <p className="mt-1 text-xs font-semibold uppercase tracking-wide text-[var(--muted)]">
                      {booking.market} · {booking.currency}
                    </p>
                  </div>

                  <div className="flex flex-col items-start gap-3 sm:items-end">
                    <div className="flex items-center gap-3">
                      <Badge
                        className={
                          booking.status === "Cancelled"
                            ? "border-red-200 text-red-700"
                            : booking.status === "Confirmed"
                              ? "border-green-200 text-green-700"
                              : ""
                        }
                      >
                        {statusLabel}
                      </Badge>
                      <span className="text-lg font-extrabold">{total}</span>
                    </div>

                    {CANCELLABLE_STATUSES.has(booking.status) ? (
                      <BookingCancelButton bookingId={booking.id} />
                    ) : null}
                  </div>
                </li>
              );
            })}
          </ul>
        )}
      </div>
    </section>
  );
}
