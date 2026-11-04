import { getTranslations, setRequestLocale } from "next-intl/server";
import { Badge } from "@/components/ui/badge";
import { Card } from "@/components/ui/card";

const ITEMS = [
  { title: "Canon EOS R6", meta: "İstanbul · Kadıköy", price: "₺450", tag: "Kamera" },
  { title: "4 kişilik dome çadır", meta: "İzmir · Çeşme", price: "₺180", tag: "Kamp" },
  { title: "DJI Air 3", meta: "Ankara · Çankaya", price: "₺900", tag: "Drone" },
];

export default async function HomePage({ params }: { params: Promise<{ locale: string }> }) {
  const { locale } = await params;
  setRequestLocale(locale);

  const hero = await getTranslations({ locale, namespace: "hero" });
  const trust = await getTranslations({ locale, namespace: "trust" });
  const featured = await getTranslations({ locale, namespace: "featured" });
  const how = await getTranslations({ locale, namespace: "how" });
  const cta = await getTranslations({ locale, namespace: "cta" });

  return (
    <>
      <section className="bg-[radial-gradient(900px_380px_at_12%_-10%,#eaf3ee,transparent_70%)] px-6 pb-12 pt-16">
        <div className="mx-auto max-w-6xl">
          <p className="mb-5 inline-flex rounded-full bg-[rgba(19,107,86,0.08)] px-3 py-1.5 text-xs font-semibold uppercase tracking-wider text-[var(--brand-dark)]">
            {hero("eyebrow")}
          </p>
          <h1 className="max-w-[20ch] text-4xl font-extrabold leading-[1.05] tracking-tight md:text-6xl">
            {hero("title")}
          </h1>
          <p className="mt-4 max-w-xl text-lg text-[var(--muted)]">{hero("subtitle")}</p>

          <form className="mt-8 grid max-w-3xl gap-2 rounded-2xl border border-[var(--line)] bg-white p-2 shadow-sm md:grid-cols-[1.4fr,0.8fr,0.9fr,auto]">
            <label className="flex flex-col px-4 py-2">
              <span className="text-[11px] font-bold uppercase tracking-wider text-[var(--muted)]">{hero("searchWhat")}</span>
              <input className="bg-transparent py-1 text-sm outline-none" placeholder="Kamera, çadır, drone…" />
            </label>
            <label className="flex flex-col border-t border-[var(--line)] px-4 py-2 md:border-l md:border-t-0">
              <span className="text-[11px] font-bold uppercase tracking-wider text-[var(--muted)]">{hero("searchWhere")}</span>
              <select className="bg-transparent py-1 text-sm outline-none">
                <option>İstanbul</option>
                <option>Berlin</option>
                <option>Moscow</option>
                <option>New York</option>
              </select>
            </label>
            <label className="flex flex-col border-t border-[var(--line)] px-4 py-2 md:border-l md:border-t-0">
              <span className="text-[11px] font-bold uppercase tracking-wider text-[var(--muted)]">{hero("searchWhen")}</span>
              <input className="bg-transparent py-1 text-sm outline-none" placeholder="12 – 15 Nov" />
            </label>
            <button className="m-1 rounded-xl bg-[var(--brand)] px-6 py-3 text-sm font-semibold text-white hover:bg-[var(--brand-dark)]">
              {hero("searchButton")}
            </button>
          </form>
        </div>
      </section>

      <section className="border-y border-[var(--line)] bg-white px-6">
        <div className="mx-auto grid max-w-6xl gap-6 py-6 md:grid-cols-3">
          {[
            [trust("holdTitle"), trust("holdText")],
            [trust("payTitle"), trust("payText")],
            [trust("cancelTitle"), trust("cancelText")],
          ].map(([title, text]) => (
            <div key={title}>
              <p className="text-sm font-bold">{title}</p>
              <p className="mt-1 text-sm text-[var(--muted)]">{text}</p>
            </div>
          ))}
        </div>
      </section>

      <section className="px-6 py-14">
        <div className="mx-auto max-w-6xl">
          <div className="mb-6 flex items-baseline justify-between">
            <h2 className="text-2xl font-extrabold tracking-tight">{featured("title")}</h2>
            <span className="text-sm font-semibold text-[var(--brand)]">{featured("all")} →</span>
          </div>
          <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
            {ITEMS.map((item) => (
              <Card key={item.title}>
                <div className="flex aspect-[4/3] items-center justify-center bg-gradient-to-br from-[#2f4a43] to-[#6f8f7f]">
                  <Badge>{item.tag}</Badge>
                </div>
                <div className="p-4">
                  <h3 className="font-bold">{item.title}</h3>
                  <p className="mt-1 text-sm text-[var(--muted)]">{item.meta}</p>
                  <p className="mt-3 font-extrabold">{item.price} <span className="text-xs font-semibold text-[var(--muted)]">/ gün</span></p>
                </div>
              </Card>
            ))}
          </div>
        </div>
      </section>

      <section id="how" className="border-y border-[var(--line)] bg-[#f2ede4] px-6 py-14">
        <div className="mx-auto max-w-6xl">
          <h2 className="text-2xl font-extrabold tracking-tight">{how("title")}</h2>
          <ol className="mt-8 grid gap-8 md:grid-cols-3">
            {[
              [how("step1Title"), how("step1Text"), "1"],
              [how("step2Title"), how("step2Text"), "2"],
              [how("step3Title"), how("step3Text"), "3"],
            ].map(([title, text, n]) => (
              <li key={title}>
                <span className="flex h-8 w-8 items-center justify-center rounded-full bg-[var(--ink)] text-sm font-bold text-white">{n}</span>
                <h3 className="mt-3 font-bold">{title}</h3>
                <p className="mt-1 text-sm text-[var(--muted)]">{text}</p>
              </li>
            ))}
          </ol>
        </div>
      </section>

      <section id="vendor" className="px-6 pb-16 pt-6">
        <div className="mx-auto flex max-w-6xl flex-col items-start justify-between gap-6 rounded-3xl bg-[var(--brand-dark)] px-10 py-10 text-white md:flex-row md:items-center">
          <div>
            <h2 className="text-2xl font-extrabold">{cta("title")}</h2>
            <p className="mt-2 max-w-xl text-sm text-[#c9ded7]">{cta("text")}</p>
          </div>
          <button className="rounded-xl bg-[var(--amber)] px-5 py-3 text-sm font-bold text-[#241a06]">{cta("button")}</button>
        </div>
      </section>
    </>
  );
}
