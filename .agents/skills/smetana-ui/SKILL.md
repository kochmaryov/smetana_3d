---
name: smetana-ui
description: Конвенции UI smetana на Avalonia — токены темы, локализация RU/EN, VM-контракты, смоук и горячие файлы. Использовать при любых правках SmetaNA.EditorUI (Views, ToolPalette, Settings, диалоги, панели).
---

# UI smetana (Avalonia 12)

## Карта

| Файл | Роль |
|---|---|
| `Themes/DesignTokens.axaml` | единственный источник цветов, радиусов, шрифтов; dark — базовый, light — производная |
| `Themes/ThemeService.cs` | переключение темы |
| `Resources/Strings.resx`, `Strings.en.resx` | все строки интерфейса, паритет RU/EN |
| `ToolPalette/*`, `ToolLayout/*`, `FloatingGroups/*` | палитра инструментов, настройка раскладки, вылеты |
| `CommandPalette/*` | Ctrl+K и панель у курсора |
| `Views/*`, `MainWindow.axaml`, `App.axaml` | экран и панели |
| `Smoke/SmokeCheck.cs`, `MainWindow.RunSmokeChecks` | смоук-харнес `--smoke` |

## Обязательные правила

1. Цвета — только через токены/`DynamicResource`. Литерал цвета в AXAML или коде ломает `DesignTokenTests`.
2. Строки — только через `Strings`/модульные `*Strings.cs`; новые ключи одновременно в RU и EN. `LocalizationTests` и `LocalizationCoverageTests` блокирующие.
3. Compiled bindings включены (`AvaloniaUseCompiledBindingsByDefault`): `x:DataType` обязателен, привязки не переписывать на рефлексию.
4. Контракты `MainWindowViewModel` и `ProjectTabViewModel` — общие. Меняет координатор; UI-агент присылает PR, а не мержит сам.
5. Инструменты регистрируются по стабильным id; id палитры и команд не переименовывать — на них завязаны настройки раскладки и горячие клавиши.
6. После UI-волны — смоук (`deploy/smoke.ps1` или `SmetaNA.EditorUI.exe --smoke 5`) и полный сьют EditorUI.
7. Доступность (S13): `AutomationProperties` и текстовые подсказки для оверлеев и палитры — не только иконки.

## Горячие файлы (один PR за раз)

- `ViewModels/MainWindowViewModel.cs` (~834 строки) — координатор.
- `Views/ViewportView.axaml(.cs)` (~1118 строк) — общий с меш-полосой, согласовывать очередь PR.
- `MainWindow.axaml`, `App.axaml` — трогать точечно.

## Проверки

```powershell
dotnet test tests/SmetaNA.EditorUI.Tests -c Debug
powershell -NoProfile -ExecutionPolicy Bypass -File deploy/smoke.ps1
```

## Запрещено

- Возвращать Fluent-дефолты вместо токенов, добавлять «красивые» градиенты вне дизайн-системы.
- Хардкодить русские строки в AXAML.
- Менять поведение инструментов из UI-слоя (логика — в Core/Tools).
