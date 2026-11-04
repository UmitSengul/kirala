"use client";

import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";

export default function NotFound() {
  const t = useTranslations("states");

  return (
    <section className="px-6 py-20">
      <div className="mx-auto max-w-3xl rounded-2xl border border-dashed border-[var(--line)] bg-white p-10 text-center">
        <p className="text-lg font-bold">{t("notFoundTitle")}</p>
        <p className="mx-auto mt-2 max-w-md text-sm text-[var(--muted)]">
          {t("notFoundText")}
        </p>
        <Link
          href="/"
          className="mt-6 inline-block text-sm font-semibold text-[var(--brand)] hover:underline"
        >
          {t("backHome")}
        </Link>
      </div>
    </section>
  );
}
