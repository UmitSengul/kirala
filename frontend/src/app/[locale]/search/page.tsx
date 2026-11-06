import { getTranslations, setRequestLocale } from "next-intl/server";
import { Link } from "@/i18n/navigation";
import { ItemCard } from "@/components/item-card";
import { Pagination } from "@/components/pagination";
import { EmptyState } from "@/components/ui/empty-state";
import { ErrorState } from "@/components/ui/error-state";
import { searchItems } from "@/lib/search";
import { resolveMarket } from "@/lib/market";

/** Arama sonucu cache'lenmesin (D-P7-1); sayfa her durumda 200 döner (AC-6). */
export const dynamic = "force-dynamic";

/**
 * Geçersiz `?page=` değerleri 1. sayfaya düşer; üst sınır burada uygulanmaz.
 * Ürün listesiyle aynı desen (items/page.tsx).
 */
function parsePage(raw: string | string[] | undefined): number {
  const value = Array.isArray(raw) ? raw[0] : raw;
  const parsed = Number.parseInt(value ?? "", 10);

  return Number.isFinite(parsed) && parsed >= 1 ? parsed : 1;
}

/** Dizi ise ilk eleman; boşluklar kırpılır (boş sorgu = tüm pazar). */
function normalizeQuery(raw: string | string[] | undefined): string {
  const value = Array.isArray(raw) ? raw[0] : raw;

  return (value ?? "").trim();
}

export default async function SearchPage({
  params,
  searchParams,
}: {
  params: Promise<{ locale: string }>;
  searchParams: Promise<{ q?: string | string[]; page?: string | string[] }>;
}) {
  const { locale } = await params;
  const { q: rawQuery, page: rawPage } = await searchParams;
  setRequestLocale(locale);

  const t = await getTranslations({ locale, namespace: "search" });
  const states = await getTranslations({ locale, namespace: "states" });
  const list = await getTranslations({ locale, namespace: "list" });
  const itemT = await getTranslations({ locale, namespace: "item" });

  const market = await resolveMarket();
  const q = normalizeQuery(rawQuery);
  const page = parsePage(rawPage);
  const result = await searchItems(market, locale, q, page);

  const retryParams = new URLSearchParams();
  if (q) {
    retryParams.set("q", q);
  }
  if (page !== 1) {
    retryParams.set("page", String(page));
  }
  const retryQuery = retryParams.toString();
  const retryHref = `/${locale}/search${retryQuery ? `?${retryQuery}` : ""}`;
  const firstPageHref = q ? `/search?q=${encodeURIComponent(q)}` : "/search";

  const searchForm = (
    <form
      action={`/${locale}/search`}
      method="get"
      className="mt-6 flex max-w-3xl gap-2 rounded-2xl border border-[var(--line)] bg-white p-2 shadow-sm"
    >
      <label className="flex flex-1 flex-col px-4 py-2">
        <span className="sr-only">{t("title")}</span>
        <input
          name="q"
          defaultValue={q}
          placeholder={t("placeholder")}
          className="bg-transparent py-1 text-sm outline-none"
        />
      </label>
      <button
        type="submit"
        className="m-1 rounded-xl bg-[var(--brand)] px-6 py-3 text-sm font-semibold text-white hover:bg-[var(--brand-dark)]"
      >
        {t("submit")}
      </button>
    </form>
  );

  let body: React.ReactNode;

  if (!result.ok) {
    body =
      result.reason === "too_long" ? (
        <div
          role="alert"
          data-search-state="too-long"
          className="rounded-2xl border border-amber-200 bg-amber-50 p-10 text-center"
        >
          <p className="text-lg font-bold text-amber-900">{t("tooLong")}</p>
        </div>
      ) : (
        <div data-search-state="unavailable">
          <ErrorState
            title={t("error")}
            text={states("errorText")}
            retry={t("retry")}
            retryHref={retryHref}
          />
        </div>
      );
  } else {
    const data = result.data;
    const pageSize = data.pageSize > 0 ? data.pageSize : 1;
    const totalPages = Math.max(1, Math.ceil(data.totalCount / pageSize));
    const pageLabel = t("page", { page, total: totalPages });
    const outOfRange = data.items.length === 0 && page > totalPages;

    if (data.items.length > 0) {
      body = (
        <>
          {q ? null : (
            <p data-search-state="hint" className="mt-6 text-sm text-[var(--muted)]">
              {t("hint")}
            </p>
          )}
          <p data-search-count={data.totalCount} className="mt-6 text-sm font-semibold text-[var(--muted)]">
            {t("resultsCount", { count: data.totalCount })}
          </p>
          <div className="mt-4 grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
            {data.items.map((item) => (
              <ItemCard key={item.id} item={item} locale={locale} perDay={itemT("perDay")} />
            ))}
          </div>
          <Pagination
            page={page}
            totalPages={totalPages}
            label={pageLabel}
            prevLabel={t("prev")}
            nextLabel={t("next")}
            basePath="/search"
            query={q ? { q } : {}}
          />
        </>
      );
    } else if (q && data.totalCount === 0) {
      body = (
        <div data-search-state="no-results" className="mt-6">
          <EmptyState title={t("noResults")} text={states("emptyText")} />
        </div>
      );
    } else if (outOfRange) {
      body = (
        <div data-search-state="out-of-range" className="mt-6">
          <EmptyState title={list("emptyTitle")} text={list("emptyText")} />
          <p className="mt-4 text-center">
            <Link href={firstPageHref} className="text-sm font-semibold text-[var(--brand)]">
              {list("firstPage")}
            </Link>
          </p>
        </div>
      );
    } else if (q) {
      body = (
        <div data-search-state="no-results" className="mt-6">
          <EmptyState title={t("noResults")} text={states("emptyText")} />
        </div>
      );
    } else {
      body = (
        <>
          <p data-search-state="hint" className="mt-6 text-sm text-[var(--muted)]">
            {t("hint")}
          </p>
          <div data-search-state="empty" className="mt-6">
            <EmptyState title={states("emptyTitle")} text={states("emptyText")} />
          </div>
        </>
      );
    }
  }

  return (
    <section className="px-6 py-12">
      <div className="mx-auto max-w-6xl">
        <div className="mb-2 flex items-baseline justify-between gap-4">
          <div>
            <h1 className="text-3xl font-extrabold tracking-tight">{t("title")}</h1>
            <p className="mt-2 text-sm text-[var(--muted)]">{t("subtitle")}</p>
          </div>
          <Link href="/items" className="text-sm font-semibold text-[var(--brand)]">
            {list("title")}
          </Link>
        </div>

        {searchForm}

        {body}
      </div>
    </section>
  );
}
