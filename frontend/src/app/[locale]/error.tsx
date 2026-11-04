"use client";

import { useTranslations } from "next-intl";
import { ErrorState } from "@/components/ui/error-state";

export default function LocaleError({ reset }: { error: Error; reset: () => void }) {
  const t = useTranslations("states");

  return (
    <section className="px-6 py-20">
      <div className="mx-auto max-w-3xl">
        <ErrorState
          title={t("errorTitle")}
          text={t("errorText")}
          retry={t("retry")}
          onRetry={reset}
        />
      </div>
    </section>
  );
}
