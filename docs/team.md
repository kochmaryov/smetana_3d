# Команда smetana

Реестр полос, границ владения и правил merge. Обновляется координатором.

## Полосы

| Полоса | Agent ID | Workspace | Worktree / ветка | Модель и режим | Зона |
|---|---|---|---|---|---|
| Координатор | `lead` (root) | `wks_70a294b611a88814` | `D:\projects\SmetaNA`, `chore/team-setup` | — | контракты, merge-гейт, релиз, общие файлы |
| M · mesh | `ed17e580-7386-4842-bd9f-1692c96aa55e` | `wks_5d2aeea1ee0cd93c` | `…\lane-mesh`, `lane/mesh` | v4-pro · build · max | `Core/Geometry`, `Core/Tools/{PushPull,Editing}` |
| U · ui | `b494392b-6a0e-4b23-9334-d0994bfc583f` | `wks_2c96ad165a6c0076` | `…\lane-ui`, `lane/ui` | v4-pro · build · high | `EditorUI` (кроме VM-контрактов), `Core/Inference` как потребитель |
| Q · qa | `b601f4c6-4ed1-46e0-85ec-342923f8a113` | `wks_1c775ec61c1c232f` | `…\lane-qa`, `lane/qa` | v4-pro · build · high | `deploy/qa`, слайсеры, `paseo.json`, CI smoke |

Полосы — субагенты координатора. В сайдбаре с видом **Tree Sidebar** они видны под строкой координатора с бейджами `lane-*`. В настройках пространства видны только агенты этого пространства — это нормально.

## Границы и горячие файлы

- `MainWindowViewModel`, `ProjectTabViewModel`, `MainWindow.axaml`, `SmetaNA.slnx`, `*.csproj`, `Directory.Build.props` — только координатор.
- `ViewportView.axaml(.cs)` — общий для M и U; один PR за раз, очередь через координатора.
- `Core/Tools` — зона M (включая Shift-фиксацию R-21). U оставляет статус-строку и подсказки.
- Контракты заморожены: `ITool`, `ToolContext`, `SnapRequest`/`SnapResult`, public API `MeshEditOps`, схема проекта.

## Правила работы

1. Каждая полоса — своя ветка от `chore/team-setup`; коммиты локальные, push и PR — только по решению владельца.
2. Перед merge: `dotnet test SmetaNA.slnx -c Debug` (1309) и `deploy/smoke.ps1 -Seconds 5` — PASS.
3. Маленькие PR, один merge-гейт у координатора; после merge — полный сьют.
4. Строки только через resx, цвета только через токены, продуктовый код — через `IEditCommand`.
5. Навыки: `.agents/skills/smetana-{core,inference,ui,formats,release}`; скрипты — `paseo.json`.

## Инструменты Paseo

- `smetana-qa` — `/build`, `/test`, `/smoke`, `/qa`, экран ворот релиза.
- `tree-sidebar` — дерево полос, включён.
- `fresh-worktrees` — fast-forward базы перед branch-off.
- `better-diff` — review изменений лейна против базы.
- `paseo-files` — панель файлов и markdown.

## Текущая волна

Волна 0 закрыта (2026-12-10): Q поставил слайсеры и харнесс 4.6, M — design-ревью разрезания граней, U — инвентаризацию §6.6. Продуктовый код не менялся.

### Итог волны 0

| Задача | Результат |
|---|---|
| M | `docs/plans/face-splitting.design.md`: `PlanSplitFace` + новая ветка push/pull, 6 тестов-эталонов, 5 PR ≈ 1,5–2 недели |
| U | `docs/plans/snap-settings.inventory.md`: 5 из 12 параметров §6.6 отсутствуют, хранение в `%APPDATA%/SmetaNA/settings/inference.json`, Shift-фиксация передана M |
| Q | `deploy/qa/slice.ps1` + профиль + README: PrusaSlicer 2.8.1 — 9/9 OK; CuraEngine 5.14.1 — 9/9 blocked (standalone без resolved-settings и 3MF) |
| Координатор | `docs/team.md`, advisory-смоук в CI, merge-гейт: 1309 тестов и смоук PASS |

Следующий шаг — волна 1 (в работе): M реализует PR1–PR2 разрезания граней, U — шаги 1–2 настроек §6.6, Q — Cura headless и профиль MK3S в PrusaSlicer.

