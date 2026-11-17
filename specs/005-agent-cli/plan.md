# Implementation Plan: Agent CLI

**Branch**: `claude/005-agent-cli-2348f3` | **Date**: 2026-11-17 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/005-agent-cli/spec.md`

## Summary

CLI агента поверх ядра 002.

- **Власний TOON-енкодер** за TOON v4.4 (OQ-1): дерево значень `ToonValue` → текст з автоматичним
  вибором форми масиву (inline, табличний, список). Наявний `ToonWriter` стає тонким фасадом над
  ним, тож API для 006 і вивід `submit`/`show` не змінюються.
- **`arv wait`**: визначає рев'ю, як `show`, і опитує `PRAGMA data_version` на окремому з'єднанні
  кожні 250 мс (OQ-3, той самий прийом, що в 003); типовий таймаут 90 с, код 3 (OQ-4).
- **`arv reply`**: коментар агента; `--fixed` атомарно переводить тред у `resolved` через одну нову
  операцію `ReviewService.Reply` (OQ-5).
- **Остаточні `next`** (OQ-6) і поле `note` у `show`/`wait` (OQ-7, §4.3 доповнено).
- `--format json` для `wait` і `reply` через `JsonOutput` з 002.

Рішення — у [research.md](research.md), контракти — у [contracts/](contracts/).

## Technical Context

**Language/Version**: C# latest, .NET 11 (SDK 11.0.100, як у 001/002).

**Primary Dependencies**: нових немає (принцип VI, OQ-1). BCL (`System.Text.Json`
`Utf8JsonWriter` для JSON, як у 002), `Microsoft.Data.Sqlite.Core` з 001 для `PRAGMA data_version`.
Тести: MSTest 4.5.3 з 001; фікстури TOON — JSON-файли у тестовому проєкті, читаються
`System.Text.Json` лише в тестах.

**Storage**: `.arv/arv.db`. Схема без змін; міграції немає (номер `0004` не використано).

**Testing**: юніт-тести енкодера (правила §2, §7, §9–§12 і перенесені офіційні фікстури
`encode/*.json` spec v4.4); тести команд у процесі (`Dispatcher.Run`) і через apphost
(`ArvProcess`) на `TempGitRepo`; багатопроцесний тест `wait` + вердикт з іншого процесу (SC-002,
5 повторів).

**Target Platform**: macOS arm64 перевіряється локально; Windows x64 — CI після появи
GitHub-репозиторію. Код пишеться Windows-сумісним (FR-026), робота на Windows не стверджується.

**Project Type**: CLI і бібліотека ядра.

**Performance Goals**: `wait` помічає вердикт ≤ 1 с (опитування 250 мс), CPU очікування ≤ 1% ядра;
`reply` < 300 мс (SC-002, SC-006).

**Constraints**: 0 IL2xxx/IL3xxx і 0 MSBuild-попереджень (TWAE з 001); без рефлексії; без мережі;
`wait` нічого не пише в базу і git; файли 003 і 006 не чіпаються.

**Scale/Scope**: ~10 нових файлів продакшн-коду в `Arv.Cli`, 1 метод і 1 record у `Arv.Core`,
~150 нових тестів.

## Constitution Check

*GATE: перевірено до Phase 0 і повторно після Phase 1.*

| Принцип | Як дотримано | Статус |
|---|---|---|
| I. Local-first | лише локальна SQLite; фікстури TOON вкладено в репозиторій, тести не ходять у мережу | ✔ |
| II. AOT без компромісів | власний енкодер без рефлексії (класи значень, `switch`); JSON через `Utf8JsonWriter`; тест публікації рахує `IL[0-9]{4}` | ✔ |
| III. Агент — користувач першого класу | `wait`/`reply`: TOON, `--format json`, коди 0/1/2/3, `next`; зміни виводу `submit`/`show` (`next`, `note`) погоджено власником і внесено в §4.3 | ✔ |
| IV. Не чіпати роботу користувача | `wait` лише читає; `reply` пише лише в `.arv/arv.db`; тест SC-004 з 002 розширено на нові команди | ✔ |
| V. Гейт не залежить від агента | 005 гейта не змінює; `ToonWriter` для 006 сумісний | ✔ |
| VI. Мінімум залежностей | нових пакетів немає; пакети TOON відкинуто (R-TOON-1) | ✔ |
| VII. Тести на реальному git | команди тестуються на `TempGitRepo`; критерії готовності — SC-001 і SC-002 | ✔ |
| Делегування субагентам | дослідження OQ-1 виконав субагент, ключові твердження перевірено за першоджерелом (SPEC.md v4.4 §9.1, §12); `[P]`-задачі роздаються хвилями з непересічними файлами | ✔ |

## Зміни спільного коду (для звіту і для 003/006)

| Файл | Зміна | Хто зачеплений |
|---|---|---|
| `src/Arv.Core/Reviews/ReviewService.cs` | + `Reply(ThreadId, Author, string body, bool resolve)` поруч з `AddComment` | 003 додає `List()` у той самий файл — можливий текстовий конфлікт при злитті, семантичного немає |
| `src/Arv.Core/Reviews/ReviewRepository.cs` | + `FindThreadStatus(connection, ThreadId)` після `UpdateThreadStatus` (статус після `Reply` у тій самій транзакції) | 003 може редагувати той самий файл — можливий текстовий конфлікт |
| `src/Arv.Core/Reviews/Entities.cs` | + `record ReplyResult(ReviewId Review, ThreadStatus ThreadStatus, Comment Comment)` у кінці файлу | — |
| `src/Arv.Cli/Output/ToonWriter.cs` | реалізація → фасад над `ToonEncoder`; API без змін; + `Field(string, ToonValue)` | 006 (сумісно) |
| `src/Arv.Cli/Output/NextHints.cs` | остаточні тексти (OQ-6) | 006, якщо використовує `NextHints` |
| `src/Arv.Cli/Output/ShowOutput.cs`, `Commands/ShowCommand.cs` | `note`, нові `next`, винесення визначення рев'ю в `ReviewLookup` | — |
| `docs/plan.md` §4.3, §9 | рішення КТ1 | 003 змінює сусідній рядок §9 — конфлікт рядків при злитті |
| `specs/002-review-core/contracts/*.md` | позначки «(005)» про нові `next`, `note`, `Reply` | — |

`Arv.Core` не отримує спільного «спостерігача змін»: `wait` опитує `data_version` у `Arv.Cli`
(R-WAIT-1). Якщо 003 винесе свій помічник у ядро, 005 перейде на нього після злиття.

## Project Structure

### Documentation (this feature)

```text
specs/005-agent-cli/
├── spec.md
├── owner-questions.md        # OQ-1…OQ-7 (закрито на КТ1)
├── plan.md                   # цей файл
├── research.md
├── data-model.md
├── quickstart.md
├── contracts/
│   ├── cli.md                # wait, reply, зміни show/submit, таблиця next
│   └── toon-api.md           # ToonValue, ToonEncoder, ToonWriter (для 006)
├── checklists/requirements.md
└── tasks.md
```

### Source Code (repository root)

```text
src/Arv.Core/Reviews/
├── Entities.cs               # + ReplyResult
└── ReviewService.cs          # + Reply

src/Arv.Cli/
├── Commands/
│   ├── CommandRegistry.cs    # + ReplyCommand, WaitCommand (по рядку)
│   ├── ReviewLookup.cs       # нове: визначення рев'ю за id / гілкою (show, wait)
│   ├── ShowCommand.cs        # → ReviewLookup
│   ├── ReplyCommand.cs       # нове
│   └── WaitCommand.cs        # нове
├── Output/
│   ├── Toon/
│   │   ├── ToonValue.cs      # нове: дерево значень
│   │   ├── ToonEncoder.cs    # нове: v4.4, форми масивів, ключі, рядки
│   │   ├── ToonNumber.cs     # нове: канонічні числа (§2)
│   │   └── ToonOptions.cs    # нове: роздільник, відступ
│   ├── ToonWriter.cs         # фасад над ToonEncoder (API 002 без змін)
│   ├── NextHints.cs          # остаточні тексти
│   ├── ShowOutput.cs         # + note, новий next; wait-варіант для таймауту
│   ├── ReplyOutput.cs        # нове
│   └── ExitCodes.cs          # нове: 0/1/2/3 в одному місці
└── Waiting/
    └── VerdictWaiter.cs      # нове: цикл data_version, дедлайн, BUSY

tests/Arv.Core.Tests/
└── ReviewServiceReplyTests.cs        # атомарність, відмови, resolved
tests/Arv.Cli.Tests/
├── Toon/ToonEncoderTests.cs          # §2, §7, §9–§12, помилки
├── Toon/ToonFixtureTests.cs          # фікстури encode/*.json (дані в Toon/Fixtures/)
├── ToonWriterTests.cs                # 002 без змін (сумісність) + нове API
├── WaitCommandTests.cs               # у процесі: одразу, таймаут, 0, помилки, новий раунд, закриття
├── WaitProcessTests.cs               # SC-002: окремий процес wait + вердикт, 5 повторів
├── ReplyCommandTests.cs
├── ShowCommandTests.cs / SubmitCommandTests.cs  # оновлені тексти next, note
├── AgentLoopTests.cs                 # SC-007 наскрізно
└── WorkTreeUntouchedTests.cs         # + wait, reply
```

**Structure Decision**: структура з розділу 3 плану. Енкодер живе в `Arv.Cli/Output/Toon/` поруч
з `ToonWriter` 002, а не в `Arv.Core`, бо його використовують лише команди CLI. §3 плану називає
місцем енкодера `Arv.Core`; перенесення можливе пізніше без зміни API (простір імен `Arv.Cli.Output`
лишається для `ToonWriter`).

## Ключові рішення дизайну

1. **Енкодер** (R-TOON-2…4): `ToonEncoder.Encode(ToonValue, ToonOptions?) → string` без кінцевого
   `\n`; `ToonWriter.ToString()` = `Encode(...) + "\n"` (OQ-2). Порожній масив — `key: []`.
2. **`wait`** (R-WAIT-1…3): `ReviewLookup` → id; `ReviewService.Get` → якщо вердикт не `pending` або
   рев'ю закрите — друк; інакше цикл: `Thread.Sleep(250 мс)`, `PRAGMA data_version` на окремому
   з'єднанні, при зміні — `Get`. На дедлайні — останній `Get` (вердикт, що прийшов у останні мс, не
   губиться), інакше таймаут.
3. **`reply`** (R-REPLY-1): `ReviewService.Reply` — одна транзакція `BEGIN IMMEDIATE`: коментар +
   за `resolve` статус `resolved`; повертає `ReplyResult`; кількість відкритих тредів — з `Get`.
4. **`next`** (R-NEXT-1): усі тексти в `NextHints`; вибір — у `*Output.Next`.
5. **Коди виходу**: `ExitCodes.Ok=0, Error=1, ChangesRequested=2, Timeout=3`; `ShowCommand.ExitChangesRequested`
   лишається як псевдонім для сумісності.

## Ризики

| Ризик | Пом'якшення |
|---|---|
| Злиття з 003 (`ReviewService.cs`, `docs/plan.md` §9) | додавання в різних місцях файлу; конфлікт рядків §9 тривіальний; описано у звіті |
| 006 покладається на тексти `NextHints` 002 | 006 користується лише API `ToonWriter`; зміни текстів записано в нотатках сесій |
| Фікстури TOON містять форми, яких енкодер не підтримує (key folding) | такі фікстури пропускаються явним списком з причиною; решта — 100% |
| Флейкі багатопроцесного тесту `wait` на завантаженій машині | межа 1 с проти опитування 250 мс; 5 повторів; час міряється від запису вердикту |
| Windows не перевірено | `Path.Combine`, LF у виводі незалежно від ОС, `Environment.NewLine` заборонено в `Output/`; CI після пушу |

## Complexity Tracking

Порушень конституції немає.
