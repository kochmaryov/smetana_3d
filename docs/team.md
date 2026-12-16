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

- Профили агентов (`smetana-orchestrator`, `-mesh`, `-ui`, `-qa`, `-reviewer`) — [`docs/agent-profiles.md`](agent-profiles.md): готовые промпты и настройки для нового чата.
- `repo-onboarding` — глобальный плагин: новым интерактивным агентам подмешивает `.paseo/onboarding.md` из репозитория; `context-handoff` — `/handoff` при ≥85% контекста.
- `smetana-qa` — `/build`, `/test`, `/smoke`, `/qa`, экран ворот релиза.
- `tree-sidebar` — дерево полос, включён.
- `fresh-worktrees` — fast-forward базы перед branch-off.
- `better-diff` — review изменений лейна против базы.
- `paseo-files` — панель файлов и markdown.

## Волны

### Волна 0 — закрыта 2026-12-10

Продуктовый код не менялся.

| Задача | Результат |
|---|---|
| M | `docs/plans/face-splitting.design.md`: `PlanSplitFace` + новая ветка push/pull, 6 тестов-эталонов, 5 PR ≈ 1,5–2 недели |
| U | `docs/plans/snap-settings.inventory.md`: 5 из 12 параметров §6.6 отсутствуют, хранение в `%APPDATA%/SmetaNA/settings/inference.json`, Shift-фиксация передана M |
| Q | `deploy/qa/slice.ps1` + профиль + README: PrusaSlicer 2.8.1 — 9/9 OK; CuraEngine 5.14.1 — 9/9 blocked (standalone без resolved-settings и 3MF) |
| Координатор | `docs/team.md`, advisory-смоук в CI, merge-гейт: 1309 тестов и смоук PASS |

### Волна 1 — закрыта 2026-12-10

| Задача | Результат |
|---|---|
| M | PR1 `5060754`: `PlanSplitFace`/`Apply`/`Revert`, триангуляция ободка, материал, undo-тождество. PR2 `ed44a14`: посадка на рёбра/вершины, region-декомпозиция ободка. +14 тестов, Core 597 |
| U | Шаг 1 `1055d33`: поля `AngleSnappingEnabled`, `AnglePrecisionDeg`, `GridPlaneEnabled`, `HysteresisMs`, `DwellPriorityMs` + персистентность. Шаг 2 `b05e571`: диалог «Привязки», меню, 24 ключа RU/EN. +8 тестов, EditorUI 318 |
| Q | `b1e19b3`: профиль `Original Prusa i3 MK3S & MK3S+` подключён, Prusa 9/9 OK. Cura headless невозможен — ручной прогон владельца |
| Координатор | Merge-гейт: 1331 тест и смоук PASS |

### Волна 2 — закрыта 2026-12-10

S1-стакан строится инструментами на цельном брусе.

| Задача | Результат |
|---|---|
| M | PR3 `19d84fd`: `AddDrawingShapeCommand` разрезает грань, fallback на проволоку при неудаче. PR4 `ea14d39`: `ExtrudeCavityCommand` + третья ветка `PushPullTool.Commit`. PR5 `d3fa7fd`: S1-бенчмарк без `CupBlank`. Core 605 |
| U | Шаг 4 `a7d1e51`: плоскость snap-сетки в GL-вьюпорте (VBO, токен темы), +2 теста (Rendering 108). Шаг 3 откачен: `SnapRequest`/`ToolContext` заморожены |
| Координатор | Merge-гейт: 1341 тест и смоук PASS |

**S1:** бортик → разрез, полость −75 мм → объём 100 500 мм³, стенки вертикальные, дно Z=5, ободок Z=80, undo возвращает брус; бенчмарк ≈180 мс при бюджете 2000 мс.

