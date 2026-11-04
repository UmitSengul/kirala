# Frontend Standardı

## Yığın
Next.js (App Router) · TypeScript · Tailwind · shadcn/ui · TanStack Query · Auth.js (Keycloak) · `@microsoft/signalr` · `next-intl`.

## Yapı
```
frontend/src/
  app/[locale]/...        sayfalar
  features/<feature>/     ekran + hook
  shared/ui/              Button, Card, Badge, EmptyState, ErrorState, Skeleton
  shared/api/             tek client + üretilmiş tipler
  shared/i18n/            mesaj katalogları
```

## Kurallar
- Dil yolu `/[locale]`; pazar alt alan adından. İki seçici **ayrı** kontrol.
- Tüm istekler tek client'tan; URL bileşene gömülmez.
- DTO'lar OpenAPI'dan üretilir (`openapi-typescript`); elle tip yok.
- Üç durum zorunlu: skeleton / boş / hata (Türkçe, eylem önerili).
- Teknik hata metni sızmaz; `code` → çeviri.
- Tasarım token'ları tek dosyada; bileşende hex/px sabiti yasak.
- Erişilebilirlik: semantik HTML, etiketli form, klavye, kontrast.
- Para/tarih `Intl`; çevrim gösterimi yok.
- 409'da iyimser güncelleme geri alınır; kullanıcıya açıklama.

## Kalite kapıları
`typecheck` · `lint` · `build` · `vitest` · Playwright smoke · bundle bütçesi.
