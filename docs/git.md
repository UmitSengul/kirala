# Git ve Teslim

## Branch
`feature/<spec-no>-<kısa-ad>` · `fix/<konu>` · `docs/<konu>`. **Spec'siz feature branch yok.**

## Commit
Conventional Commits + plan atfı:
```
feat(availability): hold TTL kontrolü [plan 0001/3]
fix(booking): 409 yerine 500 dönmesi [plan 0003/5]
```
- Bir commit = bir mantıksal adım.
- "Faz sonu tek commit" yasak (izlenebilirlik kaybı).
- Commit mesajını ajan yazar, insan onaylar.

## PR
- Şablon: spec linki, özet, kriter↔test tablosu, kanıt, docs etkisi, riskler.
- Yeşil CI olmadan merge yok.
- Squash-merge; `main` korumalı.

## Yasaklar
`main`'e doğrudan commit · force push · history silme · test silme/skip · onaysız migration.
Geri alma = `git revert` (AP-11).

## Tag
`bolum-03-temel`, `p0-tamam`, `p1-catalog` gibi anlamlı etiketler; `latest` yok.
