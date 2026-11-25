# Data Model: Lessons (007)

## Міграція `0003_lessons.sql` (схема v3)

```sql
CREATE TABLE lesson_proposal (
    id             INTEGER PRIMARY KEY,
    thread_id      INTEGER NOT NULL REFERENCES thread (id),
    round_id       INTEGER NOT NULL REFERENCES round (id),   -- останній раунд рев'ю на момент запису
    author         TEXT    NOT NULL CHECK (author IN ('human', 'agent')),
    kind           TEXT    NOT NULL CHECK (kind IN ('new', 'repeat')),
    title          TEXT,                                      -- запропонована назва (new)
    body           TEXT,                                      -- запропонований текст (new)
    repeats        TEXT,                                      -- id уроку (repeat)
    status         TEXT    NOT NULL DEFAULT 'pending'
                   CHECK (status IN ('pending', 'approved', 'rejected', 'superseded', 'withdrawn')),
    note           TEXT,                                      -- примітка відхилення
    approved_title TEXT,                                      -- затверджені назва й текст (new, approved)
    approved_body  TEXT,
    lesson         TEXT,                                      -- id уроку після затвердження
    created_at     TEXT    NOT NULL CHECK (created_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T*Z'),
    decided_at     TEXT    CHECK (decided_at IS NULL OR decided_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T*Z'),
    CHECK ((kind = 'new' AND title IS NOT NULL AND title <> '' AND body IS NOT NULL AND body <> '' AND repeats IS NULL)
        OR (kind = 'repeat' AND repeats IS NOT NULL AND repeats <> '' AND title IS NULL AND body IS NULL)),
    CHECK ((status = 'approved') = (lesson IS NOT NULL)),
    CHECK (status <> 'rejected' OR (note IS NOT NULL AND note <> '')),
    CHECK ((status = 'pending') = (decided_at IS NULL)),
    CHECK (kind = 'new' AND status = 'approved'
           OR (approved_title IS NULL AND approved_body IS NULL)),
    CHECK (NOT (kind = 'new' AND status = 'approved') OR (approved_title IS NOT NULL AND approved_body IS NOT NULL))
) STRICT;

CREATE UNIQUE INDEX ux_lesson_proposal_pending  ON lesson_proposal (thread_id) WHERE status = 'pending';
CREATE UNIQUE INDEX ux_lesson_proposal_approved ON lesson_proposal (thread_id) WHERE status = 'approved';
CREATE INDEX ix_lesson_proposal_thread ON lesson_proposal (thread_id, id);
```

- Наявні таблиці не змінюються; `thread.is_lesson` лишається позначкою людини.
- `ArvStore.SchemaVersion` стає 3. Старіший бінарник (v2) таку базу не відкриває (R-SCHEMA-1).
- Ідентифікатор пропозиції — внутрішній (`id` рядка), назовні не потрібен: агент і UI адресують
  пропозицію тредом.

## Стани пропозиції

```text
                 propose (той самий тред)
     ┌──────────────────────────────────────┐
     ▼                                      │
 [pending] ──approve──▶ [approved]          │
     │  ├──reject───▶ [rejected]            │
     │  ├──unmark────▶ [withdrawn]          │
     └──┴──propose───▶ [superseded] ────────┘
```

- `pending` → `approved`: лише людина (REST); пише файл (R-ATOMIC-1).
- `pending` → `rejected`: лише людина, з непорожньою приміткою.
- `pending` → `superseded`: нова пропозиція для того самого треда (агент або людина), одна транзакція.
- `pending` → `withdrawn`: `SetLesson(thread, false)` у тій самій транзакції.
- `approved`, `rejected`, `superseded`, `withdrawn` — кінцеві.
- Нова пропозиція дозволена, лише коли в треда немає `approved`; тред має бути позначений, рев'ю — не
  `closed`.

## Похідні стани треда

| Стан треда | Умова | Де видно |
|---|---|---|
| не урок | `is_lesson = 0` і немає пропозицій | — |
| чекає пропозиції | `is_lesson = 1`, рев'ю не `closed`, немає `pending` і `approved` | `show`/`wait` `lessons`, UI «Waiting for the agent» |
| пропозиція на розгляді | є `pending` | UI: Approve / Edit / Reject |
| затверджено | є `approved` | UI: назва, посилання на урок |

`Thread.lesson` у REST — «поточна» пропозиція: `pending`, інакше `approved`, інакше найновіша з
решти; `null`, коли пропозицій немає.

