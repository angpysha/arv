# Implementation Plan: MCP

**Branch**: `claude/010-mcp-5178d6` | **Date**: 2026-11-24 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/010-mcp/spec.md`

## Summary

`arv mcp` — stdio MCP-сервер, у якому кожен інструмент є викликом тієї самої команди CLI.

- **Власний мінімальний JSON-RPC over stdio** на `System.Text.Json` (`JsonDocument` + `Utf8JsonWriter`), без
  нових залежностей (R-SDK-1: офіційний SDK AOT-сумісний, але +6,1 MB / +43% до бінарника).
- **Інструмент = `Dispatcher.Run`** з побудованим `argv`, глобальним `--format toon|json` і stdout/stderr у
  пам'яті (R-MAP-1). Текст результату — побайтово stdout команди; код 1 → `isError` з текстом stderr
  (OQ-2 A). Паритет із CLI — за побудовою, а тести його фіксують.
- **Шість інструментів** (OQ-1 A): `submit`, `show`, `wait`, `reply`, `gate`, `reviews`. Для `reviews` —
  внутрішня `ReviewsCommand`, не зареєстрована в CLI.
- **Паралельні виклики і скасування** (R-CONC-1, R-WAIT-1): `tools/call` на пулі потоків, запис під
  замком; `VerdictWaiter` отримує `CancellationToken`.
- `arv init` (006) не змінюється; реєстрацію описує quickstart (OQ-4 A). Міграцій немає.

## Technical Context

**Language/Version**: C# latest, .NET 11 (SDK 11.0.100, як у 001–006).

**Primary Dependencies**: нових немає (принцип VI, R-SDK-1). BCL `System.Text.Json` (`JsonDocument`,
`Utf8JsonWriter`), уже наявний TOON-енкодер 005 і `JsonOutput` 002. Тести: MSTest з 001.

**Storage**: `.arv/arv.db` без змін схеми; міграцій немає.

**Testing**:
- юніт-тести протоколу на парі `Pipe`-потоків у процесі (`McpServer` над `Stream`-ами): рамкування,
  `\r\n`, коди помилок, `initialize`, узгодження версії, `id` рядок/число/`0`, batch, нотифікації;
- тести інструментів у процесі на `TempGitRepo`/`GateRepo`: відображення аргументів, помилки типів;
- **тести паритету** (SC-002): для кожного стану набору текст інструмента == stdout/stderr
  `Dispatcher.Run` з тими самими аргументами, в TOON і JSON;
- тести паралельності й скасування (SC-004): `ping`/`show` під час `wait`, `notifications/cancelled`,
  кінець stdin;
- процесні тести через apphost (новий `McpProcess` у `tests/Arv.Cli.Tests/TestSupport/`): критерій
  готовності (повний цикл, SC-001), завершення за кінцем stdin, відсутність стороннього в stdout;
- `PublishTests` з 001 (`ARV_PUBLISH_TEST=1`) покриває SC-005 без змін;
- живий прогін Claude Code з `--mcp-config` на тимчасовий файл (quickstart).

**Target Platform**: macOS arm64 перевіряється локально; Windows x64 — CI після першого пушу. Код
Windows-сумісний (FR-020); робота на Windows не стверджується.

**Project Type**: CLI.

**Performance Goals**: `ping`/`show` під час `wait` ≤ 1 с; скасування `wait` ≤ 1 с (інтервал 250 мс);
вихід після кінця stdin ≤ 1 с; `show` ≤ 1 с при 50 рев'ю (SC-004, SC-006).

**Constraints**: 0 IL2xxx/IL3xxx і 0 попереджень збірки; без рефлексії; без мережі й портів; stdout —
лише протокол; поведінка й вивід наявних команд не змінюються.

**Scale/Scope**: ~7 нових файлів у `Arv.Cli`, 2 змінені (`WaitCommand`, `VerdictWaiter`) і 1 рядок у
`CommandRegistry`; `Arv.Core` не змінюється; ~80–100 нових тестів.

## Constitution Check

*GATE: перевірено до Phase 0 і повторно після Phase 1.*

| Принцип | Як дотримано | Статус |
|---|---|---|
| I. Local-first | лише stdio; без мережі й портів (FR-021) | ✔ |
| II. AOT без компромісів | `JsonDocument`/`Utf8JsonWriter` без рефлексії; тест публікації рахує IL-попередження | ✔ |
| III. Агент — користувач першого класу | текст інструментів = вивід CLI (TOON, `next`); помилки — ті самі тексти; описи інструментів самодостатні; `instructions` в `initialize` | ✔ |
| IV. Не чіпати роботу користувача | інструменти — наявні команди; `initialize`/`tools/list` не створюють `.arv/` | ✔ |
| V. Гейт не залежить від агента | немає інструментів вердикту, тредів людини, закриття, режимів хука (FR-013); тест на перелік (SC-003); commit — лише через оболонку під хуком 006 | ✔ |
| VI. Мінімум залежностей | 0 нових; SDK відкинуто з обґрунтуванням (R-SDK-1) | ✔ |
| VII. Тести на реальному git | усі тести інструментів — на `TempGitRepo`; критерій готовності — процесний тест повного циклу | ✔ |

Після Phase 1: порушень немає, Complexity Tracking порожній.

## Project Structure

### Documentation (this feature)

```text
specs/010-mcp/
├── spec.md
├── owner-questions.md
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
├── contracts/
│   └── mcp.md
├── checklists/requirements.md
└── tasks.md
```

### Source Code (repository root)

```text
src/Arv.Cli/
├── Commands/
│   ├── CommandRegistry.cs      # +1 рядок: new McpCommand(), між Init і Reply
│   ├── McpCommand.cs           # нове: arv mcp [--help], запускає McpServer на stdin/stdout
│   ├── ReviewsCommand.cs       # нове, internal: вивід reviews; лише для диспетчера MCP
│   └── WaitCommand.cs          # зміна: необов'язковий CancellationToken у конструкторі
├── Mcp/                        # нове
│   ├── JsonRpc.cs              # розбір рядка → запит/нотифікація, запис відповідей і помилок
│   ├── McpServer.cs            # цикл читання, методи протоколу, активні виклики, скасування, вихід
│   ├── McpTools.cs             # опис інструментів (ім'я, опис, схема) і відображення аргументів → argv
│   └── ToolRunner.cs           # Dispatcher.Run у пам'яті → текст + isError
├── Output/
│   └── ReviewsOutput.cs        # нове: TOON/JSON для reviews
└── Waiting/
    └── VerdictWaiter.cs        # зміна: Wait(..., CancellationToken)

