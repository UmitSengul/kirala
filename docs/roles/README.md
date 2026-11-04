# Rol Sistemi

Rol = oturum. Aynı araçta iki pencere yeter; ajan değiştirmek gerekmez.

| Oturum | Rol | Yapar | Yapamaz |
|---|---|---|---|
| **A** | Analist + Developer | Spec, plan, build, düzeltme | Kendi işini denetlemek |
| **B** | QA / Security | Review, test koşumu, kanıt | **Kod yazmak**, dosya değiştirmek |
| **C** | Ekip (P7) | Planner/Developer/Reviewer/Security/Test | İnsan checkpoint'lerini atlamak |

## Üstlenme kalıbı
> "Rolün: QA. `docs/roles/qa.md` oku; `<spec>` + diff için kimliğini üstlen. Bana kim olduğunu ve NE YAPAMAYACAĞINI iki cümleyle söyle."

Cevapta yasak yoksa (QA "kod yazamam" demiyorsa) göreve başlatma.

## Ortak kurallar
- `AGENTS.md` okunur; kanıtsız iddia yok.
- Belirsizlikte **Kural 0**: dur ve sor (en fazla 3 soru).
- Öneri kuralı: soru/bulgu/seçenek, öneri + gerekçe ile gelir; karar insanda.
- Docs/spec ajan tarafından değiştirilmez.
- Her oturum sonunda `docs/agent-log/` girdisi.

## Beş kural
1. Her yeni spec → yeni A.
2. Her review → temiz B.
3. Düzeltme A'da, kanıt B'de.
4. Bağlam bulanırsa durum dosyası + yeni A (AP-09).
5. Minimal repro B'de koşar.