**Решение по контракту (координатор, 2026-12-10):** шаг 3 (Angle Snapping) и шаг 5 (dwell/«сквозь контейнеры») требуют канала настроек в движок. Утверждается аддитивное расширение `SnapRequest` двумя `init`-полями с дефолтами: `AngleSnappingEnabled` (false) и `AnglePrecisionDeg` (default из `InferenceSettings`); заполнение — в `ToolContext.BuildSnapRequest`. Поведение по умолчанию не меняется, это фиксируется тестом. Альтернатива с глобальным состоянием в `InferenceEngine` отклонена.

### Волна 2.1 — Cura автоматизирован (2026-12-10)

Q `fea001c`: `CuraEngine` принимает `fdmprinter.def.json` напрямую; харнесс итеративно досочиняет отсутствующие вычисляемые настройки (`roofing_layer_count`, `flooring_layer_count`) и пишет их в `resolvedSettings`.

Результат 18 проверок: **15 ok / 3 blocked**. PrusaSlicer (MK3S) — 9/9; CuraEngine 5.14.1 — 6/9 (STL/OBJ всех трёх моделей), 3MF не поддерживается standalone-движком.

Ограничение: Cura режет на дефолтном `fdmprinter`, а не на профиле принтера; `dimensionsVerified=false` (bbox G-code включает skirt/brim). Это smoke-проверка «слайсер принимает файл и режет», а не доказательство качества печати.

### Волна 3 — закрыта 2026-12-10

| Задача | Результат |
|---|---|
| M | `bc12982` перф: рисование по грани на 50k — 3481→58 мс, S1 180→78 мс, push/pull 500k 44 мс (не хуже); `f4ec733` edge cases (касание границы, вложенные контуры, контур=кольцо); `d9966c3` fuzz 100 итераций. +9 тестов |
| U | `c4fdcd1` Angle Snapping, dwell/гистерезис, «сквозь контейнеры»; `cdbf23e` активный контекст видим при выключенном фильтре. +14 тестов |
| Координатор | Merge-гейт: 1364 теста и смоук PASS |

**Контракт:** `SnapRequest` расширен аддитивно пятью `init`-полями с дефолтами (`AngleSnappingEnabled=false`, `AnglePrecisionDeg`, `HysteresisMs`, `DwellPriorityMs`, `AllowInsideContainers=true`); добавлено `ToolContext.ActiveContextNode`, его выставляет `ProjectTabViewModel` по выбранному объекту (до подключения `EditingContext`).

**Долг:** glue-scope на 500k ≈ 44 мс при DoD 16 мс — O(N)-склейка по всем вершинам, отдельная задача §9 п.2; новый код волн 1–3 её не усугубляет.

### Волна 4 — закрыта 2026-12-10

| Задача | Результат |
|---|---|
| M | `68e355e` `GlueGrid`: равномерная хеш-решётка (ячейка = допуск) + инкрементальная синхронизация Apply/Revert, `MeshVertex.PositionVersion`. 500k Debug: медиана 43,8→0,013 мс, p95 55,7→0,022 мс; Release 0,011 мс. Многомешевый glue-scope — по-прежнему полный скан |
| U | S13 `2b8b07d`: AutomationProperties для маркеров/подписей привязок. R-38 `b3b8c0b`: `GuideNode`, `RouletteTool` (2 клика/Enter/Esc/Delete/VCB), привязка «на линии» через существующий `SnapGuide`, палитра/клавиша T. Остаток — `docs/plans/guides-followup.md` |
| Координатор | `fix(core)`: GlueGrid перестраивается при смене допуска (сверка `CellSize`). Merge-гейт: 1372 теста и смоук PASS |

**Плагин `context-handoff`** (`D:\projects\paseo-context-handoff`): hook `agent.turn.after` читает `lastUsage` и при ≥85% создаёт агента в том же workspace с брифом (ветка, коммиты, последний ответ, путь к `docs/team.md`); `/handoff` — ручной запуск; один handoff на agentId. Область ограничена `workspaceRoots` (SmetaNA + её worktree). Инцидент при настройке: на пороге 1% плагин сработал в чужом workspace (`D:\YandexDisk\...\3d`) и создал там `SketchUP\план-21-занятий.md` — файл оставлен, плагин ограничен по путям.

