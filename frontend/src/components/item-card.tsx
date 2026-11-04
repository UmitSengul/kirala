import Image from "next/image";
import { Badge } from "@/components/ui/badge";
import { Card } from "@/components/ui/card";
import type { Item } from "@/lib/catalog";

export function ItemCard({
  item,
  locale,
  perDay,
}: {
  item: Item;
  locale: string;
  perDay: string;
}) {
  const price = new Intl.NumberFormat(locale, {
    style: "currency",
    currency: item.price.currency,
  }).format(item.price.amount);

  return (
    <Card>
      <div className="relative flex aspect-[4/3] items-center justify-center bg-gradient-to-br from-[#2f4a43] to-[#6f8f7f]">
        {item.imageUrl ? (
          <Image
            src={item.imageUrl}
            alt={item.title}
            fill
            sizes="(max-width: 640px) 100vw, (max-width: 1024px) 50vw, 33vw"
            className="object-cover"
          />
        ) : null}
        <Badge className="absolute left-3 top-3">{item.price.currency}</Badge>
      </div>
      <div className="p-4">
        <h3 className="font-bold">{item.title}</h3>
        <p className="mt-3 font-extrabold" data-item-id={item.id}>
          {price}{" "}
          <span className="text-xs font-semibold text-[var(--muted)]">/ {perDay}</span>
        </p>
      </div>
    </Card>
  );
}
