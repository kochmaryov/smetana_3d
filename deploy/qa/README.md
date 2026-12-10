# QA-харнесс слайсеров (задача 4.6)

Автоматический прогон 9 эталонных моделей (`cup` / `stand` / `enclosure` × `bin.stl` /
`obj` / `3mf`) в PrusaSlicer и CuraEngine — **18 проверок**. Методика ручного прогона —
`docs/dod-measurements.md` §5. Харнесс — вспомогательный: задача 4.6 закрывается владельцем
(ручные ворота), он не заменяет GUI-просмотр слоёв и физическую печать (см. §5, §9 п. 4–5).

## Слайсеры (портативные, вне репозитория)

| Слайсер | Версия | Путь |
|---|---|---|
| PrusaSlicer (console) | 2.8.1+win64-202409181359 | `D:\tools\slicers\prusaslicer\PrusaSlicer-2.8.1+win64-202409181359\prusa-slicer-console.exe` |
| CuraEngine | 5.14.1 | `D:\tools\slicers\cura\UltiMaker Cura 5.14.1\CuraEngine.exe` |

Источники (официальные GitHub release, без админа):
- PrusaSlicer: `https://github.com/prusa3d/PrusaSlicer/releases/tag/version_2.8.1`
  (`PrusaSlicer-2.8.1+win64-*.zip`, распаковать в `D:\tools\slicers\prusaslicer`).
- CuraEngine: отдельного официального zip **нет** (релизы `Ultimaker/CuraEngine` до 2.7.0
  без бинарников). `CuraEngine.exe` извлекается из официального MSI
  `UltiMaker-Cura-5.14.1-win64-X64.msi` (`https://github.com/Ultimaker/Cura/releases/tag/5.14.1`)
  административной распаковкой: `msiexec /a <msi> /qn TARGETDIR=D:\tools\slicers\cura`.

Пути переопределяются переменными окружения: `SMETANA_PRUSASLICER_EXE`,
`SMETANA_PRUSASLICER_DATADIR`, `SMETANA_CURAENGINE_EXE`, `SMETANA_CURAENGINE_DEFS`.

PrusaSlicer запускается с `--datadir D:\tools\slicers\prusaslicer-data`; харнесс сам создаёт
минимальный `PrusaSlicer.ini` (GUI-мастер не нужен). Пресеты принтер/печать/материал —
`Original Prusa i3 MK3S & MK3S+` / `0.20mm QUALITY @MK3` / `Prusament PLA` — подгружаются из
`resources/profiles/PrusaResearch.ini` (vendor-бандл, из которого на лету убираются `[vendor]` и
`[printer_model:*]`, иначе `--load` не регистрирует пресеты); поддержки выключаются плоским
override `profiles/prusa/prusaslicer.ini` (`support_material = 0`).

## Запуск

```powershell
# один слайсер / оба / self-test на одной фикстуре
powershell -NoProfile -ExecutionPolicy Bypass -File deploy\qa\slice.ps1 -Slicer prusa
powershell -NoProfile -ExecutionPolicy Bypass -File deploy\qa\slice.ps1 -Slicer cura
powershell -NoProfile -ExecutionPolicy Bypass -File deploy\qa\slice.ps1 -Slicer all
powershell -NoProfile -ExecutionPolicy Bypass -File deploy\qa\slice.ps1 -Slicer prusa -Fixtures tests\SmetaNA.Formats.Tests\Fixtures\ReferenceModels -Out artifacts\qa\slicer\result-prusa.json -TimeoutSec 600
```

Параметры: `-Slicer prusa|cura|all` (по умолчанию `all`), `-Fixtures <dir>` (по умолчанию
`tests/SmetaNA.Formats.Tests/Fixtures/ReferenceModels`), `-Out <json>` (по умолчанию
`artifacts/qa/slicer/result.json`), `-TimeoutSec` (по умолчанию 600, на файл).

При `-Slicer all` пишутся `result-prusa.json` и `result-cura.json` (имя выводится из `-Out`);
при одном слайсере — ровно в `-Out`.

## JSON-результат

```json
{
  "schema": 1,
  "ranAt": "2026-12-10T01:00:00.0000000+03:00",
  "slicer": { "name": "prusa-slicer", "version": "2.8.1+win64-202409181359", "profile": "Original Prusa i3 MK3S & MK3S+", "profileVersion": "2.1.0" },
  "checks": [
    {
      "model": "cup", "format": "stl",
      "exitCode": 0, "sliced": true,
      "errors": [], "warnings": [],
      "dimensionsMm": null, "dimensionsVerified": false,
      "printTimeS": 11213, "filamentMm": 19366.65
    }
  ]
}
```

`dimensionsVerified` = `true` только если габаритная коробка надёжно извлечена из G-code
(CuraEngine `;MINX/;MAXX/...`); PrusaSlicer габаритов в G-code не пишет — для него всегда
`false` (без ложных PASS, сверка ±0,01 мм остаётся ручной по §5). `printTimeS`/`filamentMm` —
ориентир для документации (§5 шаг 7), best-effort из заголовка/футера G-code.

## Коды выхода

| Код | Смысл |
|---|---|
| 0 | все запрошенные проверки `sliced = true` |
| 1 | хотя бы одна проверка не прошла (слайсер отработал, но `sliced = false`) |
| 2 | исполняемый файл слайсера не найден |
| 3 | нет фикстур / ошибка аргументов |

## Известные ограничения

- **Cura headless не работает — нужен GUI-прогон владельца.** `CuraEngine slice -j fdmprinter.def.json`
  регистрирует неполный набор настроек и падает на вычисляемых настройках (`roofing_layer_count`,
  `line_width`) — resolved-settings JSON генерирует только фронтенд (режим `connect`/Arcus, файлом
  не отдаётся). Фронтенд `UltiMaker-Cura.exe` — GUI-only (PyInstaller, без консольного вывода);
  `--headless` запускает только сервер без слайсинга-и-экспорта, отдельного CLI «slice file → gcode»
  нет. 3MF standalone-движок не грузит (`Unable to recognize the extension… only STL and OBJ`).
  Итог: 9 проверок Cura в статусе blocked с причиной в `blockedReason`.
- PrusaSlicer: габаритная сверка ±0,01 мм и сверка превью слоёв — вручную по §5: `dimensionsVerified`
  остаётся `false` (G-code PrusaSlicer не содержит надёжной габаритной коробки).
