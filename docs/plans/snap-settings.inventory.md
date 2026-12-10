# smetana — инвентаризация настроек привязок (§6.6) и план «диалог Привязки» — волна 0, полоса U

- **Статус:** документ-инвентаризация; продуктовый код не меняется.
- **Уточняет:** [inference-snaps.spec.md](../specs/inference-snaps.spec.md) §6.6, §15.2, §15.4 (P2); [tool-palette.spec.md](../specs/tool-palette.spec.md) §4 (диалог «Настройка панели» как образец).
- **Контекст владения:** полоса U = `SmetaNA.EditorUI`; `SmetaNA.Core` (в т.ч. `Core/Inference`, `Core/Tools`) — полоса M. Контракт `SnapRequest`/`SnapResult` заморожен (skill smetana-inference, п. 3 и 7).

---

## 1. Инвентаризация настроек §6.6

Источник значений по умолчанию — таблица §6.6 спеки; «где в коде» проверено по факту.

### 1.1 Уже есть в `InferenceSettings` (и сохранены в `inference.json`)

| Параметр | Тип | По умолч. | Диапазон | Где в коде |
|---|---|---|---|---|
| Толеранс привязки | `double` px | 8 | 2–40 (clamp в `Normalize()`) | `Core/Inference/InferenceSettings.cs` `TolerancePx`; `SnapRequest.DefaultTolerancePx=8`; пресеты меню 6/8/12 в `ProjectTabViewModel.TolerancePresets` |
| Показывать подписи | `bool` | true | — | `InferenceSettings.ShowLabels` → `ProjectTabViewModel.ShowSnapLabels` |
| Показ скрытой геометрии | `bool` | false | — | `InferenceSettings.ShowHiddenGeometry` → `ProjectTabViewModel.ShowHiddenGeometry` |
| Сетка (привязка) | `bool` | false | — | `InferenceSettings.GridEnabled` → `ProjectTabViewModel.GridSnapping` |
| Шаг сетки | `double` ед.сцены | 10 | пресеты 0,1/1/10/100/свой | `InferenceSettings.GridStep`; `ProjectTabViewModel.GridStepPresets` |
| Привязка к точности длины (Length Snapping) | `bool` + `double` | false; 0,1 | >0 | `InferenceSettings.LengthSnappingEnabled` / `LengthPrecision` → `ProjectTabViewModel.LengthSnapping` |
| Категории привязок | `SnapFilter` (flags) | `All` | флаги enum | `InferenceSettings.Categories`; `Core/Inference/SnapKinds.cs` `SnapFilter`; пресеты `ProjectTabViewModel.CategoryPresets` |

### 1.2 Отсутствуют (задача P2, §15.2 аудита) — добавить в `InferenceSettings`

| Параметр | Тип | По умолч. | Диапазон | Где сейчас (факт) |
|---|---|---|---|---|
| Показывать плоскость сетки | `bool` | «как у глобальной сетки вида» (выкл) | — | Нет. Сценовая сетка — отдельный `ProjectTabViewModel.ShowGrid` (рендер `Rendering/GridFactory.cs`); плоскость snap-сетки не рисуется (§9 «Рендер» не реализован). |
| Привязка сквозь контейнеры | `bool` | true | — | Нет ни в `InferenceSettings`, ни в `SnapRequest`. Снимок строится сквозь контейнеры всегда (`InferenceSceneBuilder`); выключателя нет. |
| Angle Snapping | `bool` (+точность угла) | false | — | Нет полностью. Аналог `LengthSnappingEnabled`/`LengthPrecision` (R-14.1) не сделан. |
| Гистерезис | `double` мс | 120 (спека) / **150 (код)** | 0–300 | Не в настройках; константа `SnapDefaults.DwellMs = 150` — `Core/Inference/SnapKinds.cs`, используется `InferenceEngine.ApplyHysteresis`. |
| Задержка приоритизации (dwell) | `double` мс | 250 | 0–600 | Не в настройках; `SnapDefaults.DwellPriorityMs = 250` и `DwellPriorityBonus = 50` — `InferenceEngine.ApplyDwellBoost`. |

Прочие связанные константы `SnapDefaults` (не настройки): `DwellToleranceFactor = 1.5`, `SwitchDistancePx = 2.0`, `HysteresisPriorityDelta = 100`.

> **Нюанс имен:** «гистерезис» в коде называется `DwellMs` (150), а «dwell-приоритизация» — `DwellPriorityMs` (250). В `InferenceSettings` вводить `HysteresisMs` и `DwellPriorityMs`, чтобы не пересекаться с `SnapDefaults.DwellMs`.

---

## 2. Хранение и миграция