### Волна 5 — закрыта 2026-12-10

| Задача | Результат |
|---|---|
| M | `8947d09` многомешевый GlueGrid: `GlueScopeGroups`, групповой путь `PlanMove`, порядковые номера записей. 2×250k: 31,6→0,026 мс (p95 0,033); одномешевый 500k 0,017 мс; S1 55 мс; 640 тестов |
| U | Все 6 пунктов R-38: `e6984a2` постоянная пунктирная отрисовка + `ProtractorTool` (VCB угла, Shift+T); `2b3b3ed` сериализация guide в проект + guide в инстансах + тесты; `b75e646` «Показать направляющие». Core 641, Formats 205 |
| Координатор | Merge-гейт: 1383 теста и смоук PASS |

**Остаток:** угловая направляющая рисуется той же линией, что и линейка (без дуги транспортира); наведение на 500k ≈136 мс — отдельная статья (пикинг граней), не бюджет склейки.

### Волна 6 — закрыта 2026-12-10

| Задача | Результат |
|---|---|
| M | `4063971` `FaceBvh` (LBVH по AABB граней) + `TopologyVersion` в `HalfEdgeMesh`; наведение на 500k: 131,9→0,094 мс, p95 173,4→0,099; пик 0,055 мс; эквивалентность полному перебору на 60 сценах; Core 650 |
| Q | publish win-x64: 29,4 с, 250 файлов, 236,1 МБ, нативы на месте, смоук опубликованного exe PASS. SBOM: 36 компонентов, 0 нарушений. Офлайн-аудит: 0 сетевых API. Linux publish заблокирован сетью (NU1301) и отсутствием linux-нативов; установщик — нет ISCC |
| Координатор | Merge-гейт: 1388 тестов и смоук PASS |

### Волна 7 — закрыта 2026-12-10

| Задача | Результат |
|---|---|
| Q | Inno Setup 6.7.4 per-user (`%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe`); publish win-x64 13,4 с; установщик `SmetaNA-0.1.2-beta-win-x64.exe` 58,4 МБ собран за 42,7 с; SHA256 совпал с `SHA256SUMS-win64.txt`; VersionInfo 0.1.2; тихая установка → смоук PASS → удаление чистое; правок не потребовалось |

**Остаток релиза (актуально на волну 10):** код-сигнинг (нужен сертификат), проверка GL на реальном Linux-дисплее, обновление `docs/dod-measurements.md` §2/§9 новыми числами (0,026/0,094/55 мс) — владелец. Пошаговая инструкция ручной приёмки — [`docs/manual-acceptance.md`](manual-acceptance.md).

### Волна 8 — закрыта 2026-12-10

| Задача | Результат |
|---|---|
| U | `edd7e69` иконка: изометрический куб `#E8A33D` на `#171B21`, multi-size `.ico` (16–256), генератор `tools/generate-app-icon.ps1`, `ApplicationIcon` + `AvaloniaResource` + `Window.Icon` + `SetupIconFile`. Установщик пересобран с иконкой: 61 264 077 Б, SHA256 `8cf879b0…7d64a1`; иконка извлечена из exe и установщика (не дефолтная) |
| Q | `4798fff` Linux deb: `smetana_0.1.2-beta_amd64.deb` 46 532 310 Б, SHA256 `c82b5992…c1d67522`; фиксы `build-deb.sh` — LF для `.sh/.desktop` (ломался shebang), нормализация прав (dpkg ругался на 0777), `libicu` в Depends. **Manifold в deb нет**: .so можно собрать только на Linux (cmake/g++), WSL без sudo/Docker, glibc 26.04 ≠ 22.04 |
| Координатор | Merge-гейт: 1388 тестов и смоук PASS; артефакты скопированы в `artifacts/installers` |

