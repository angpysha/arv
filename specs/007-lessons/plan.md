# Implementation Plan: Lessons

**Branch**: `claude/007-lessons-3dd41c` | **Date**: 2026-11-25 | **Spec**: [spec.md](spec.md)
**Input**: Feature specification from `specs/007-lessons/spec.md`

## Summary

Треди, які людина позначила уроком, отримують цикл «агент пропонує → людина затверджує». Пропозиції
живуть у новій таблиці `lesson_proposal` (міграція `0003`), щоб CLI і демон бачили їх однаково, а UI
отримував події через наявний `StoreChangeFeed`. Затверджений урок — файл `.arv/lessons/<id>.md` з
лічильником повторень і походженнями; файли — джерело правди і вхід для 008. Агент дізнається про
треди без формулювання з поля `lessons` у `show`/`wait`, пропонує через `arv lesson propose` і читає
перелік через `arv lesson list`. Людина затверджує, правує чи відхиляє в UI (блок уроку на треді,
сторінка `/lessons`).

## Рішення власника

Етап 1 (spec.md з OQ-1…OQ-8, рекомендовані варіанти A як тимчасові вимоги) апрувлено в arv
2026-11-25 (r_1, раунд 2) без тредів. Оркестратор читає це як прийняття варіантів A; вони перенесені в
[owner-questions.md](owner-questions.md) і `spec.md` (Clarifications), а OQ-7 A — у `docs/plan.md`
(§2, §4.1, §4.3, §4.4, §9) у цьому ж рев'ю, щоб власник побачив правки плану явно. Виняток — частина
OQ-5 A про кореневий `.gitignore` цього репозиторію: оркестратор 2026-11-25 заборонив чіпати його в
007 (R-GITIGNORE-1).

## Technical Context

**Language/Version**: C# / .NET 11 (SDK 11.0.100), Native AOT; TypeScript 7 + React 19 (web)
**Primary Dependencies**: нових немає; `Microsoft.Data.Sqlite.Core` (наявна), `System.Text.Json` source generators, git CLI лише через наявні типи (уроки git не викликають)
**Storage**: `.arv/arv.db` — таблиця `lesson_proposal` (v3); файли `.arv/lessons/*.md`
**Testing**: MSTest (`Arv.Core.Tests`, `Arv.Cli.Tests` на `TempGitRepo`, apphost `arv`), Vitest (web)
**Target Platform**: macOS arm64 (перевіряється); Windows x64 (код сумісний, перевірить CI); Linux не блокується
**Project Type**: CLI + вбудований демон з UI
**Performance Goals**: пропозиція видна в UI ≤ 1 с (SSE, як 003); `arv lesson list` на 500 файлах ≤ 200 мс
**Constraints**: нуль AOT/trim-попереджень; не змінювати робоче дерево поза `.arv/lessons/`, індекс, гілки, коміти, ref-и; без мережі; без LLM
**Scale/Scope**: 1 міграція, ~8 нових файлів `Arv.Core/Lessons`, 1 команда, ~6 змінених файлів `Arv.Cli`, ~6 файлів web, ~12 тестових файлів

## Constitution Check

| Принцип | Як дотримано |
|---|---|
| I Local-first | нічого мережевого; формулювання й розпізнавання повторів — агент і людина, не `arv` |
| II AOT | source-generated DTO; власний читач/записувач файлу без YAML-бібліотек; `ARV_PUBLISH_TEST=1` |
| III Агент першого класу | `arv lesson propose/list` — TOON/JSON/людський, коди 0/1, `next`; поле `lessons` у `show`/`wait` адитивне й погоджене (OQ-1, `docs/plan.md` §4.3) |
| IV Не чіпати роботу | пишеться лише `.arv/lessons/` і база; знімки й гейт відкидають `.arv/`, тож апрув не втрачається (SC-006) |
| V Гейт | не змінюється; v3 зі старим бінарником → fail-closed (документовано, R-SCHEMA-1) |
| VI Залежності | нових немає |
| VII Реальний git | інтеграційні тести на `TempGitRepo`, тест критерію готовності (`LessonsDoneCriteriaTests`) на apphost |

Порушень немає; Complexity Tracking порожній.

## Project Structure

### Documentation (this feature)

```text
specs/007-lessons/
├── spec.md, owner-questions.md, plan.md, research.md, data-model.md, quickstart.md, tasks.md
├── contracts/cli.md           # arv lesson propose/list; поле lessons і next у show/wait
├── contracts/rest-api.md      # Thread.lesson, /api/lessons, approve/reject/author, lesson.updated
├── contracts/lesson-file.md   # формат .arv/lessons/<id>.md (контракт для 008)
└── checklists/requirements.md
```

### Source Code

