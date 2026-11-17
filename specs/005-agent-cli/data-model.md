# Data Model: Agent CLI (005)

Схема бази не змінюється (таблиці 001/002, `user_version` 2). Міграції немає.

## Ядро (`Arv.Core.Reviews`)

| Тип | Поля | Примітка |
|---|---|---|
| `ReplyResult` (новий record) | `ReviewId Review`, `ThreadStatus ThreadStatus`, `Comment Comment` | результат `ReviewService.Reply`; `ThreadStatus` — після операції |

`ReviewService.Reply(ThreadId thread, Author author, string body, bool resolve)`:

- одна транзакція `BEGIN IMMEDIATE` (через наявний `InThreadTransaction`);
- порядок перевірок як у `AddComment`: `NotFound` (тред) → `Conflict` (рев'ю закрите) → `Invalid`
  (порожнє тіло, недопустимий автор);
- вставляє коментар з `round_id` останнього раунду; за `resolve` — `UPDATE thread SET status =
  'resolved'`; без `resolve` статус не чіпає;
- при будь-якій помилці — `ROLLBACK`, у базі нічого.

## CLI (`Arv.Cli`)

### TOON-значення (`Arv.Cli.Output.Toon`)

| Тип | Зміст |
|---|---|
| `ToonValue` (абстрактний) | база; фабрики `Null`, `Bool`, `Number(long)`, `Number(double)`, `String`, `Object`, `Array` |
| `ToonPrimitive` | null / bool / long / double / string |
| `ToonObject` | впорядкований список `(string Key, ToonValue Value)`; ключі унікальні (ординально) |
| `ToonArray` | список `ToonValue` |

Інваріанти: рядки без непарних сурогатів (інакше помилка кодування, §3 spec); `double` NaN/±∞ →
`null` (§2); `-0` → `0`.

### Стан для `show`/`wait`

Беруться з `ReviewState` (002) без змін моделі:

| Поле виводу | Джерело |
|---|---|
| `review` | `Review.Id` |
| `round`, `verdict`, `summary` | останній `Round` |
| `note` | `Round.VerdictNote` останнього раунду, лише непорожня |
| `threads` | `ThreadView` зі статусом `open`, за id; `body` — перший коментар |
| `next` | `NextHints` за станом (contracts/cli.md) |

### Результат очікування (`VerdictWaiter`)

| Значення | Коли | Код |
|---|---|---|
| `Decided(state)` | вердикт не `pending` або рев'ю закрите | як у `show` (0 / 2) |
| `TimedOut(state)` | дедлайн, вердикт `pending` | 3 |

### Стан для `reply`

| Поле | Джерело |
|---|---|
| `thread` | id треда з аргументу |
| `review` | `ReplyResult.Review` |
| `status` | `ReplyResult.ThreadStatus` |
| `open` | кількість `open`-тредів у `ReviewService.Get(review)` після операції |
| `next` | `open > 0` / `open = 0` (contracts/cli.md) |

## Переходи

`reply --fixed`: тред `open → resolved` або `resolved → resolved` (без змін). `reply` без `--fixed`:
статус без змін. Переходи рев'ю й вердиктів 005 не змінює.