**Остаток:** Linux-дебиан не готов к поставке без `libmanifoldc.so` — нужен `ubuntu:22.04` (Docker Desktop/CI). Код-сигнинг, 4.6 и DoD — на владельце.

### Волна 9 — закрыта 2026-12-10

| Задача | Результат |
|---|---|
| Q | Docker 29.9.1, `ubuntu:22.04` (glibc 2.35): Manifold 3.5.4 `libmanifoldc.so` 778 КБ + `libmanifold.so`/`.so.3` 7,3 МБ; publish linux-x64 13,2 с (250 файлов, 168 МБ); deb `smetana_0.1.2-beta_amd64.deb` 49 288 866 Б, SHA256 `48966218…dbcbff8f`; нативы в `usr/lib/smetana` и `runtimes/linux-x64/native/`; glibc max 2.14/2.34 ≤ 2.35; `libicu70|74|78` в Depends |

**Остаток Linux:** `dpkg -i` и GUI-смоук не проверены (нужен root и X — можно в контейнере `ubuntu:22.04` + xvfb); код-сигнинг `.deb`; в linux-срез попадает лишний `runtimes/win-x64/native/lib3mf.dll` (косметика, 2,5 МБ).

**Проверка установки в контейнере `ubuntu:22.04`:** `dpkg -i` exit 0, `dpkg -s` — `install ok installed`; `/usr/bin/smetana`, `/usr/lib/smetana/SmetaNA.EditorUI`, `.desktop`, нативы в `usr/lib/smetana` и `runtimes/linux-x64/native` — на месте; `dpkg -r` — exit 0, удалено чисто. `--smoke` под Xvfb: GL-вьюпорт `result=FAIL` (ANGLE/EGL без GPU в headless), остальные проверки (`DRAWING`, `TUTORIAL`, `LICENSE`, `wired`) — PASS. GL-смоук остаётся на реальном Linux-дисплее.

### Волна 10 — упаковка Linux (2026-12-10)

| Задача | Результат |
|---|---|
| Координатор | `ArrangeNativeRuntimes` в `SmetaNA.EditorUI.csproj`: после `Publish` нативы раскладываются строго под целевой RID, чужие удаляются (linux-срез без `win-x64/lib3mf.dll` и `manifold*.dll`, win-срез без `.so`); `SmetaNA.Formats.csproj` копирует натив только для своего RID/ОС. Проверено: linux publish — `.so` в корне и `runtimes/linux-x64/native`, без win; win publish — `.dll` в обоих местах, без `.so` |
| CI | Новый job `package-linux` на `ubuntu-22.04` (glibc 2.35): нативы → publish → assert «нет win-нативов» → `build-deb.sh` → upload artifact `smetana-deb` |
| Проверка | deb пересобран из чистого среза: 48 664 120 Б, SHA256 `bf8c80e5…facc03c4`; `dpkg-deb -c` без `win-x64`, нативы в корне и `runtimes/linux-x64/native`; 1388 тестов PASS |

**Остаток:** job проверится на первом PR/пуше; установка deb в контейнере проверена на предыдущей сборке (набор нативов тот же), GL-смоук — на реальном Linux.

**PR #4 и CI (2026-12-10):** ветка `chore/team-setup` запушена, PR #4 в `release/0.1.0-beta`. Все три job зелёные: `build (windows-latest)` (build/test/smoke advisory), `build (ubuntu-latest)`, `package-linux` (2 м 15 с, artifact `smetana-deb`). CI-deb: 49 629 366 Б, SHA256 `76526213…4e6848`; `dpkg-deb -c` без `win-x64`, нативы в корне и `runtimes/linux-x64/native`, `Depends` с `libc6 (>= 2.35)` и `libicu70|74|78`. Артефакт скачан и заменил локальный в `artifacts/installers`. Замечание CI: `actions/checkout@v4`, `setup-dotnet@v4`, `upload-artifact@v4` — Node 20 deprecated (advisory).









