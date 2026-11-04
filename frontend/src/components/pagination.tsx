import { Link } from "@/i18n/navigation";

type PaginationProps = {
  page: number;
  totalPages: number;
  label: string;
  prevLabel: string;
  nextLabel: string;
};

/** Basit sayfalama: bağlantı tabanlı (JS gerekmez), URL'de ?page=N taşır. */
export function Pagination({ page, totalPages, label, prevLabel, nextLabel }: PaginationProps) {
  const hasPrev = page > 1;
  const hasNext = page < totalPages;

  const itemClass = "rounded-xl border px-4 py-2 text-sm font-semibold";
  const enabledClass = "border-[var(--line)] bg-white hover:border-[var(--brand)]";
  const disabledClass = "border-transparent bg-transparent text-[var(--muted)]";

  return (
    <nav className="mt-10 flex items-center justify-between gap-4" aria-label="Pagination">
      {hasPrev ? (
        <Link href={`/items?page=${page - 1}`} className={`${itemClass} ${enabledClass}`} rel="prev">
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
        <Link href={`/items?page=${page + 1}`} className={`${itemClass} ${enabledClass}`} rel="next">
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
