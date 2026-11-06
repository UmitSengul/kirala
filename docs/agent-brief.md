# Görev Paketi Şablonu

> Her ajan görevi bu şablonla verilir. Bir sayfayı geçmez; ayrıntı işaret edilir.

## 1. Rol ve kapsam
- **Rol:** Developer / QA / Security (tek seçim).
- **Görev:** `specs/<no>-*.md` dilimi.
- **Yazma izni:** yalnızca `<dizin>`.
- **Okuma:** `AGENTS.md`, bu dosya, spec, ilgili sözleşme, `docs/conventions.md`.

## 2. Yapılacak
1. Spec'i oku; AC'leri ve kapsam dışını not et.
2. Uygula.
3. Her AC için test yaz; sınır değerleri ekle.
4. Build + test çalıştır.
5. Raporla: dosyalar, AC↔test, komut çıktıları, açık sorular.

## 3. Yapılmayacak
- Kapsam dışı dosya, yeni paket, onaysız migration.
- `docs/`, `specs/`, `AGENTS.md` değiştirme.
- Test silme/skip/zayıflatma.
- Kırmızı testi "geçsin diye" değiştirme.

## 3.1 İmaj derleme (yalnız gerekirse)

Laptop'ta docker yok; imajlar desktop'ta derlenir ve Dockerfile **servis dizinindedir**, repo kökünde değil.
Paketlerde düz `docker build -t kirala-booking .` yazmayın (çalışmaz — borç #54); doğru biçim:

```bash
# desktop: ~/kirala, repo kökünden
docker build --network=host -f src/Services/Booking/Booking.Api/Dockerfile      -t kirala-booking .
docker build --network=host -f src/Services/Payment/Payment.Api/Dockerfile      -t kirala-payment .
docker build --network=host -f src/Services/Availability/Availability.Api/Dockerfile -t kirala-availability .
docker build --network=host -f src/Services/Catalog/Catalog.Api/Dockerfile      -t kirala-catalog .
docker build --network=host -f frontend/Dockerfile -t kirala-web frontend       # bağlam: frontend/
```
`--network=host` gerekir (INC-27/28); `frontend` imajında build bağlamı `frontend/` dizinidir. Runbook:
`docs/runbook.md` §"İmaj derleme".

## 4. Durma koşulları (Kural 0)
- Spec'te cevapsız davranış.
- Spec/plan literal ama ürün açısından yanlış görünüyorsa: **soru olarak sor**, risk listesine yazıp geçme (P2 dersi: "literal uyguladım" denen idempotency davranışı gerçek hataydı).
- İki kaynak çelişkisi.
- Yeni bağımlılık/altyapı ihtiyacı.
- Yıkıcı/geri alınamaz işlem.
Bu durumda **kod yazmayı durdur**, en fazla 3 soru sor.

## 5. Kanıt formatı
```
Değişen dosyalar:
AC↔test:
build:
test:
Açık sorular/riskler:
```
