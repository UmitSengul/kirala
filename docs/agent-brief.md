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
