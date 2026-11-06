import Image from "next/image";
import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { BookingForm } from "@/components/booking-form";
import { Link } from "@/i18n/navigation";
import { getSession } from "@/lib/auth/session";
import { fetchItem } from "@/lib/catalog";
import { resolveMarket } from "@/lib/market";

export default async function ItemPage({
  params,
}: {
  params: Promise<{ locale: string; id: string }>;
}) {
  const { locale, id } = await params;
  setRequestLocale(locale);

  const market = await resolveMarket();
  const item = await fetchItem(id, market, locale);

  if (!item) {
    notFound();
  }

  const t = await getTranslations({ locale, namespace: "item" });
  const tAuth = await getTranslations({ locale, namespace: "auth" });
  const session = await getSession();
  const returnTo = `/${locale}/items/${encodeURIComponent(id)}`;
  const loginHref = `/api/auth/login?returnTo=${encodeURIComponent(returnTo)}`;

  const price = new Intl.NumberFormat(locale, {
    style: "currency",
    currency: item.price.currency,
  }).format(item.price.amount);

  return (
    <article className="px-6 py-12">
      <div className="mx-auto max-w-6xl">
        <Link
          href="/"
          className="text-sm font-semibold text-[var(--brand)] hover:underline"
        >
          ← {t("back")}
        </Link>

        <div className="mt-6 grid gap-8 lg:grid-cols-[1.2fr,0.8fr] lg:items-start">
          <div className="relative aspect-[4/3] overflow-hidden rounded-3xl bg-gradient-to-br from-[#2f4a43] to-[#6f8f7f]">
            {item.imageUrl ? (
              <Image
                src={item.imageUrl}
                alt={item.title}
                fill
                priority
                sizes="(max-width: 1024px) 100vw, 60vw"
                className="object-cover"
              />
            ) : null}
          </div>

          <div>
            <p className="text-xs font-bold uppercase tracking-wider text-[var(--muted)]">
              {market} · {item.price.currency}
            </p>
            <h1 className="mt-2 text-3xl font-extrabold tracking-tight md:text-4xl">
              {item.title}
            </h1>
            <p className="mt-5 text-3xl font-extrabold">
              {price}{" "}
              <span className="text-sm font-semibold text-[var(--muted)]">
                / {t("perDay")}
              </span>
            </p>
            <p className="mt-6 max-w-md text-sm text-[var(--muted)]">{t("detailNote")}</p>

            <div className="mt-6 flex flex-wrap items-center gap-3 text-sm">
              {session.signedIn ? (
                <>
                  <span className="font-semibold text-[var(--brand)]">
                    {session.name
                      ? tAuth("signedInAs", { name: session.name })
                      : tAuth("signedIn")}
                  </span>
                  <form action="/api/auth/logout" method="post">
                    <button
                      type="submit"
                      className="rounded-xl border border-[var(--line)] bg-white px-3 py-2 text-sm font-semibold"
                    >
                      {tAuth("logout")}
                    </button>
                  </form>
                </>
              ) : (
                <a
                  href={loginHref}
                  className="rounded-xl bg-[var(--brand)] px-3 py-2 text-sm font-semibold text-white"
                >
                  {tAuth("signInToBook")}
                </a>
              )}
            </div>

            <BookingForm itemId={item.id} market={market} returnTo={returnTo} />

            <p className="mt-6 text-xs text-[var(--muted)]" data-item-id={item.id}>
              {item.id}
            </p>
          </div>
        </div>
      </div>
    </article>
  );
}
