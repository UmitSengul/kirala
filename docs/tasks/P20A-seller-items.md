# P20-A — Satıcı ürün yönetimi

> Spec: `specs/0025-seller-items.md` (rev 1) · Plan: `specs/plans/0025-plan.md` (D-P25-*)
> Rol: **Developer** · Dal: `p20a-seller-items` · Yazma izni: `src/`, `tests/`, `frontend/`,
> `scripts/`, `deploy/compose/compose.yaml` (yalnız catalog env/volume), `infra/nginx` **hayır**.

## 1. Bağlam
Bugün Catalog salt okunur; `vendor` rolü yok. Bu paket satıcıya kendi ürünlerini yönetme yeteneği
verir (create/update/soft-delete), Search'ü `item.deleted` ile tutarlı tutar ve `/[locale]/seller`
panelini ekler. **Lead tarafından zaten yapıldı** (dokunma): `specs/0025-*.md`,
`specs/plans/0025-plan.md`, `docs/tasks/P20A-seller-items.md`, `docs/contracts/events/item-deleted.v1.json`,
`infra/keycloak/realm-kirala.json` (vendor rolü + `vendor@kirala.test`, sabit id
`aaaaaaaa-0000-0000-0000-000000000001`).

## 2. Yapılacak
1. **Catalog auth (AC-1/AC-2):** `Program.cs`'e `AddKiralaAuth(policies => policies.AddPolicy(
   AuthPolicies.Vendor, …RealmRoles vendor…))` + `AuthSetup.ValidateConfiguration`. Paylaşılan
   `Kirala.Auth`'a `AuthRoles.Vendor`, `AuthPolicies.Vendor` ekle. Yalnız `/api/vendor/*` korunur.
2. **Domain + endpoint'ler (AC-3…AC-7):** `Items/Item.cs`'e `DeletedAt`; migration
   `AddItemDeletedAt` (`timestamptz null`, index gerekmiyor); `Items/VendorItemsEndpoints.cs`:
   `GET/POST /api/vendor/items`, `PUT/DELETE /api/vendor/items/{id}`. Kurallar spec §4–§7:
   `title` 3–120 (trim), `amount` 0.01–1.000.000,00 + ≤2 ondalık, `currency` = pazarınki
   (`US/USD, DE/EUR, TR/TRY, RU/RUB`), `imageUrl` `/`|`https://` ve ≤300; `vendorId` = token `sub`;
   sahiplik ihlali 404 `item.not_found`. Public GET'lerde `deleted_at IS NULL` filtresi; public
   yanıt şeması değişmez.
3. **Olaylar (AC-3/AC-6/AC-7):** create/update → mevcut `item.upserted` aynı transaction'da; delete →
   yeni `item.deleted` v1 (`ItemDeletedEvent.cs`, zarf `eventId,type,schemaVersion,occurredAt,producer,
   traceId,payload{itemId,marketId,vendorId,deletedAt}`) aynı transaction'da. `CatalogOutboxSource`
   değişmez.
4. **Search tüketicisi (AC-8):** `SearchOptions.RoutingKey` varsayılanı `item.*` (yorumla); zarf
   `type`'ına göre dağıtan `ItemEventDispatcher : IConsumerHandler`; yeni `ItemDeletedHandler`
   (inbox → guard'lı `DeleteOne` (`Id` + `UpdatedAt <= deletedAt`) → inbox insert; duplicate →
   `ConsumerHandlingResult.Duplicate`); `ItemIndexStore.TryInsertInboxAsync` yeniden kullanılır,
   silme için `DeleteAsync` ekle. Bilinmeyen tip → hata (DLQ yolu), testle sabitlenir.
5. **Frontend (AC-9):** `Session`'a `roles` (access token payload `realm_access.roles`);
   `app/[locale]/seller/page.tsx` (oturum yok → giriş, rol yok → yetki paneli, vendor → liste);
   `components/seller/{item-form,item-row}.tsx` (client) + `lib/seller.ts` (sunucu: `fetchVendorItems`);
   BFF `app/api/seller/items/route.ts` (GET/POST) ve `app/api/seller/items/[id]/route.ts`
   (PUT/DELETE) — `proxy.ts` deseni: `sid` → yoksa 401, `Origin` kontrolü, `X-Market`, `Bearer`,
   Catalog yanıtını (`code`/`errors` dahil) aynen ilet, 401'de çerezi temizle.
   `site-header.tsx`'e yalnız `vendor` rolünde "Satıcı paneli" bağlantısı; `messages/{en,tr}.json`
   `seller` namespace (de/ru'ya da anahtar ekle — eksik anahtar build hatası veriyorsa kontrol et).
6. **Testler (AC-2…AC-8):** `tests/Catalog.Tests/Infrastructure/TestTokens.cs` (RS256, kopya —
   #47'ye not), `VendorAuthTests`, `VendorItemsTests`, `VendorValidationTests`, `VendorOwnershipTests`;
   `tests/Search.Tests/ItemDeletedHandlerTests`. Mevcut testler değişmez/zayıflamaz.
7. **Compose:** `catalog` servisine `Auth__Issuer/Issuers__0/1/CaPath/Audience: kirala-api` ve
   `deploy/certs:/certs:ro,Z` mount'u (booking/payment deseni).
8. **Smoke:** `scripts/seller-smoke.sh` (`kirala-smoke` direct grant + `vendor@kirala.test`):
   tokensız 401 → customer token 403 → vendor create 201 (public listede) → update 200 → delete 204 →
   public detay 404 → BFF `/api/seller/items` 401 (oturumsuz) → tekrar-delete 404. Çıktı `PASS/FAIL`.

## 3. Yapılmayacak
- `docs/`, `specs/`, `AGENTS.md`, `infra/keycloak/*`, `docs/contracts/*` düzenleme (lead yazdı).
- Komisyon/hakediş/payout (P20-B/C), görsel yükleme, kategori/stok, admin moderasyonu.
- Booking/Payment/Availability kaynak kodu; `item.upserted` sözleşmesi; public GET şeması.
- Test silme/skip/zayıflatma; kırmızıyı "geçsin diye" değiştirme.

## 4. Doğrulama (laptop)
```bash
DOTNET_CLI_HOME=<repo>/.dotnet-home NUGET_PACKAGES=<main>/.nuget-packages \
KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me' \
KIRALA_TEST_RABBIT='amqp://kirala:change_me@10.200.0.2:5672/' \
KIRALA_TEST_MONGO='mongodb://10.200.0.2:27017' dotnet test Kirala.slnx
cd frontend && npm run lint && npm run build
```
Canlı (lead koşar): desktop'a sync → catalog+search+web imajı (`--network=host`) → `compose up -d`
→ `keycloak-smoke.sh` (vendor kullanıcısı) → `seller-smoke.sh` → `/en/seller` + `/tr/seller`
ekran görüntüsü (vendor ve demo oturumu). **`dotnet test` ile canlı smoke'u aynı anda koşma (INC-51).**

## 5. Kanıt formatı
```
Değişen dosyalar:
AC↔test:
build: (0 warning)
test: (sayılar; önce 323)
smoke: (komut + PASS satırları)
Açık sorular/riskler:
```
