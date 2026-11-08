import { getTranslations, setRequestLocale } from "next-intl/server";
import { EarningsPanel } from "@/components/seller/earnings-panel";
import { SellerPanel } from "@/components/seller/seller-panel";
import { getSession, type Session } from "@/lib/auth/session";
import { SessionStoreUnavailable } from "@/lib/auth/session-store";
import { MARKET_CURRENCY, resolveMarket } from "@/lib/market";
import {
  SellerUnauthorizedError,
  fetchVendorItems,
  type SellerItem,
} from "@/lib/seller";
import {
  SettlementUnauthorizedError,
  fetchSettlementLedger,
  fetchSettlementSummary,
  type SettlementLedgerPage,
  type SettlementSummary,
} from "@/lib/settlement";
import { withBasePath } from "@/lib/base-path";

const VENDOR_ROLE = "vendor";

function Panel({
  title,
  children,
}: {
  title: string;
  children: React.ReactNode;
}) {
  return (
    <section className="px-6 py-12">
      <div className="mx-auto max-w-4xl">
        <h1 className="text-3xl font-extrabold tracking-tight md:text-4xl">
          {title}
        </h1>
        {children}
      </div>
    </section>
  );
}

/**
 * AC-9 / D-P25-6: `/[locale]/seller`. Oturum yok → giriş; oturum var ama `vendor` rolü yok →
 * yetki paneli (sayfa düşmez); vendor → kendi ürünleri (seçili pazar) + oluştur/düzenle/kaldır.
 * Rol kapısı yalnız UX içindir; gerçek karar Catalog'daki JWT doğrulamasıdır.
 */
export default async function SellerPage({
  params,
}: {
  params: Promise<{ locale: string }>;
}) {
  const { locale } = await params;
  setRequestLocale(locale);

  const t = await getTranslations({ locale, namespace: "seller" });
  const market = await resolveMarket();
  const returnTo = `/${locale}/seller`;
  const signInHref = withBasePath(`/api/auth/login?returnTo=${encodeURIComponent(returnTo)}`);

  let session: Session;

  try {
    session = await getSession({ throwOnUnavailable: true });
  } catch (error) {
    if (error instanceof SessionStoreUnavailable) {
      return (
        <Panel title={t("title")}>
          <div
            role="alert"
            className="mt-6 rounded-2xl border border-red-200 bg-red-50 p-8 text-center"
          >
            <p className="text-red-900">{t("loadError")}</p>
            <a
              href={returnTo}
              className="mt-5 inline-block rounded-xl border border-[var(--line)] bg-white px-4 py-2.5 text-sm font-semibold"
            >
              {t("retry")}
            </a>
          </div>
        </Panel>
      );
    }

    throw error;
  }

  const accessToken = session.accessToken;

  if (!session.signedIn || !accessToken) {
    return (
      <Panel title={t("title")}>
        <div className="mt-6 rounded-2xl border border-[var(--line)] bg-white p-8 text-center">
          <p className="text-[var(--muted)]">{t("signInPrompt")}</p>
          <a
            href={signInHref}
            className="mt-5 inline-block rounded-xl bg-[var(--brand)] px-4 py-2.5 text-sm font-bold text-white"
          >
            {t("signIn")}
          </a>
        </div>
      </Panel>
    );
  }

  if (!session.roles.includes(VENDOR_ROLE)) {
    return (
      <Panel title={t("forbiddenTitle")}>
        <div
          data-seller-forbidden
          className="mt-6 rounded-2xl border border-amber-200 bg-amber-50 p-8 text-center"
        >
          <p className="text-amber-900">{t("forbiddenText")}</p>
        </div>
      </Panel>
    );
  }

  const sessionExpiredPanel = (
    <Panel title={t("title")}>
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
    </Panel>
  );

  // P16 deseni: RSC yenileme yapmaz; access süresi dolduysa dürüstçe panel gösterilir.
  if ((session.accessTokenExpiresAt ?? 0) <= Date.now()) {
    return sessionExpiredPanel;
  }

  let items: SellerItem[];

  try {
    items = await fetchVendorItems(accessToken, market, locale);
  } catch (error) {
    if (error instanceof SellerUnauthorizedError) {
      return sessionExpiredPanel;
    }

    return (
      <Panel title={t("title")}>
        <div
          role="alert"
          className="mt-6 rounded-2xl border border-red-200 bg-red-50 p-8 text-center"
        >
          <p className="text-red-900">{t("loadError")}</p>
          <a
            href={returnTo}
            className="mt-5 inline-block rounded-xl border border-[var(--line)] bg-white px-4 py-2.5 text-sm font-semibold"
          >
            {t("retry")}
          </a>
        </div>
      </Panel>
    );
  }

  // AC-7: hakediş verisi ayrı yüklenir; Settlement hatası ürün yönetimini durdurmaz.
  let settlementSummary: SettlementSummary | null = null;
  let settlementLedger: SettlementLedgerPage | null = null;
  let settlementFailed = false;

  try {
    [settlementSummary, settlementLedger] = await Promise.all([
      fetchSettlementSummary(accessToken, locale),
      fetchSettlementLedger(accessToken, locale, 10),
    ]);
  } catch (error) {
    if (error instanceof SettlementUnauthorizedError) {
      return sessionExpiredPanel;
    }

    settlementFailed = true;
  }

  return (
    <section className="px-6 py-12">
      <div className="mx-auto max-w-4xl">
        <div className="flex flex-wrap items-baseline justify-between gap-3">
          <div>
            <h1 className="text-3xl font-extrabold tracking-tight md:text-4xl">
              {t("title")}
            </h1>
            <p className="mt-2 text-sm text-[var(--muted)]">{t("subtitle")}</p>
          </div>
          <p className="text-sm font-semibold text-[var(--muted)]">
            {market} · {MARKET_CURRENCY[market]}
          </p>
        </div>

        <SellerPanel
          items={items}
          market={market}
          currency={MARKET_CURRENCY[market]}
          signInHref={signInHref}
        />

        <EarningsPanel
          summary={settlementSummary}
          ledger={settlementLedger}
          loadFailed={settlementFailed}
          retryHref={returnTo}
          signInHref={signInHref}
        />
      </div>
    </section>
  );
}
