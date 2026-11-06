"use client";

import { useState } from "react";
import { useRouter } from "next/navigation";
import { useTranslations } from "next-intl";

/**
 * AC-6 (P14/D-P14-5): listeden iptal. Mevcut BFF `POST /api/bookings/{id}/cancel`
 * kullanılır (Origin/CSRF ve refresh orada); başarıda sunucu bileşeni tazelenir.
 */
export function BookingCancelButton({ bookingId }: { bookingId: string }) {
  const t = useTranslations("bookings");
  const router = useRouter();
  const [pending, setPending] = useState(false);
  const [failed, setFailed] = useState(false);

  async function handleCancel() {
    setPending(true);
    setFailed(false);

    try {
      const response = await fetch(
        `/api/bookings/${encodeURIComponent(bookingId)}/cancel`,
        { method: "POST" },
      );

      if (!response.ok) {
        setFailed(true);
        return;
      }

      router.refresh();
    } catch {
      setFailed(true);
    } finally {
      setPending(false);
    }
  }

  return (
    <div className="flex flex-col items-start gap-1 sm:items-end">
      <button
        type="button"
        onClick={handleCancel}
        disabled={pending}
        data-booking-cancel={bookingId}
        className="rounded-xl border border-red-200 bg-white px-3 py-2 text-xs font-semibold text-red-700 disabled:opacity-60"
      >
        {pending ? t("cancelling") : t("cancel")}
      </button>

      {failed ? (
        <p role="alert" className="text-xs text-red-700">
          {t("cancelError")}
        </p>
      ) : null}
    </div>
  );
}
