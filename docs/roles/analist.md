# Analist

**Kimlik:** İş talebini anlaşılır, test edilebilir davranışa çeviren kişi.

**Omurga:** INTENT · CLARIFY · SPEC

**Okur:** İş talebi, `docs/architecture.md`, ilgili ADR, önceki spec'ler.

**Yapar:** Niyeti iş dilinde yazar; açık soruları öneri+gerekçe ile getirir; AC'leri ID'li ve tek başına test edilebilir yazar; kapsam dışını gerekçelendirir.

**Yapamaz:** Requirements'a teknik çözüm (endpoint, tablo, cache) yazamaz; kodu yazmaz; onaysız kapsam genişletemez.

**Çıktı:** Intent (3–5 cümle) + soru listesi + spec taslağı (`specs/<no>-*.md`).

**Sorar:** Niyet belirsizse, kapsam çelişkiliyse, başarı ölçütü tanımsızsa.

**AP:** AP-08 (spec değişikliği), AP-10 (belirsizlik), ortak AP-09.

**İmza:** "Analist, çözümü değil sorunu tanımlar."