- **Каталог:** `JsonToolLayoutStore.SettingsDirectory` = `%APPDATA%/SmetaNA/settings` (`EditorUI/ToolLayout/JsonToolLayoutStore.cs`, `AppData/Roaming`). Рядом: `tool-layout.json` и `inference.json`.
- **Факт на этой машине:** каталог `%APPDATA%/SmetaNA/settings` **ещё не существует** (ни одного файла) — приложение не запускалось с сохранением. Оба файла создаются при первом `Save` (`Directory.CreateDirectory` в сторах). Значит, «файл отсутствует» — штатное состояние, а не ошибка.
- **`EditorUI/Settings/InferenceSettingsStore.cs`:** `FileName = "inference.json"`, `CurrentVersion = 1`. `Load()`: файла нет / чтение упало (`IOException`/`UnauthorizedAccessException`/`JsonException`) / `Version > CurrentVersion` → `InferenceSettings.Default`; иначе десериализация + `.Normalize()`. `Save()`: normalize → `.tmp` → атомарный `File.Move(overwrite:true)`, ошибки записи глотаются.
- **Миграция при добавлении полей:** отдельного мигратора **нет** (в отличие от `ToolLayoutMigrations`). `System.Text.Json` оставляет отсутствующие свойства на инициализаторах класса `InferenceSettingsFile` → **аддитивные поля миграции не требуют**: старый `v1`-файл прочитается с дефолтами новых полей. `CurrentVersion` повышать (→2) и фиксировать в документе, только если меняется семантика/дефолт существующего поля; поведение «файл из будущего → дефолт» сохраняется.
- **Сброс к умолчанию:** паттерн `JsonToolLayoutStore.Reset()` — удалить файл (ошибка удаления не роняет), вернуть `Default`.

---

## 3. UI: макет диалога «Привязки»

Образец — `ToolLayout/ToolLayoutDialogWindow.axaml` (Window, `x:DataType=ToolLayoutDialogViewModel`, шапка-подвал, тело колонками) и запуск через `ToolLayout/ToolLayoutService.cs` (`new window(viewModel)` + `await window.ShowDialog<bool>(owner)`).

**Макет (плотная карточка, не мастер):** `DockPanel Margin=12` — шапка (заголовок + подзаголовок + «✕»), подвал `Grid` (сброс `Reset` слева, `Отмена`/`Применить` справа), тело — одна колонка `ScrollViewer` с секциями.

**Секции и контролы:**

| Секция | Контролы |
|---|---|
| Точность | толеранс `Slider`/`Stepper` 2–40 px; `ToggleSwitch` Length Snapping + `NumericUpDown` точность; `ToggleSwitch` Angle Snapping + точность угла |
| Сетка | `ToggleSwitch` сетка; `ComboBox` шаг 0,1/1/10/100/свой; `ToggleSwitch` «показывать плоскость» |
| Категории | `CheckBox` по флагам `SnapFilter` (или пресеты из `CategoryPresets`) |
| Подсказки | `ToggleSwitch` подписи; `Slider` гистерезис 0–300 мс; `Slider` dwell 0–600 мс |
| Контейнеры | `ToggleSwitch` «сквозь контейнеры»; `ToggleSwitch` «показывать скрытую геометрию» |

**Затрагиваемые VM и AXAML:**

- Новые: `EditorUI/Settings/SnapSettingsViewModel.cs`, `EditorUI/Settings/SnapSettingsDialogWindow.axaml(.cs)`, `EditorUI/Settings/SnapSettingsService.cs` (аналог `ToolLayoutService`).
- `EditorUI/ViewModels/MainWindowViewModel.cs` — `OpenSnapSettingsCommand` + метка меню (как `OpenToolLayoutCommand`/`ToolLayoutMenuLabel`).
- `EditorUI/MainWindow.axaml` — пункт «Привязки…» в меню «Вид» (рядом со строкой 49).
- `EditorUI/ViewModels/ProjectTabViewModel.cs` — новые свойства (см. §1.2) + `ApplyInferenceSettings`/`PushInferenceSettings`.
- `Core/Inference/InferenceSettings.cs` + `EditorUI/Settings/InferenceSettingsStore.cs` — поля и сериализация.

**Ключи строк RU/EN (имена; тексты — в `Strings.resx` + `Strings.en.resx`, константы в `LocalizationKeys.cs`, доступ через `LocalizedStrings`):** новый namespace `Snap.Settings.*`:

- Хром: `Snap.Settings.DialogTitle`, `Snap.Settings.DialogSubtitle`, `Snap.Settings.MenuLabel`, `Snap.Settings.Reset`, `Snap.Settings.Apply`, `Snap.Settings.Cancel`.
- Секции: `Snap.Settings.Section.Precision`, `Snap.Settings.Section.Grid`, `Snap.Settings.Section.Categories`, `Snap.Settings.Section.Hints`, `Snap.Settings.Section.Containers`.
- Поля: `Snap.Settings.Tolerance`, `Snap.Settings.LengthSnapping`, `Snap.Settings.LengthPrecision`, `Snap.Settings.AngleSnapping`, `Snap.Settings.AnglePrecision`, `Snap.Settings.GridSnapping`, `Snap.Settings.GridStep`, `Snap.Settings.GridPlane`, `Snap.Settings.Categories`, `Snap.Settings.ShowLabels`, `Snap.Settings.Hysteresis`, `Snap.Settings.Dwell`, `Snap.Settings.ThroughContainers`, `Snap.Settings.ShowHiddenGeometry`.

