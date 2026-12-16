---
description: "Task list for 007-lessons"
---

# Tasks: Lessons

**Input**: Design documents from `specs/007-lessons/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md),
[data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: обов'язкові (принцип VII, SC-001…SC-006). Тести пишуться разом з кодом або першими. Моків git
немає: лише `TempGitRepo`. Жоден тест і жодна ручна перевірка не запускають збірку 007 у робочому
дереві цього проєкту (v3 база ламає глобальний гейт, R-SCHEMA-1).

**Organization**: `[P]` — задачу можна віддати окремому субагенту паралельно: інші файли, без залежності
від незавершених задач. Рядок у `CommandRegistry.cs`, правки наявних файлів ядра (`ReviewService.cs`,
`ReviewRepository.cs`, `StoreChangeFeed.cs`) і `ShowOutput.cs` робить оркестратор або один субагент
послідовно.

**Межі (кожному субагенту)**: наявні файли `src/Arv.Core/**` — лише ті, що названо в задачі; нові — у
`src/Arv.Core/Lessons/`. Не чіпати `ConsoleIo.cs`, `CommandContext.cs`, `Dispatcher.cs`, `ToonWriter.cs`,
`Toon/*`, `TestSupport/*`, контракти 003–006, `.claude/`, `.github/`, кореневий `.gitignore`. Нових NuGet
і npm пакетів немає. Без рефлексії і серіалізатора без source generator.

**Платформа (кожному субагенту)**: перевірка лише на macOS, код MUST враховувати Windows: `Path.Combine`,
без жорстко заданого `/` у шляхах ОС (у виводі й файлі уроку шляхи репозиторію — з `/`); `\r\n` у файлах
на читанні; ординальні порівняння, `CultureInfo.InvariantCulture`; імена файлів лише `[a-z0-9-]`;
`File.Move(..., overwrite: true)` для атомарної заміни. Windows-only тести — `Assert.Inconclusive` на
інших ОС. Не стверджувати, що Windows працює.

**Рев'ю**: кожна фаза завершується `arv submit` з зеленими `dotnet test -p:ArvSkipWeb=true` (і
`npm test` для фаз з web) і чекає апруву; коміт — рівно апрувлений стан.

## Format: `[ID] [P?] [Story] Description`

## Phase 1: Setup

- [X] T001 Базова точка: `dotnet build Arv.slnx -p:ArvSkipWeb=true` і `dotnet test -p:ArvSkipWeb=true`, `cd web && npm test` на гілці — 0 попереджень, зафіксувати кількість тестів у `specs/007-lessons/quickstart.md` («Фактичні результати»). Захист бази worktree (R-SCHEMA-1): перед першим прогоном тестів з `0003` скопіювати `.arv/arv.db*` у scratchpad; перевірити, що жоден тест не запускає apphost і не відкриває `ArvStore` з робочим каталогом у корені репозиторію (`RepoRootFinder` лише для збірки); після кожного прогону — `PRAGMA user_version` бази worktree = 2 і `arv show` працює

## Phase 2: Foundational (блокує історії)

- [X] T002 `src/Arv.Core/Storage/Migrations/0003_lessons.sql` за data-model.md; оновити очікування версії схеми 2 → 3 у `tests/Arv.Core.Tests/SchemaTests.cs`, `MigratorTests.cs`, `StoreOpenTests.cs`, `StoreGitignoreTests.cs`, `tests/Arv.Cli.Tests/MultiProcessTests.cs`; новий `tests/Arv.Core.Tests/Lessons/MigrationV3Tests.cs`: міграція v2 → v3 зберігає дані, CHECK-обмеження (вид/поля, `approved` ⇔ `lesson`, `rejected` ⇒ `note`, `pending` ⇔ `decided_at IS NULL`), частинні унікальні індекси (друга `pending`/`approved` на тред — помилка)
- [X] T003 [P] `src/Arv.Core/Lessons/LessonEnums.cs`, `LessonEntities.cs` (data-model «Доменні типи»): енуми з `ToDbString`/`TryParse` (ординально), records; тести розбору в `tests/Arv.Core.Tests/Lessons/LessonEnumsTests.cs`
- [X] T004 [P] `src/Arv.Core/Lessons/LessonId.cs` + `tests/Arv.Core.Tests/Lessons/LessonIdTests.cs` (R-SLUG-1): `FromTitle`, `IsValid`, `MakeUnique(id, existing)` (`OrdinalIgnoreCase`, зарезервовані імена Windows, `-2…`); випадки: латиниця з діакритикою, кирилиця → `lesson-<8 hex>` (стабільний хеш), пунктуація й пробіли, 60-символьне обрізання по `-`, `con`/`NUL`/`com1`, колізія регістру, ≥ 20 випадків
- [X] T005 [P] `src/Arv.Core/Lessons/LessonFile.cs` + `tests/Arv.Core.Tests/Lessons/LessonFileTests.cs` (contracts/lesson-file.md): `Parse(text) → LessonFileModel | error`, `Render(model)`, `CreateNew(...)`, `AddOccurrence(model, occ, today)`; випадки: повний цикл create → render → parse; CRLF і BOM на вході; невідомі ключі зберігаються в порядку; тіло з власним `## Occurrences`; рядок походження з пробілами в шляху; нерозбірні рядки походжень зберігаються; пошкоджені (немає `---`, немає `title`, `count` = 0/`x`) → помилка з причиною; запис — LF, без BOM, один кінцевий `\n`; повтор змінює лише `count`, `updated`, кінець списку
- [X] T006 `src/Arv.Core/Lessons/LessonDirectory.cs` (після T004, T005) + `tests/Arv.Core.Tests/Lessons/LessonDirectoryTests.cs`: шлях `.arv/lessons` від `RepoInfo.Root` через `Path.Combine`; `List()` (лише `*.md` верхнього рівня з валідним id; пошкоджені → `Skipped`; порядок `count` спадно, `id` ординально; немає теки — порожньо, тека не створюється); `TryRead(id)`; `WriteAtomic(id, text)` (тимчасовий файл у тій самій теці, `File.Move` з `overwrite`, прибирання тимчасового при помилці; створює теку); відносні шляхи з `/`
- [X] T007 `src/Arv.Core/Lessons/LessonRepository.cs` (internal, після T002–T003): вставка, `FindPending/FindApproved/FindCurrent(thread)`, `ListForReview(review)`, `UpdateStatus`, `MarkApproved`, `LastRejectedNote(thread)`; SQL з параметрами, читання переліків через `TryParse` з `ArvException` «corrupted data» на невідомому значенні

**Checkpoint**: `dotnet test -p:ArvSkipWeb=true` зелений → `arv submit -m "007 phase 2: foundation"`, апрув, коміт.

## Phase 3: User Story 1 — агент пропонує (P1)

- [X] T008 [US1] `src/Arv.Core/Lessons/LessonService.cs`: `Propose`, `ProposeRepeat`, `Requests(review)` за data-model (перевірки: тред є → NotFound; рев'ю не `closed` → Conflict; `is_lesson` → Invalid; немає `approved` → Invalid; назва/текст FR-004 → Invalid; для повтору `LessonId.IsValid` і `LessonDirectory.TryRead` → Invalid з текстами contracts/cli.md); `BEGIN IMMEDIATE`, попередня `pending` → `superseded` у тій самій транзакції; `round_id` — останній раунд рев'ю
- [X] T009 [US1] `ReviewService.SetLesson` (SQL зняття — `LessonRepository.WithdrawPending` з фази 2, тож `ReviewRepository.cs` без змін): при `false` — `pending` → `withdrawn` у тій самій транзакції; решта поведінки без змін
- [X] T010 [US1] `tests/Arv.Core.Tests/Lessons/LessonServiceProposeTests.cs`: усі сценарії US1 і FR-001–FR-005, FR-014 на `TempGitRepo` з реальним `submit` і тредом; `Requests` повертає тред після відхилення разом з приміткою; закрите рев'ю — Conflict; не позначений — Invalid; повтор неіснуючого/пошкодженого уроку; `SetLesson(false)` → `withdrawn`; `SetLesson(true)` повторно — тред знову чекає, якщо немає `approved`
- [X] T011 [P] [US1] `src/Arv.Cli/Output/LessonOutput.cs` (propose: TOON/JSON/людський за contracts/cli.md) і тексти в `src/Arv.Cli/Output/NextHints.cs` (`LessonProposeRemaining`, `LessonProposeDone`, `ApprovedWithLessons`, `PendingWithLessons(r)`, `LessonList`)
- [X] T012 [US1] `src/Arv.Cli/Commands/LessonCommand.cs` (підкоманда `propose`; `list` додається в T020), `--help` на кожному рівні, перевірки аргументів до `ctx.Store`; рядок `new LessonCommand(),` у `CommandRegistry.cs` між `InitCommand` і `ReplyCommand`
- [X] T013 [US1] `src/Arv.Cli/Output/ShowOutput.cs`: необов'язковий параметр уроків у `Toon/Json/Human` і `Next` (R-SHOW-1); `ShowCommand.cs`, `WaitCommand.cs` (і шлях таймауту) передають `LessonService.Requests`; без уроків — побайтово як було
- [X] T014 [US1] `tests/Arv.Cli.Tests/LessonCommandTests.cs` (propose: усі рядки таблиці помилок contracts/cli.md, вивід TOON/JSON/людський, `.arv/` не створюється на помилках аргументів, `waiting` і обидва `next`) і `tests/Arv.Cli.Tests/ShowLessonsTests.cs` (поле `lessons` у TOON/JSON/людському для `show` і `wait`; `next` для `approved`/`pending` з уроками; `changes_requested` без змін; регресія: наявні тести 002/005 зелені без змін очікувань — SC-004)

**Checkpoint**: зелені тести → `arv submit -m "007 phase 3: US1 propose"`, апрув, коміт.

## Phase 4: User Stories 2–3 — затвердження, файли, повтори (P1)

- [x] T015 [US2] `LessonService.Approve(thread, title?, body?)` і `Reject(thread, note)` (R-ATOMIC-1): `new` → `LessonId.FromTitle` + `MakeUnique` проти наявних файлів → `LessonFile.CreateNew` з походженням (`store_key`, рев'ю, тред, гілка рев'ю, файл і рядки треда) → `WriteAtomic` → `UPDATE` → `COMMIT`; `repeat` → `TryRead` (зник/пошкоджений → Invalid, `pending` лишається) → `AddOccurrence` → запис; правка `title/body` для `repeat` → Invalid; ідемпотентність за походженням з тими самими `store_key`/рев'ю/тредом
- [x] T016 [US2] [US3] `tests/Arv.Core.Tests/Lessons/LessonServiceApproveTests.cs`: US2-1…5, US3-1…5; правка людини потрапляє у файл, `approved_title/body` збережено; дві назви з однаковим id → `-2`, перший файл байт-у-байт той самий; повтор зберігає ручні правки тіла й невідомі ключі; ідемпотентність (файл записано, пропозиція лишилась `pending` — симуляція через пряме відновлення стану в тесті) не подвоює лічильник; збій запису (тека тільки для читання на macOS; на Windows — `Inconclusive`) лишає `pending` і без тимчасових файлів; `TempGitRepo.Snapshot()` до/після: змінено лише `.arv/` (SC-006); дерево знімка `submit` без змін після затвердження (FR-023)
- [x] T017 [US2] `src/Arv.Core/Reviews/StoreChangeFeed.cs` (R-FEED-1: `LessonUpdated` у кінці переліку, параметр `LessonStatus` з типовим `null`, водяні знаки `lesson_proposal`) + `tests/Arv.Core.Tests/Lessons/LessonFeedTests.cs` (нова, `superseded`+`pending`, `approved`, `withdrawn` разом з `ThreadUpdated`; порядок)
- [x] T018 [US2] REST (contracts/rest-api.md): `ApiDtos.cs` (`LessonProposalDto`, `ThreadDto.Lesson`, `ApproveLessonRequest`, `RejectLessonRequest`), `ApiJsonContext.cs`, новий `src/Arv.Cli/Daemon/Api/LessonEndpoints.cs` (approve, reject), мапа в `DaemonHost.cs`; `ReviewReadEndpoints`/`ReviewWriteEndpoints` віддають `Thread` з `lesson` (через `LessonService.Current`); `EventHub.ToFrame` → `lesson.updated`
- [x] T019 [US2] `tests/Arv.Cli.Tests/Daemon/LessonsApiTests.cs`: approve без змін і з правкою, лише `title` без `body` → 400 `invalid_request`, reject без/з приміткою, немає `pending` → 400 `invalid`, закрите → 409, невідомий ключ → 400, чужий `Origin` → 403; `Thread.lesson` у `GET /api/reviews/{id}` і `null` для непозначених; SSE `lesson.updated` після `arv lesson propose` з іншого процесу ≤ 1 с (SC-002); оновити вбудований у `tests/Arv.Cli.Tests/Daemon/ContractExamplesTests.cs` приклад `Thread` ключем `"lesson": null` (і `lesson` у переліку `Nullable` з видом `Object`) та інші тести, що порівнюють `Thread` повністю; контракти 003 не змінюються, доповнення живе в `specs/007-lessons/contracts/rest-api.md`

**Checkpoint**: зелені тести → `arv submit -m "007 phase 4: US2-US3 approve, files, repeats"`, апрув, коміт.

## Phase 5: User Story 4 — перелік (P2)

- [ ] T020 [US4] `arv lesson list` у `LessonCommand.cs` + `LessonOutput` (list: TOON/JSON/людський, `skipped`), `LessonService.List()`; `GET /api/lessons` у `LessonEndpoints.cs` (`LessonDto`, `LessonOccurrenceDto`, `LessonListDto`)
- [ ] T021 [US4] Тести: `LessonCommandTests` (list: порожньо, без теки — тека не створюється й база не відкривається, порядок, пропущені, кирилична назва, `--format json`), `LessonsApiTests` (`GET /api/lessons` з походженнями й `skipped`; ручна правка тексту видна — US4-4); продуктивність: `arv lesson list` на 500 файлах ≤ 200 мс (plan, Performance Goals)

**Checkpoint**: зелені тести → `arv submit -m "007 phase 5: US4 list"`, апрув, коміт.

## Phase 6: UI (US1–US5 у браузері)

- [ ] T022 [US5] `POST /api/threads/{t}/lesson` (`AuthorAndApprove`/`AuthorRepeatAndApprove` у `LessonService`, одна транзакція; `pending` агента → `superseded`) + тести ядра й REST
- [ ] T023 [P] web: `src/api/types.ts` (`LessonProposal`, `Lesson`, `Thread.lesson`, `'lesson.updated'` в `API_EVENT_TYPES`), `src/api/client.ts` (`approveLesson`, `rejectLesson`, `authorLesson`, `getLessons`), `src/lib/route.ts` (`{kind: 'lessons'}` ↔ `/lessons`), `src/lib/lessons.ts` (похідний стан блоку: `none | waiting | proposed | approved | rejected | withdrawn`), `src/lib/refetch.ts` (`lessons`-маршрут перечитує на відомі події); тести Vitest для route, lessons, refetch; `Thread.lesson` — обов'язковий `LessonProposal | null`, тож оновити фікстури `Thread` у `src/lib/threads.test.ts`, `placement.test.ts` та інших тестах (`lesson: null`), щоб `tsc -b` і `npm run build` лишались зеленими
- [ ] T024 web: `src/ui/LessonPanel.tsx` у `ThreadCard.tsx` (стани за FR-022; «Approve», «Edit» → форма назви й тексту → «Approve», «Reject» → примітка → підтвердити; повтор — посилання на урок і поточний лічильник з `GET /api/lessons`; «Write it yourself» для `waiting`), `src/ui/LessonsPage.tsx` (перелік з лічильником, текстом `whitespace-pre-wrap`, походженнями з посиланнями на `/reviews/{r}` лише коли рев'ю є в цьому worktree), маршрут у `App.tsx`, посилання «Lessons» у `Layout.tsx`; візуальна мова 004 (нейтральна палітра, індиго-акцент, бурштиновий для уроку, світла й темна теми); після запису — перечитати стан
- [ ] T025 Перевірка в браузері (вбудований браузер, тимчасовий репозиторій, `arv serve` зі збірки 007): US1-5 (пропозиція з CLI з'являється ≤ 1 с), US2 approve/edit/reject, US3 повтор, US4 сторінка `/lessons`, US5 «Write it yourself»; скріншоти світлої й темної тем у `specs/007-lessons/quickstart.md`

**Checkpoint**: `dotnet test -p:ArvSkipWeb=true`, `npm test` зелені → `arv submit -m "007 phase 6: UI"`, апрув, коміт.

## Phase 7: Polish

- [ ] T026 `tests/Arv.Cli.Tests/LessonsDoneCriteriaTests.cs` (SC-001) на apphost: повний сценарій quickstart через процеси `arv` і REST тестового демона; файл з `count: 2`, два походження, `arv lesson list` → `count` 2
- [ ] T027 Оновити `specs/001-foundation/contracts/extension-points.md` (§4 міграція 0003; §8 «Уроки (007)» — `Arv.Core.Lessons`, `LessonService`, `StoreChangeKind.LessonUpdated`) і `specs/007-lessons/quickstart.md` «Фактичні результати» з фактичним виводом AOT-бінарника (osx-arm64)
- [ ] T028 Фінальна перевірка: `dotnet test` (з web), `cd web && npm test`, `ARV_PUBLISH_TEST=1 dotnet test` — 0 IL/AOT-попереджень; цифри в quickstart; нотатка в спільній теці сесій (номер міграції 0003, рядок `CommandRegistry`, перезбірка глобального `arv` після злиття)

**Checkpoint**: `arv submit -m "007 phase 7: done criteria, quickstart"`, апрув, коміт.

## Dependencies

- T002 → T007 → T008; T003 → T007; T004, T005 → T006 → T008, T015, T020.
- US1 (T008–T014) → US2/US3 (T015–T019) → US4 (T020–T021) → UI (T022–T025) → Polish.
- Паралельно: T003, T004, T005 (окремі файли); T011 разом з T008–T010; T023 разом з T022.

## Implementation Strategy

Фаза за фазою, кожна — окреме рев'ю в arv (етапи 3+ з процесу). MVP 007 — фази 2–4 (агентський цикл
повністю працює через CLI і REST); UI — фаза 6; завершення — фаза 7 (фаза 1 — лише базова точка, без окремого рев.ю).
