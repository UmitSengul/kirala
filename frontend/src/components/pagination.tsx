import { Link } from "@/i18n/navigation";

type PaginationProps = {
  page: number;
  totalPages: number;
  label: string;
  prevLabel: string;
  nextLabel: string;
  /** Varsayılan `/items`; arama sayfası `/search` geçirir. */
  basePath?: string;
  /** Bağlantılarda korunacak ek query parametreleri (örn. `{ q }`). Boş değerler atlanır. */
  query?: Record<string, string>;
};

/** Basit sayfalama: bağlantı tabanlı (JS gerekmez), URL'de ?page=N taşır. */
export function Pagination({
  page,
  totalPages,
  label,
  prevLabel,
  nextLabel,
  basePath = "/items",
  query = {},
}: PaginationProps) {
  const hasPrev = page > 1;
  const hasNext = page < totalPages;

  const itemClass = "rounded-xl border px-4 py-2 text-sm font-semibold";
  const enabledClass = "border-[var(--line)] bg-white hover:border-[var(--brand)]";
  const disabledClass = "border-transparent bg-transparent text-[var(--muted)]";

  function hrefFor(targetPage: number): string {
    const params = new URLSearchParams();
    for (const [key, value] of Object.entries(query)) {
      if (value) {
        params.set(key, value);
      }
    }
    params.set("page", String(targetPage));

    return `${basePath}?${params.toString()}`;
  }

  return (
    <nav className="mt-10 flex items-center justify-between gap-4" aria-label="Pagination">
      {hasPrev ? (
        <Link href={hrefFor(page - 1)} className={`${itemClass} ${enabledClass}`} rel="prev">
          ← {prevLabel}
        </Link>
      ) : (
        <span className={`${itemClass} ${disabledClass}`} aria-disabled="true">
          ← {prevLabel}
        </span>
      )}

      <span className="text-sm font-semibold text-[var(--muted)]" aria-live="polite">
        {label}
      </span>

      {hasNext ? (
        <Link href={hrefFor(page + 1)} className={`${itemClass} ${enabledClass}`} rel="next">
          {nextLabel} →
        </Link>
      ) : (
        <span className={`${itemClass} ${disabledClass}`} aria-disabled="true">
          {nextLabel} →
        </span>
      )}
    </nav>
  );
}
