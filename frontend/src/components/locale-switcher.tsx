"use client";

import { useLocale } from "next-intl";
import { usePathname, useRouter } from "@/i18n/navigation";
import { routing, type Locale } from "@/i18n/routing";

const LABELS: Record<Locale, string> = {
  en: "English",
  de: "Deutsch",
  tr: "Türkçe",
  ru: "Русский",
};

export function LocaleSwitcher() {
  const locale = useLocale() as Locale;
  const pathname = usePathname();
  const router = useRouter();

  return (
    <label className="flex items-center gap-1 rounded-xl border border-[var(--line)] bg-white px-2 py-1 text-sm">
      <span aria-hidden>🌐</span>
      <span className="sr-only">Language</span>
      <select
        value={locale}
        onChange={(event) => router.replace(pathname, { locale: event.target.value as Locale })}
        className="bg-transparent py-1 text-sm outline-none"
      >
        {routing.locales.map((item) => (
          <option key={item} value={item}>
            {LABELS[item]}
          </option>
        ))}
      </select>
    </label>
  );
}
