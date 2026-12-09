---
name: smetana-core
description: Правила работы с меш-ядром smetana — HalfEdgeMesh, MeshEditOps, push/pull, undo и тесты геометрии. Использовать при любых правках SmetaNA.Core/Geometry, Core/Tools, рисовании, булевых операциях и golden-меш тестах.
---

# Меш-ядро smetana

## Карта владения

| Файл | Роль |
|---|---|
| `src/SmetaNA.Core/Geometry/HalfEdgeMesh.cs`, `HalfEdgeMesh.Edit.cs` | топология: вершины, полуребра, грани, инварианты |
| `src/SmetaNA.Core/Geometry/MeshEditOps.cs` | операции: `Plan*` строит изменение, `Apply`/`Revert` применяют |
| `src/SmetaNA.Core/Geometry/DrawingShapes.cs`, `DrawingPlane.cs` | Line, Rectangle, Circle, Polygon, Arc, плоскость построения |
| `src/SmetaNA.Core/Tools/*` | инструменты (`PushPullTool`, `TransformToolBase`, `SceneFacePicker`) |
| `src/SmetaNA.Core/Undo/*` | `IEditCommand`, `UndoStack`: одна команда — одно действие пользователя |
| `src/SmetaNA.Core/Geometry/MeshValidation.cs` | watertight, нормали, дегенеративные треугольники |
| `tests/SmetaNA.Core.Tests` | 583 теста, включая бенчмарки S1 и push/pull |

## Инварианты

1. Любая правка сцены — через `IEditCommand`; UI и инструменты не мутируют меш напрямую.
2. `Plan*` не мутирует данные; `Apply` после `Revert` даёт то же состояние (проверяется в тестах).
3. Замкнутый меш остаётся замкнутым после операции; для этого есть `MeshValidation`.
4. Не менять публичные контракты `ITool`, `ToolContext`, `MeshEditOps` без координатора: на них завязаны UI, inference и undo.
5. Координаты — `double`, единицы сцены (мм по умолчанию). Допуск позиций — `1e-6`, как в существующем коде; не вводить «на глаз».

## Как добавить операцию

1. Сначала тест-эталон в `tests/SmetaNA.Core.Tests`: сцена → операция → ожидаемые вершины/грани/watertight.
2. `PlanXxx` в `MeshEditOps` — чистая функция, возвращает структуру изменений.
3. `Apply`/`Revert` + команда в undo, одна запись на действие.
4. `dotnet test tests/SmetaNA.Core.Tests -c Debug`.
5. Если операция видна пользователю — VCB и подсказка (см. навык `smetana-inference`), строки — через локализацию (см. `smetana-ui`).

## Известный долг — не «фиксить» мимоходом

- Рисование по грани добавляет контур и грань поверх существующей, не разрезая её. Отсюда наклонные стенки в сценарии S1. Это отдельная задача «разрезание граней», требует design-ревью.
- Перенос со склеиванием идёт по всем вершинам меша (glue-scope = весь меш): 38–76 мс на 500k при цели 16 мс. Нужен пространственный индекс позиций.
- Самопересечения в валидаторе — `NotImplemented` до v1.x, согласовано владельцем 2026-11-24.

## Запрещено

- Менять `Directory.Build.props`, `SmetaNA.slnx`, `*.csproj` — только координатор.
- Коммитить бинарники нативных библиотек (`runtimes/`, `native/`) — они воспроизводятся скриптами.
- Трогать `EditorUI` и `Core/Inference` без согласования с владельцем соответствующей полосы.
