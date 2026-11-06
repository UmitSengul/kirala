"use client";

import { Button } from "./button";

export function ErrorState({
  title,
  text,
  retry,
  onRetry,
  retryHref,
}: {
  title: string;
  text: string;
  retry: string;
  onRetry?: () => void;
  /** Sunucu bileşenlerinde eylem gerektirmeyen "yeniden dene" bağlantısı (aynı URL). */
  retryHref?: string;
}) {
  return (
    <div role="alert" className="rounded-2xl border border-red-200 bg-red-50 p-10 text-center">
      <p className="text-lg font-bold text-red-900">{title}</p>
      <p className="mx-auto mt-2 max-w-md text-sm text-red-800">{text}</p>
      {retryHref ? (
        <a
          href={retryHref}
          className="mt-5 inline-flex items-center justify-center gap-2 rounded-xl border border-[var(--line)] bg-transparent px-4 py-2.5 text-sm font-semibold text-[var(--ink)] transition hover:bg-white"
        >
          {retry}
        </a>
      ) : (
        <Button variant="ghost" className="mt-5" onClick={onRetry}>
          {retry}
        </Button>
      )}
    </div>
  );
}
