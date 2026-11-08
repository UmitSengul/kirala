import { getTranslations } from "next-intl/server";
import { Link } from "@/i18n/navigation";
import { LocaleSwitcher } from "@/components/locale-switcher";
import { MarketSwitcher } from "@/components/market-switcher";
import { getSession } from "@/lib/auth/session";
import { resolveMarket } from "@/lib/market";
import { withBasePath } from "@/lib/base-path";

export async function SiteHeader({ locale }: { locale: string }) {
  const t = await getTranslations({ locale, namespace: "nav" });
  const tAuth = await getTranslations({ locale, namespace: "auth" });
  const tBookings = await getTranslations({ locale, namespace: "bookings" });
  const market = await resolveMarket();
  const session = await getSession();

  return (
    <header className="sticky top-0 z-50 border-b border-[var(--line)] bg-[rgba(250,248,244,0.86)] backdrop-blur">
      <div className="mx-auto flex h-16 max-w-6xl items-center gap-6 px-6">
        <Link href="/" className="text-2xl font-extrabold tracking-tight">
          kirala<span className="text-[var(--brand)]">.</span>
        </Link>
        <nav className="hidden gap-6 text-sm text-[var(--muted)] md:flex" aria-label="Main">
          <Link href="/">{t("discover")}</Link>
          <Link href="/search">{t("search")}</Link>
          {session.signedIn ? <Link href="/bookings">{tBookings("title")}</Link> : null}
          {session.signedIn && session.roles.includes("vendor") ? (
            <Link href="/seller">{t("seller")}</Link>
          ) : null}
          <Link href="/#how">{t("how")}</Link>
          <Link href="/#vendor">{t("vendor")}</Link>
        </nav>
        <div className="ml-auto flex items-center gap-2">
          <LocaleSwitcher />
          <MarketSwitcher initial={market} />
          {session.signedIn ? (
            <div className="flex items-center gap-2">
              <span className="hidden text-sm text-[var(--muted)] md:inline">
                {session.name
                  ? tAuth("signedInAs", { name: session.name })
                  : tAuth("signedIn")}
              </span>
              <form action={withBasePath("/api/auth/logout")} method="post">
                <button
                  type="submit"
                  className="rounded-xl border border-[var(--line)] bg-white px-3 py-2 text-sm font-semibold"
                >
                  {tAuth("logout")}
                </button>
              </form>
            </div>
          ) : (
            <a
              href={withBasePath("/api/auth/login?returnTo=%2F")}
              className="hidden rounded-xl border border-[var(--line)] bg-white px-3 py-2 text-sm font-semibold md:inline-block"
            >
              {tAuth("login")}
            </a>
          )}
        </div>
      </div>
    </header>
  );
}
