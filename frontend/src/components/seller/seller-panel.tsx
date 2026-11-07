"use client";

import { useState } from "react";
import { useRouter } from "next/navigation";
import { useTranslations } from "next-intl";
import { ItemForm } from "@/components/seller/item-form";
import { ItemRow } from "@/components/seller/item-row";
import type { SellerItem } from "@/lib/seller";

type SavedKind = "created" | "updated" | "deleted";

/**
 * AC-9: satıcı panelinin etkileşimli bölümü. Başarılı create/update/delete sonrası RSC
 * `router.refresh()` ile tazelenir (liste Catalog'dan yeniden okunur).
 */
export function SellerPanel({
  items,
  market,
  currency,
  signInHref,
}: {
  items: SellerItem[];
  market: string;
  currency: string;
  signInHref: string;
}) {
  const t = useTranslations("seller");
  const router = useRouter();
  const [editing, setEditing] = useState<SellerItem | null>(null);
  const [message, setMessage] = useState<SavedKind | null>(null);

  function handleSaved(kind: SavedKind) {
    setMessage(kind);
    setEditing(null);
    router.refresh();
  }

  return (
    <div className="mt-8 grid gap-10">
      <section
        data-seller-form
        className="rounded-2xl border border-[var(--line)] bg-white p-5"
      >
        <h2 className="text-xl font-bold">
          {editing ? t("form.editTitle") : t("form.createTitle")}
        </h2>

        <ItemForm
          key={editing?.id ?? "create"}
          mode={editing ? "edit" : "create"}
          item={editing}
          market={market}
          currency={currency}
          signInHref={signInHref}
          onSaved={handleSaved}
          onCancel={editing ? () => setEditing(null) : undefined}
        />
      </section>

      <section>
        <div className="flex flex-wrap items-baseline justify-between gap-3">
          <h2 className="text-xl font-bold">{t("listTitle")}</h2>
          <p className="text-sm text-[var(--muted)]">
            {t("currencyNote", { currency })}
          </p>
        </div>

        {message ? (
          <p
            role="status"
            data-seller-message
            className="mt-4 rounded-xl border border-green-200 bg-green-50 px-4 py-3 text-sm text-green-900"
          >
            {t(message)}
          </p>
        ) : null}

        {items.length === 0 ? (
          <p
            data-seller-empty
            className="mt-6 rounded-2xl border border-dashed border-[var(--line)] bg-white p-10 text-center text-[var(--muted)]"
          >
            {t("empty")}
          </p>
        ) : (
          <ul data-seller-items className="mt-6 grid gap-3">
            {items.map((item) => (
              <ItemRow
                key={item.id}
                item={item}
                onEdit={() => {
                  setEditing(item);
                  setMessage(null);
                }}
                onDeleted={() => handleSaved("deleted")}
              />
            ))}
          </ul>
        )}
      </section>
    </div>
  );
}
