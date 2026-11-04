# Kurtarma Rampaları (AP) Kataloğu

> Bu katalog **kod çözümü** içindir. AP'nin tam promptunu Takım Yöneticisi çalıştırır. Bir AP tetiklendiğini düşünüyorsan kodunu söyle ve yöneticiden promptu iste.

## Kural 0 — Şüphedeysen dur ve sor
Belirsizlik, çelişki veya yıkıcı işlem varsa **rastgele deneme yapma, varsayma, ilerleme**. En fazla 3 soru sor; seçenekleri bedelleriyle ve önerinle getir. Karar insanda.

| Kod | Durum | Temel kural |
|---|---|---|
| AP-01 | Derleme/çalışma zamanı hatası | Önce teşhis, sonra tek düzeltme; semptom susturma yasak |
| AP-02 | Test kırmızı | Önce karar: kod mu, test mi, spec mi; assert zayıflatma/silme/skip yasak |
| AP-03 | Flaky test | Deterministikleştir; skip/retry yasak; kanıt: art arda 5 yeşil |
| AP-04 | Düzeltme regresyon yarattı | Önce geri al, yeşile dön; dar düzeltme + kalıcı regresyon testi |
| AP-05 | "Araştırılacak" bulgu | Düzeltme değil minimal repro; repro yoksa gerekçeli kapanış |
| AP-06 | Tur sınırı aşıldı | DUR; kök neden spec'te mi planda mı — yalnız analiz, kod yok |
| AP-07 | Plan dışına çıkıldı | Sapma listesi; onaysız değişiklik geri alınır |
| AP-08 | İş ortasında spec değişti | Önce spec güncellenir → delta plan → onay |
| AP-09 | Bağlam bulanıklaştı | Durum dosyası + oturum devri; kanıtsız "tamamlandı" yazılmaz |
| AP-10 | Belirsizlik / docs-kod çelişkisi | VARSAYMA; seçenekleri bedelleriyle getir, yöneticiye sor |
| AP-11 | Güvenli geri alma | `git revert`; history silme/force push yasak; migration risk raporu |
| AP-12 | Performans hedefi tutmadı | Önce ölç, tek optimizasyon, aynı yöntemle yeniden ölç |

## AP–oturum eşlemesi
- AP-01/02/04/06/07/08/10/11/12 → A (Developer)
- AP-05 → B (QA)
- AP-03 → A düzeltir, B "5 yeşil" kanıtını doğrular
- AP-09 → A'dan yeni A'ya devir

## Ortak koruma
Test silme/zayıflatma/skip yasak · yalnız ilgili dosyalara dokunulur · her düzeltme test kanıtıyla döner · docs/spec senkron kalır.
