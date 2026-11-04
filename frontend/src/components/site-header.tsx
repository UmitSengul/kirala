import { getTranslations } from "next-intl/server";
import { cookies } from "next/headers";
import { Link } from "@/i18n/navigation";
import { LocaleSwitcher } from "@/components/locale-switcher";
import { MarketSwitcher } from "@/components/market-switcher";

const MARKETS = ["US", "DE", "TR", "RU"] as const;

export async function SiteHeader({ locale }: { locale: string }) {
  const t = await getTranslations({ locale, namespace: "nav" });
  const cookieStore = await cookies();
  const raw = cookieStore.get("market")?.value?.toUpperCase();
  const market = MARKETS.includes(raw as (typeof MARKETS)[number])
    ? (raw as (typeof MARKETS)[number])
    : "US";

  return (
    <header className="sticky top-0 z-50 border-b border-[var(--line)] bg-[rgba(250,248,244,0.86)] backdrop-blur">
      <div className="mx-auto flex h-16 max-w-6xl items-center gap-6 px-6">
        <Link href="/" className="text-2xl font-extrabold tracking-tight">
          kirala<span className="text-[var(--brand)]">.</span>
        </Link>
        <nav className="hidden gap-6 text-sm text-[var(--muted)] md:flex" aria-label="Main">
          <Link href="/">{t("discover")}</Link>
          <Link href="/#how">{t("how")}</Link>
          <Link href="/#vendor">{t("vendor")}</Link>
        </nav>
        <div className="ml-auto flex items-center gap-2">
          <LocaleSwitcher />
          <MarketSwitcher initial={market} />
          <Link
            href="/"
            className="hidden rounded-xl border border-[var(--line)] bg-white px-3 py-2 text-sm font-semibold md:inline-block"
          >
            {t("login")}
          </Link>
        </div>
      </div>
    </header>
  );
}
