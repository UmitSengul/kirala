import { getTranslations, setRequestLocale } from "next-intl/server";
import { Link } from "@/i18n/navigation";
import { ItemCard } from "@/components/item-card";
import { Pagination } from "@/components/pagination";
import { EmptyState } from "@/components/ui/empty-state";
import { fetchItems, LIST_PAGE_SIZE } from "@/lib/catalog";
import { resolveMarket } from "@/lib/market";

/**
 * Geçersiz `?page=` değerleri 1. sayfaya düşer (AC-3).
 * Üst sınır burada uygulanmaz: aralık dışı sayfa boş durumla gösterilir (AC-4).
 */
function parsePage(raw: string | string[] | undefined): number {
  const value = Array.isArray(raw) ? raw[0] : raw;
  const parsed = Number.parseInt(value ?? "", 10);

  return Number.isFinite(parsed) && parsed >= 1 ? parsed : 1;
}

export default async function ItemsPage({
  params,
  searchParams,
}: {
  params: Promise<{ locale: string }>;
  searchParams: Promise<{ page?: string | string[] }>;
}) {
  const { locale } = await params;
  const { page: rawPage } = await searchParams;
  setRequestLocale(locale);

  const list = await getTranslations({ locale, namespace: "list" });
  const states = await getTranslations({ locale, namespace: "states" });
  const itemT = await getTranslations({ locale, namespace: "item" });

  const market = await resolveMarket();
  const page = parsePage(rawPage);
  const catalog = await fetchItems(market, locale, page);

  const totalPages = Math.max(1, Math.ceil(catalog.totalCount / catalog.pageSize));
  const pageLabel = list("page", { page, total: totalPages });

  return (
    <section className="px-6 py-12">
      <div className="mx-auto max-w-6xl">
        <div className="mb-8 flex items-baseline justify-between gap-4">
          <div>
            <h1 className="text-3xl font-extrabold tracking-tight">{list("title")}</h1>
            <p className="mt-2 text-sm text-[var(--muted)]">{list("subtitle")}</p>
          </div>
          <Link href="/" className="text-sm font-semibold text-[var(--brand)]">
            {itemT("back")}
          </Link>
        </div>

        {catalog.items.length === 0 ? (
          <div data-page-out-of-range={page > totalPages ? "true" : undefined}>
            <EmptyState title={list("emptyTitle")} text={list("emptyText")} />
            <p className="mt-4 text-center">
              <Link href="/items?page=1" className="text-sm font-semibold text-[var(--brand)]">
                {list("firstPage")}
              </Link>
            </p>
          </div>
        ) : (
          <>
            <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
              {catalog.items.map((item) => (
                <ItemCard key={item.id} item={item} locale={locale} perDay={itemT("perDay")} />
              ))}
            </div>
            <Pagination
              page={page}
              totalPages={totalPages}
              label={pageLabel}
              prevLabel={list("prev")}
              nextLabel={list("next")}
            />
          </>
        )}

        <span className="sr-only" aria-live="polite">
          {catalog.items.length === 0 ? states("emptyTitle") : pageLabel}
        </span>
      </div>
    </section>
  );
}
