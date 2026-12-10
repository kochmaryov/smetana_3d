---
name: smetana-release
description: Релизная механика smetana — гейты, публикация, SBOM, офлайн-аудит, установщики и версии. Использовать перед релизом, тегом и при правках deploy/.
---

# Релиз smetana

## Порядок гейтов

1. `dotnet test SmetaNA.slnx -c Release` — весь сьют (на 2026-12-09: 1309 тестов).
2. Смоук: `deploy/smoke.ps1` (`--smoke 5`, отчёт `[SMOKE] result=PASS`).
3. Замеры DoD — `docs/dod-measurements.md`; на эталонной машине (8 ГБ RAM / Intel UHD 620) они **не сделаны**.
4. Ручные ворота: задача 4.6 (PrusaSlicer + Cura, 18 проверок) и 6.6 (5 школьников). Их закрывает владелец, не агент.

## Артефакты

| Что | Как |
|---|---|
| Публикация win-x64 / linux-x64 | `deploy/publish.ps1 -RequireNatives` (self-contained, R2R, без trimming) |
| SBOM | `deploy/new-sbom.ps1` → `artifacts/sbom/` |
| Офлайн-аудит | `deploy/verify-offline.ps1` |
| Установщик Windows | `deploy/windows/build-installer.ps1` (Inno Setup 6.3+, per-user) |
| deb | `deploy/linux/build-deb.sh` (собирать на glibc 2.35) |
| Пакеты обновления | `deploy/windows/build-update-package.ps1` |

Нативные библиотеки (Manifold 3.5.4, lib3mf 2.5.0) в git не коммитятся — раскладка `runtimes/<rid>/native/`.

## Версии и ветки

- Версия — `Directory.Build.props` (`<Version>`, сейчас 0.1.2-beta); для релиза переопределяется `-p:Version=`, тег `v<версия>`.
- Ветка — `release/0.1.0-beta`, релизные правки идут PR.
- Лицензирование, ключи, оплата **исключены** (внутренний продукт, 2026-10-27). Проект `SmetaNA.Licensing` остаётся в решении: не удалять и не подключать к UI без координатора.

## Запрещено

- Менять версию без решения владельца.
- Коммитить `artifacts/` и нативные бинарники.
- Объявлять бету/релиз достигнутым: бета снята 2026-11-24, блокер — задача 4.6.
