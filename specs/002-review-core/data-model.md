# Data Model: Review Core (002)

Джерело істини — `docs/plan.md` §4.1 і схема v1 з
[001 data-model](../001-foundation/data-model.md). 002 не змінює таблиць v1. Єдина нова міграція
— `0002_meta` (OQ-5, прийнято власником).

## Міграція 0002

```sql
CREATE TABLE meta (
    key   TEXT PRIMARY KEY CHECK (key <> ''),
    value TEXT NOT NULL
) STRICT;

INSERT INTO meta (key, value) VALUES ('store_key', lower(hex(randomblob(6))));
```

- `store_key` має 12 hex-символів, наприклад `3f9a1c2b7d4e`. Він генерується рівно один раз, коли
  мігратор переводить базу з v1 на v2 під `BEGIN IMMEDIATE`. Ключ не змінюється, доки існує файл
  бази.
- Читається як `ArvStore.StoreKey`. Потрібен для імені ref-а `refs/arv/<store_key>/r_<id>/<n>`
  (research R-REF-1).
- Видалення `.arv/arv.db` дає новий ключ, тому ref-и старої бази стають сиротами й ні з чим не
  перетинаються.

## Відображення доменних значень

Усі переліки в коді — це enum-и з явним відображенням на рядки схеми, без рефлексії:
`switch`-вирази в обидва боки. Невідомий рядок з бази дає `ArvException` («пошкоджені дані»).

| Тип | Значення в базі |
|---|---|
| `ReviewStatus` | `open`, `approved`, `closed` |
| `ReviewKind` | `code` (лише його створює 002; `spec`, `plan`, `tasks` читаються, але не створюються) |
| `Verdict` | `pending`, `approved`, `changes_requested` |
| `ThreadType` | `blocking`, `suggestion`, `question`, `nit` |
| `ThreadStatus` | `open`, `resolved` |
| `Side` | `old`, `new` |
| `Author` | `human`, `agent` |

## Ідентифікатори (FR-032)

| Сутність | Формат | Розбір |
|---|---|---|
| Рев'ю | `r_<n>` | `^r_[1-9][0-9]{0,18}$` → `long` |
| Тред | `t<n>` | `^t[1-9][0-9]{0,18}$` → `long` |
| Раунд | номер у межах рев'ю | ціле ≥ 1 |

Розбір ординальний і без урахування культури. Переповнення `long` відхиляється.
`ReviewId` і `ThreadId` — це `readonly record struct` з `Format()` і `TryParse(string, out …)`.

## Переходи статусу рев'ю (FR-015, FR-017)

```text
           submit (новий раунд)
   ┌──────────── approved ◀────────────┐
   ▼                 │                  │ verdict=approved на останньому раунді
 open ───────────────┼──────────────────┘
   │                 │
   │ close           │ close
   ▼                 ▼
 closed (кінцевий, незмінний)
```

| З | У | Подія | Умова |
|---|---|---|---|
| — | `open` | `submit` | на гілці немає рев'ю `open`/`approved` |
| `open` | `approved` | вердикт `approved` | для останнього раунду |
| `approved` | `open` | `submit` | новий раунд (дерево або база відрізняються) |
| `approved` | `open` | вердикт `changes_requested` | повторний вердикт останнього раунду (уточнення 4.1, контрольна точка 2) |
| `open` | `closed` | `close` | — |
| `approved` | `closed` | `close` | — |

Вердикт `changes_requested` статусу рев'ю не змінює. Повторний вердикт останнього раунду замінює
попередній (`approved → changes_requested` повертає рев'ю `approved → open`). Вердикт можна
виносити лише для останнього раунду незакритого рев'ю. Нові раунди отримують `pending`.

## Правила операцій

| Операція | Перевірки (FR) | Записує |
|---|---|---|
| `Submit` | гілка, коміти, ціль, база, «без змін» (FR-006…FR-013) | `review` (новий або оновлений статус), `round`, ref |
| `CreateThread` | рев'ю не `closed`; раунд з цього рев'ю; файл у diff раунду, не бінарний; сторона існує; `1 ≤ start ≤ end ≤ рядків`; непорожнє тіло (FR-026) | `thread` + перший `comment` в одній транзакції |
| `AddComment` | рев'ю треда не `closed`; непорожнє тіло (FR-028) | `comment` з `round_id` = останній раунд рев'ю |
| `SetThreadStatus` | рев'ю не `closed` (FR-029) | `thread.status` |
| `SetLesson` | рев'ю не `closed` (FR-029) | `thread.is_lesson` |
| `SetVerdict` | рев'ю не `closed`; раунд — останній; вердикт ≠ `pending` (FR-030) | `round.verdict`, `round.verdict_note`, `review.status` |
| `Close` | рев'ю не `closed` (FR-017) | `review.status`; видалення ref-ів (FR-018) |

Якір треда (`round_id`, `file`, `side`, `line_start`, `line_end`) не має операції зміни (FR-027).
Будь-яка відмова дає `ReviewException` з кодом (`NotFound`, `Invalid`, `Conflict`) і нічого не
записує (FR-031). Записи виконуються в транзакції `BEGIN IMMEDIATE`.

## Модель diff (FR-019…FR-025)

```text
TreeDiff
  Files: FileDiff[]                 впорядковані як у git (за шляхом)
FileDiff
  Path: string                      нова сторона ('/' як роздільник); для deleted — стара
  OldPath: string?                  лише для renamed
  Status: added | modified | deleted | renamed
  OldMode, NewMode: string?         '100644', '100755', '120000', '160000'
  IsBinary: bool
  IsTooLarge: bool                  added+deleted > 10 000 або секція patch > 1 MiB
  Added, Deleted: int               0 для бінарних
  Hunks: DiffHunk[]                 порожній для binary, too large, порожніх файлів, зміни лише режиму, R100
DiffHunk
  OldStart, OldCount, NewStart, NewCount: int
  Header: string                    текст після другого '@@' (може бути порожнім)
  Lines: DiffLine[]
DiffLine
  Kind: context | added | deleted
  OldLine: int?                     для context і deleted
  NewLine: int?                     для context і added
  Text: string                      без '\n'; '\r' кінця рядка CRLF зберігається
  NoNewlineAtEnd: bool              після рядка стоїть '\ No newline at end of file'
```

- `Text` зберігає `\r` CRLF-файлів (research R-GIT-1), щоб зміна LF↔CRLF була видимою. Як
  показувати `\r`, вирішує UI (004).
- Записи з `Path` або `OldPath` під `.arv/` відкидаються (FR-003).
- Модель має бути серіалізовною через source-generated JSON у 003, тому містить лише records,
  enum-и й списки, без поліморфізму.

## Стан для `show` (FR-035)

```text
ReviewState
  Review: Review                    id, branch, target, kind, status, createdAt
  Rounds: Round[]                   за зростанням номера
  Threads: ThreadView[]             усі треди рев'ю, за id
ThreadView
  Thread: Thread                    id, reviewId, roundNumber, file, side, lineStart, lineEnd, type, status, isLesson
  Comments: Comment[]               за id; перший — тіло треда
```

`show` бере останній раунд і лише треди зі статусом `open`.