```text
src/Arv.Core/Storage/Migrations/0003_lessons.sql     # НОВИЙ: lesson_proposal (data-model.md)
src/Arv.Core/Lessons/                                # НОВА тека
├── LessonEnums.cs          # LessonProposalKind/Status + ToDbString/Parse
├── LessonEntities.cs       # LessonProposal, LessonRequest, Lesson, LessonOccurrence, LessonCatalog
├── LessonId.cs             # FromTitle, IsValid, Unique (R-SLUG-1)
├── LessonFile.cs           # Parse / Render / AppendOccurrence (contracts/lesson-file.md)
├── LessonDirectory.cs      # шлях .arv/lessons, List, Read, атомарний Write (R-ATOMIC-1)
├── LessonRepository.cs     # SQL lesson_proposal (internal)
└── LessonService.cs        # Propose/ProposeRepeat/Approve/Reject/Author…/Requests/Current/List
src/Arv.Core/Reviews/ReviewService.cs      # SetLesson(false) → withdraw pending (+1 виклик)
src/Arv.Core/Reviews/ReviewRepository.cs   # +WithdrawPendingLesson (SQL)
src/Arv.Core/Reviews/StoreChangeFeed.cs    # +LessonUpdated, водяні знаки lesson_proposal

src/Arv.Cli/Commands/LessonCommand.cs      # НОВИЙ: arv lesson propose|list
src/Arv.Cli/Commands/CommandRegistry.cs    # +1 рядок (між Init і Reply)
src/Arv.Cli/Commands/ShowCommand.cs, WaitCommand.cs   # передати LessonService.Requests у ShowOutput
src/Arv.Cli/Output/LessonOutput.cs         # НОВИЙ: TOON/JSON/людський для propose і list
src/Arv.Cli/Output/ShowOutput.cs           # +lessons (необов'язковий параметр), next з уроками
src/Arv.Cli/Output/NextHints.cs            # +тексти 007
src/Arv.Cli/Daemon/Api/LessonEndpoints.cs  # НОВИЙ: /api/lessons, approve/reject/author
src/Arv.Cli/Daemon/Api/ApiDtos.cs, ApiJsonContext.cs, ApiRequests.cs, ReviewReadEndpoints.cs, ReviewWriteEndpoints.cs  # Thread.lesson, нові DTO
src/Arv.Cli/Daemon/DaemonHost.cs           # Map LessonEndpoints
src/Arv.Cli/Daemon/Events/EventHub.cs      # lesson.updated

web/src/api/types.ts, client.ts            # LessonProposal, Lesson, нові запити, 'lesson.updated'
web/src/lib/route.ts, lessons.ts           # маршрут /lessons; похідний стан блоку уроку
web/src/ui/LessonPanel.tsx                 # НОВИЙ: блок уроку на треді
web/src/ui/LessonsPage.tsx                 # НОВИЙ: сторінка /lessons
web/src/ui/ThreadCard.tsx, App.tsx, Layout.tsx, ReviewPage.tsx   # вбудувати панель, маршрут, посилання

tests/Arv.Core.Tests/Lessons/              # LessonIdTests, LessonFileTests, LessonServiceTests, MigrationV3Tests, LessonFeedTests
tests/Arv.Cli.Tests/                       # LessonCommandTests, ShowLessonsTests, Daemon/LessonsApiTests, LessonsDoneCriteriaTests
web/src/lib/*.test.ts                      # route, lessons, refetch
```

**Structure Decision**: доменна логіка — у новій теці `Arv.Core/Lessons` (як `Gate` у 006). Наявні
файли ядра змінюються мінімально: одне `UPDATE` у `SetLesson` і новий вид у `StoreChangeFeed`
(`StoreChange` отримує останній параметр `LessonStatus` з типовим `null`, тож наявні виклики не
змінюються). `ShowOutput` отримує необов'язковий параметр, і без уроків вивід побайтово той самий.

## Зміни `docs/plan.md` (OQ-7 A, у цьому рев'ю)

- §2 «Де лежать дані»: `.arv/lessons/` відстежується git (база й `daemon.*` — ні).
- §4.1: рядок таблиці `lesson_proposal` і правило «одна `pending`, одна `approved` на тред».
- §4.3: `arv lesson propose|list`; поле `lessons` у `show`/`wait` (лише непорожнє); коди 0/1.
- §4.4: `Thread.lesson`, `GET /lessons`, `POST /threads/{id}/lesson[/approve|/reject]`, подія
  `lesson.updated`.
- §9: рядок 007 (закрите, з посиланням на owner-questions.md).

## Ризики й межі

- **v3 і глобальний `arv`**: після злиття 007 треба перезібрати `arv` у `PATH` до першого запуску нової
  збірки в будь-якому worktree; інакше старий гейт закриває коміти. Ручні перевірки — лише в тимчасових
  репозиторіях.
- **Злиття 010**: сусідній рядок у `CommandRegistry.cs` (`LessonCommand` / `McpCommand`). 010, можливо,
  захоче `lesson`-операції в MCP — це вже їхня справа після злиття 007.
- **Конфлікти лічильника** між гілками — документоване обмеження (contracts/lesson-file.md).
- **Ручні правки файлів** не дають SSE-подій; сторінка `/lessons` показує їх після перечитування.

## Фази реалізації (одне рев'ю в arv на фазу)

- **Фаза 2. Фундамент** — міграція, `LessonId`, `LessonFile`, `LessonDirectory`, репозиторій, енуми й
  сутності; тести ядра.
- **Фаза 3. US1** — `LessonService.Propose*`/`Requests`, `SetLesson` → `withdrawn`, `arv lesson propose`,
  поле `lessons` у `show`/`wait`.
- **Фаза 4. US2 + US3** — `Approve`/`Reject`, файли, повтори, ідемпотентність; REST approve/reject,
  `Thread.lesson`; `StoreChangeFeed`/SSE.
- **Фаза 5. US4** — `arv lesson list`, `GET /api/lessons`.
- **Фаза 6. UI (US1–US5 у браузері)** — `LessonPanel`, `LessonsPage`, `POST /api/threads/{t}/lesson` (US5).
- **Фаза 7. Завершення** — тест критерію готовності на AOT-бінарнику, quickstart з фактичними результатами,
  `ARV_PUBLISH_TEST=1`.
