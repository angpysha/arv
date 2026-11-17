# Data Model: Daemon API (003)

003 не змінює схеми бази (міграцій немає, OQ-1). Джерело істини для доменних даних — `docs/plan.md`
§4.1 і [002 data-model](../002-review-core/data-model.md). Тут описано лише нові сутності 003 і
відображення доменних моделей на JSON.

## Нові сутності

### Демон (`.arv/daemon.json`, `.arv/daemon.lock`)

| Поле | Тип | Правило |
|---|---|---|
| `pid` | ціле | `Environment.ProcessId` демона |
| `port` | ціле 1…65535 | фактичний порт, на якому слухає демон |
| `url` | рядок | `http://127.0.0.1:<port>/` |
| `root` | рядок | нативний абсолютний шлях кореня worktree (`RepoInfo.Root`) |
| `started_at` | рядок `UtcTimestamp` | момент, коли демон почав слухати |
| `version` | рядок | `VersionInfo.Current` |

Стани: немає файлу → (старт: замок, слухання) → файл записано → (зупинка) → файл видалено.
`daemon.lock` тримається ексклюзивно весь час роботи; він і є ознакою «демон живий». Формат —
[contracts/serve-cli.md](contracts/serve-cli.md).

### Підсумок рев'ю (`ReviewSummary`, ядро)

`Review` + `LatestRound` (раунд з найбільшим номером; у рев'ю завжди ≥ 1 раунд) + `OpenThreads`
(кількість тредів `open`). Порядок переліку — `review.id` спадно.

### Водяні знаки сховища (`StoreChangeFeed`, ядро, у пам'яті)

| Знак | Звідки | Подія при зміні |
|---|---|---|
| `max(round.id)` | `round` | `RoundCreated` для кожного нового рядка |
| `round.id → verdict` | `round` | `VerdictChanged` для наявного раунду |
| `max(comment.id)` | `comment` ⋈ `thread` | `CommentCreated` для кожного нового рядка |
| `thread.id → (status, is_lesson)` | `thread` | `ThreadUpdated` для наявного треда |
| `review.id → status` | `review` | `ReviewStatus` для наявного рев'ю |

Знімаються лише тоді, коли `PRAGMA data_version` змінився; в одній read-транзакції (WAL дає
узгоджений знімок). Розмір — сотні рядків на worktree; повне сканування таблиць на кожну зміну
прийнятне (SC-006 не зачіпає).

### Підписник потоку подій (у пам'яті демона)

Обмежена черга кадрів на підписника (128). Якщо черга переповнена (повільний клієнт), підписника
відключають; він перепідключиться й перечитає стан (FR-030, FR-034).

## Відображення доменних моделей на JSON

Повні форми й приклади — [contracts/rest-api.md](contracts/rest-api.md). Правила:

| Ядро | JSON |
|---|---|
| `ReviewId` | рядок `Format()` (`r_12`) |
| `ThreadId` | рядок `Format()` (`t3`) |
| `Comment.Id` | ціле |
| `Round.Number`, `ReviewThread.RoundNumber`, `Comment.RoundNumber` | ціле (`number` / `round`) |
| enum-и (`ReviewStatus`, `Verdict`, …) | рядок `ToDbString()` (`changes_requested`) |
| `FileChangeStatus`, `DiffLineKind` | `added`, `modified`, `deleted`, `renamed`; `context`, `added`, `deleted` |
| `string?`, `int?` | значення або `null`, ключ завжди є |
| `IReadOnlyList<T>` | масив, ніколи не `null` |

Відображення робиться явними DTO-записами в `Arv.Cli` (без рефлексії, source-generated JSON),
доменні records напряму не серіалізуються: інакше `ReviewId` став би `{"value":12}`, а enum-и —
числами чи `PascalCase`.

## Запити (вхідні DTO)

| Ендпоінт | Поля | Перевірки в демоні (до ядра) |
|---|---|---|
| `POST …/threads` | `round` (ціле), `file`, `side`, `line_start`, `line_end`, `type`, `body` | усі обов'язкові, типи, переліки; решту правил (FR-026 002) перевіряє ядро |
| `POST …/comments` | `body` | обов'язкове, рядок |
| `PATCH /threads/{id}` | `status?`, `is_lesson?` | хоча б одне; не `null`; перелік |
| `POST …/verdict` | `verdict`, `note?` | `verdict` обов'язковий, перелік; `note` — рядок або `null` |

Невідомі ключі — 400 `invalid_request`.
