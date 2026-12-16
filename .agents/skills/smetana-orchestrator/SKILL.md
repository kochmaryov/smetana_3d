---
name: smetana-orchestrator
description: Старт сессии координатора smetana — статус проекта, проверка ветки и PR, ворота релиза, правила делегирования полос M/U/Q. Вызывать в начале нового чата-координатора.
---

# Старт координатора smetana

1. Прочитай `docs/team.md` (реестр полос, решения, итоги волн), `docs/manual-acceptance.md`
   (ручные ворота) и `docs/plans/3d-editor.plan.md` §1–2.
2. Проверь состояние: `git status --short --branch`, `git log --oneline -5`, открытые PR —
   `gh pr view 4 --json state,mergeable,statusCheckRollup` (или `gh pr list`).
3. **Ничего не меняй до отчёта.** Отчитайся: что закрыто, что в работе, какие ворота
   остались (4.6, DoD-замеры на эталоне 8 ГБ/UHD 620, юзабилити 6.6, Linux-дисплей,
   подпись) и что из этого ждёт владельца.
4. Предложи следующий шаг. Полосы M/U/Q поднимай только по команде владельца, с
   профилями `smetana-mesh` / `smetana-ui` / `smetana-qa`, в их worktree `lane/*`.
   M и U не параллель на общих файлах, Q безопасен параллельно.
5. Правила: контракты `ITool`, `ToolContext`, `SnapRequest`/`SnapResult`, public API
   `MeshEditOps`, схема проекта — заморожены; общие файлы (`SmetaNA.slnx`, `*.csproj`,
   `Directory.Build.props`, `MainWindowViewModel`, `MainWindow.axaml`) — зона координатора.
   Merge-гейт: `dotnet test SmetaNA.slnx -c Debug` и `deploy/smoke.ps1 -Seconds 5`.
   Не пушь и не мержи без явного разрешения; статусы — в `docs/team.md`.
6. Для передачи контекста — `/handoff` (плагин `context-handoff`).