## Доменні типи (`Arv.Core.Lessons`, нова тека)

```csharp
public enum LessonProposalKind { New, Repeat }
public enum LessonProposalStatus { Pending, Approved, Rejected, Superseded, Withdrawn }

public sealed record LessonProposal(
    long Id, ThreadId Thread, ReviewId Review, int RoundNumber, Author Author,
    LessonProposalKind Kind, string? Title, string? Body, string? Repeats,
    LessonProposalStatus Status, string? Note, string? ApprovedTitle, string? ApprovedBody,
    string? Lesson, string CreatedAt, string? DecidedAt);

/// Тред, що чекає пропозиції (show/wait): тред з коментарями і примітка останньої rejected.
public sealed record LessonRequest(ThreadView Thread, string? Note);

/// Затверджений урок, прочитаний з файлу.
public sealed record Lesson(
    string Id, string Title, int Count, string Created, string Updated, string Body,
    IReadOnlyList<LessonOccurrence> Occurrences, string RelativePath);

public sealed record LessonOccurrence(
    string Date, string StoreKey, ReviewId Review, ThreadId Thread, string Branch, string File, int LineStart, int LineEnd);

public sealed record LessonCatalog(IReadOnlyList<Lesson> Lessons, IReadOnlyList<string> Skipped);
```

`LessonService(RepoInfo repo, ArvStore store, TimeProvider? time = null)`:

| Метод | Що робить | Помилки (`ReviewException`) |
|---|---|---|
| `Propose(ThreadId, Author, string title, string body)` | нова `new`-пропозиція, попередня `pending` → `superseded` | NotFound тред; Conflict закрите; Invalid: не позначено, уже затверджено, назва/текст |
| `ProposeRepeat(ThreadId, Author, string lessonId)` | нова `repeat`-пропозиція; урок має існувати й розбиратися | те саме + Invalid: урок не знайдено / пошкоджений / неправильний id |
| `Approve(ThreadId, string? title, string? body)` | затверджує `pending`; `new` → файл, `repeat` → інкремент | NotFound; Conflict; Invalid: немає `pending`, правка для `repeat`, урок зник |
| `Reject(ThreadId, string note)` | `pending` → `rejected` | NotFound; Conflict; Invalid: немає `pending`, порожня примітка |
| `AuthorAndApprove(ThreadId, title, body)` / `AuthorRepeatAndApprove(ThreadId, lessonId)` | US5: пропозиція `human` і затвердження в одній транзакції | як `Propose` + `Approve` |
| `Requests(ReviewId)` | треди рев'ю, що чекають пропозиції, з приміткою останньої `rejected` | NotFound рев'ю |
| `Current(ReviewId)` | `ThreadId → LessonProposal` (поточна) для REST | NotFound рев'ю |
| `List()` | `LessonCatalog` з файлів, за `count` спадно, потім `id` ординально | — (не створює теку) |

`ReviewService.SetLesson(thread, false)` у тій самій транзакції переводить `pending` пропозицію треда в
`withdrawn` (єдина зміна наявного коду ядра; тест на SC-004 гарантує незмінність решти).

Обмеження вводу (FR-004): назва — після `Trim()` 1…120 символів, без `\r`/`\n`; текст — після
перевірки `IsNullOrWhiteSpace` 1…4 000 символів, зберігається як є, але CRLF → LF; примітка
відхилення — непорожня після обрізання, ≤ 2 000 символів.

## Файл уроку

`.arv/lessons/<id>.md`; формат — [contracts/lesson-file.md](contracts/lesson-file.md). Поля:

| Поле | Звідки |
|---|---|
| `id` | ім'я файлу без `.md` (R-SLUG-1) |
| `title` | затверджена назва |
| `count` | 1 при створенні, +1 на кожен затверджений повтор |
| `created`, `updated` | дата UTC `YYYY-MM-DD` |
| тіло | затверджений текст |
| походження | `- <date> <store_key>/<r_n>/<t_n> <branch> <file>:<lines>` |

## Події

| Зміна | `StoreChangeKind` | SSE |
|---|---|---|
| новий рядок `lesson_proposal` або зміна його `status` | `LessonUpdated` (`Thread`, `LessonStatus`) | `lesson.updated {"review","thread","status"}` |

Порядок у межах одного опитування — після `CommentCreated`; усередині — за `id` пропозиції.