tests/Arv.Cli.Tests/
├── Mcp/
│   ├── McpProtocolTests.cs     # транспорт, методи, помилки, версії
│   ├── McpToolsTests.cs        # аргументи, типи, перелік інструментів
│   ├── McpParityTests.cs       # SC-002
│   ├── McpConcurrencyTests.cs  # SC-004
│   ├── McpProcessTests.cs      # apphost: кінець stdin, чистий stdout
│   └── McpDoneCriteriaTests.cs # SC-001
├── ReviewsOutputTests.cs
├── WaitCommandTests.cs         # + скасування
└── TestSupport/
    ├── McpClient.cs            # тестовий клієнт над потоками: Send/ReadResponse за id
    └── McpProcess.cs           # apphost arv mcp з двоспрямованими stdin/stdout
```

**Structure Decision**: усе нове — в `Arv.Cli` (`Mcp/`, дві команди, один вивід). `Arv.Core` не
змінюється. Наявні файли змінюються лише там, де потрібне скасування (`WaitCommand`, `VerdictWaiter`),
плюс один рядок у `CommandRegistry` (спільний з 007: очікуваний тривіальний конфлікт сусідніх рядків).

## Етапи рев'ю в arv (dogfooding)

| Етап | Що на рев'ю |
|---|---|
| 1 | `spec.md`, `owner-questions.md`, правки `docs/plan.md` §2/§4.3/§5 |
| 2 | `plan.md`, `research.md`, `data-model.md`, `contracts/`, `quickstart.md` (каркас), `tasks.md` |
| 3 | Phase 2 tasks: транспорт і протокол (`arv mcp`, `initialize`, `ping`, `tools/list`, помилки, кінець stdin) |
| 4 | US1+US2+US3: інструменти, паритет, межа безпеки |
| 5 | US4: паралельність і скасування |
| 6 | US5 і polish: quickstart з фактичними результатами, живий прогін Claude Code, фінальна AOT-публікація |

## Complexity Tracking

Порушень конституції немає.
