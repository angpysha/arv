# Data Model: Review UI (004)

UI нічого не зберігає між перезавантаженнями. Дані — типи API 003 (`api/types.ts`, дзеркало
[rest-api.md](../003-daemon-api/contracts/rest-api.md), ключі `snake_case`, усі присутні) і стан
вкладки.

## Типи API (дзеркало 003)

```text
ReviewStatus  = open | approved | closed
Verdict       = pending | approved | changes_requested
ThreadType    = blocking | suggestion | question | nit
ThreadStatus  = open | resolved
Side          = old | new
Author        = human | agent
FileStatus    = added | modified | deleted | renamed
LineKind      = context | added | deleted

Review        { id, branch, target_branch, kind, feature|null, status, created_at }
Round         { number, base_sha, head_sha, tree_hash, summary, verdict, verdict_note|null, created_at }
Comment       { id, thread, round, author, body, created_at }
Thread        { id, review, round, file, side, line_start, line_end, type, status, is_lesson, comments[] }
ReviewState   { review, rounds[], threads[] }
ReviewSummary { review, latest_round {number, verdict, summary, created_at}, open_threads }
Diff          { review, from|null, to, files[] }
DiffFile      { path, old_path|null, status, old_mode|null, new_mode|null, is_binary, is_too_large,
                added, deleted, hunks[] }
DiffHunk      { old_start, old_count, new_start, new_count, header, lines[] }
DiffLine      { kind, old_line|null, new_line|null, text, no_newline_at_end }
ApiError      { status (HTTP), code, message }
```

Події SSE (`api/events.ts`): `ready`, `round.created {review, round}`,
`comment.created {review, thread, comment}`, `verdict.changed {review, round, verdict}`,
`thread.updated {review, thread, status, is_lesson}`, `review.updated {review, status}`. Невідомі
типи й ключі ігноруються.

## Стан вкладки

```text
Route         = { kind: list }
              | { kind: review, id, view: View }
              | { kind: not_found }
View          = { mode: round, n|null }          null → останній раунд
              | { mode: interdiff, from, to }    from < to після нормалізації
Connection    = connecting | live | offline
Selection     = { file, side, line_start, line_end, hunk } | null   (поточний вибір рядків)
Draft         { key, body, type? }               key = "new:<file>:<side>:<start>-<end>"
                                                 | "reply:<thread>" | "verdict:<review>"
NewRoundNotice= { review, round } | null
ThreadFilter  = open | resolved | lessons | all  (типово open; розв'язані згорнуті)
```

- **Чернетки** (`Draft`) живуть у контексті вище за екрани діффу (`DraftsProvider`). Оновлення
  стану чи diff не скидає їх (FR-031). Чернетку прибирає успішне надсилання або скасування з
  підтвердженням (FR-014).
- **Номери запитів**: кожен хук тримає лічильник; відповідь з номером, меншим за останній
  виданий, відкидається (R-DATA-1).

## Похідні дані (чисті функції `src/lib`)

| Функція | Вхід → вихід | Правила |
|---|---|---|
| `parseRoute(location)` / `formatRoute(route)` | адреса ↔ `Route` | contracts/ui-routes.md |
| `splitCr(text)` | `{text, crlf}` | прибирає один кінцевий `\r` (R-CRLF-1) |
| `lineSide(line, gutter)` | `Side \| null` | `deleted` → `old`; `added` → `new`; `context` → сторона гуттера |
| `selectRange(hunk, anchor, target, side, mode)` | `Selection \| Rejection` | один ханк, одна сторона, рядки з номером на стороні, `start ≤ end`; в interdiff `old` відхиляється (R-SEL-1) |
| `placeThreads(diff, state, view)` | `{byFile: Map<path, Map<"side:line", Thread[]>>, outside: Thread[]}` | R-PLACE-1 |
| `threadCounts(threads)` | відкриті за типами, уроки, розв'язані | FR-021 |
| `planRefetch(event, route, known)` | `{list?, state?, diff?, notice?}` | R-SSE-1, FR-029–030 |
| `canComment(file, view, roundDiffFiles?)` | `bool + причина` | бінарний / завеликий / без ханків → ні; interdiff — лише нова сторона (FR-011, FR-015) |

`canComment` в interdiff не знає, чи є файл у diff раунду `to` від бази, без додаткового запиту.
UI бере цей diff (`GET /rounds/{to}/diff`, лише список шляхів), щойно людина вперше пробує
коментувати в interdiff, і кешує його на час перегляду. Відмова ядра (400 `invalid`) все одно
показується як помилка.

## Переходи

- **Тред**: `open` ⇄ `resolved` (PATCH), `is_lesson` ⇄ (PATCH). Закрите рев'ю → лише читання.
- **Вердикт**: лише останнього раунду; заміна дозволена; `approved` при відкритих `blocking` →
  діалог підтвердження (FR-025).
- **З'єднання**: `connecting` → `live` (подія `ready`, далі перечитування) → `offline`
  (`onerror`) → `connecting` (браузер перепідключається) → …