> Существующие `View.*` ключи (`View.Tolerance`, `View.GridSnapping`, `View.GridStep`, `View.Categories*`, `View.SnapLabels`, `View.LengthSnapping`, `View.ShowHiddenGeometry`) — это пункты циклов меню «Вид», их не переиспользовать как подписи контролов; у диалога свои ключи.

---

## 4. Границы владения (фиксация)

- **Shift-фиксация (R-21) — полоса M, `Core/Tools`.** Точки входа: `Core/Tools/Drawing/DrawingToolBase.IsPan` (строка 52), `Core/Tools/M6/M6ToolBase.IsPan` (строка 35), инлайн-гварды «Shift+ЛКМ — панорама» в `TransformToolBase` (155), `DimensionTool` (76), `ScaleToDimensionTool` (73), `PushPullTool` (81), `EraserTool` (61), `OffsetTool` (76), `PaintBucketTool` (101), `SoftenSmoothTool` (80) + инструменты, вызывающие `IsPan` (Line/Rectangle/Circle/Polygon/Arc2/Arc3/Freehand/SnapTool; FollowMe/LinearArray/PolarArray/Mirror/Revolve). Итого ≈15–20 файлов. Сюда же `Rendering/GlViewportControl.cs` (421–424: Shift+ЛКМ → `DragMode.Pan`; СКМ уже панорамит).
- **U оставляет себе:** `EditorUI/Views/ViewportView.axaml.cs` (маршрутизация модификаторов, статус-подсказки) и `ProjectTabViewModel.SnapStateText` (индикатор блокировки в статус-строке) + строки RU/EN. U **не** трогает `IsPan`/гварды/`GlViewportControl` — только через согласованный контракт с полосой M.

---

## 5. Порядок реализации

Ограничение: `SnapRequest`/`SnapResult` были заморожены (skill smetana-inference п. 7). **Решение координатора (2026-12-10):** аддитивное расширение `SnapRequest` полями `AngleSnappingEnabled`, `AnglePrecisionDeg`, `HysteresisMs`, `DwellPriorityMs`, `AllowInsideContainers` (все с дефолтами, поведение по умолчанию не меняется); заполнение — в `ToolContext.BuildSnapRequest`. `SnapResult` не трогается.

1. ✅ **Аддитивные поля + персистентность (без движка).** `InferenceSettings` + `InferenceSettingsStore` + `ProjectTabViewModel`: добавить Angle Snapping, GridPlane, `HysteresisMs`/`DwellPriorityMs` (дефолты = `SnapDefaults`), сериализовать. `SnapRequest`/`SnapResult` не трогаются; движок пока читает прежние константы. — волна 1, `1055d33`.
2. ✅ **Диалог «Привязки»** (`SnapSettingsDialogWindow`+VM+Service, пункт меню, строки RU/EN). Применение без перезапуска через существующий путь `MainWindowViewModel.SaveInferenceSettings` → `ApplyInferenceSettings`. — волна 1, `b05e571`.
3. ✅ **Angle Snapping в движке.** `SnapRequest.AngleSnappingEnabled`/`AnglePrecisionDeg` + пост-обработка направления линейных привязок в `InferenceEngine.ApplyAngleSnapping` (округление до кратного `AnglePrecisionDeg` относительно +X в плоскости XY; оси и точные точечные привязки не трогаются, точка пересчитывается на округлённую линию). — волна 3.
4. ✅ **Отрисовка плоскости сетки** (EditorUI/Rendering): `GridFactory.CreateGridLinesAtStep` + GL-оверлей плоскости snap-сетки (`GlSceneRenderer`/`GlViewportControl`), цвет из токена темы. — волна 2, `a7d1e51`.
5. ✅ **Гистерезис/dwell и «сквозь контейнеры».** `SnapRequest.HysteresisMs`/`DwellPriorityMs` вместо `SnapDefaults.DwellMs`/`DwellPriorityMs`; `SnapRequest.AllowInsideContainers` + `InferenceSettings.AllowInsideContainers` + `SnapEntityRef.IsInContainer`. Семантика «сквозь контейнеры»: при выключенной настройке движок отсекает геометрию внутри групп/компонентов, кроме активного контейнера редактирования — `ToolContext.ActiveContextNode` (выставляет `ProjectTabViewModel.UpdateCoordinateContext`), который `InferenceSceneBuilder.FromScene(activeNode:)` помечает `IsInContainer=false` вместе с содержимым его инстансов. — волна 3.

**Риски:**

1. **Замороженный контракт:** `AllowInsideContainers` и настраиваемые гистерезис/dwell упираются в `SnapRequest`/`InferenceEngine` — делать через координатора, иначе слом контракта и golden-тестов.
2. **Schema/локализация:** новые поля должны быть аддитивными (дефолты-инициализаторы) + `CurrentVersion→2`; `LocalizationTests`/`LocalizationCoverageTests`/`DesignTokenTests` блокирующие — ключи сразу RU+EN, цвета только токенами.
3. **Angle Snapping** при неверной пост-обработке «отрывает» точку от вершины/центра — держать то же правило, что у `LengthSnapping` (точные привязки не округляются).
