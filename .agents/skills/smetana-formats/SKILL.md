---
name: smetana-formats
description: Форматы smetana — STL/3MF/OBJ, единицы, формат проекта с миграциями и автосейвом, watertight-валидатор и golden-фикстуры. Использовать при правках SmetaNA.Formats.
---

# Форматы и печать

## Карта

| Файл | Роль |
|---|---|
| `src/SmetaNA.Formats/Stl/*` | binary/ASCII STL, опции экспорта |
| `Wavefront/ObjExporter.cs`, `ObjImporter.cs` | OBJ |
| `ThreeMf/*`, `ThreeMf/Lib3MF/Lib3MF.cs` | 3MF через lib3mf (файл — сгенерированный биндинг, 7 653 строки, руками не править) |
| `ProjectFile/*` | формат проекта: `ProjectFileStore`, графы, схема и миграции, атомарная запись, автосейв |
| `Validation/PrintabilityValidator.cs` | watertight, нормали, дегенеративные треугольники |
| `MeshImportOptions/Report`, `UnitConversion.cs` | единицы и отчёт о потерях при импорте |

## Правила

1. Единицы задаются явно: импорт нормализуется, экспорт пишет выбранные единицы. Не «додумывать» мм по умолчанию в новых путях.
2. lib3mf — нативный: `src/SmetaNA.Formats/ThreeMf/native/<rid>/lib3mf.dll`; восстанавливается `fetch-lib3mf.ps1` (SHA-256 проверяется).
3. Схема проекта версионируется: новая версия — миграция + тест «старый файл читается», обратная совместимость обязательна.
4. Валидатор: самопересечения — `SelfIntersection: NotImplemented` с примечанием в отчёте. Не выдавать это за проверенное.
5. Golden-фикстуры: `tests/SmetaNA.Formats.Tests/Fixtures/ReferenceModels` (cup, stand, enclosure в STL/OBJ/3MF). Менять фикстуру — только с обоснованием и тестом, как сделано для cup (192 сегмента под 0,01 мм).
6. Эталонный импорт/экспорт проверяется round-trip тестами; ручной прогон в слайсерах — задача 4.6, не подменять его юнит-тестом.

## Проверки

```powershell
dotnet test tests/SmetaNA.Formats.Tests -c Debug
```

## Запрещено

- Править сгенерированный `Lib3MF.cs`.
- Коммитить нативные `.dll`/`.so`.
- Молча расширять допуски при ошибке сравнения — сначала разобраться, чей баг (экспорт или тест).
