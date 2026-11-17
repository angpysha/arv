---
description: "Task list for 005 agent-cli"
---

# Tasks: Agent CLI

**Input**: `specs/005-agent-cli/` — [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md),
[data-model.md](data-model.md), [contracts/cli.md](contracts/cli.md), [contracts/toon-api.md](contracts/toon-api.md),
[quickstart.md](quickstart.md).

**Tests**: обов'язкові (конституція VII, SC-001…SC-008). Тести пишуться разом з кодом задачі.

**Спільні правила для кожної задачі** (повторювати в кожному дорученні субагенту):

- Windows-сумісність (FR-026): шляхи лише через `Path.Combine`, без захардкодженого `/` у шляхах
  ФС; вивід CLI завжди `'\n'`, `Environment.NewLine` і `WriteLine` в `Output/` і нових командах
  заборонені; ординальні порівняння (`StringComparison.Ordinal`); `CultureInfo.InvariantCulture`
  для чисел; `git.exe` шукає лише `Git` з 001; Windows-специфічні тести — `Assert.Inconclusive` на
  інших ОС. Не стверджувати, що Windows працює.
- AOT: без рефлексії; 0 попереджень (TWAE з 001).
- Не чіпати файли 003 (`Serve*`, `Web/` крім читання, `specs/003-*`) і 006 (`Gate*`, `Init*`,
  `specs/006-*`). Зміни `Arv.Core` — лише в T011.
- Збірка/тести: `dotnet build Arv.slnx -p:ArvSkipWeb=true`, `dotnet test -p:ArvSkipWeb=true`.

## Phase 1: Setup

- [ ] T001 [P] Перенести фікстури TOON v4.4 (тег `v4.4.0`, коміт `d09c3d33`): 9 файлів `tests/fixtures/encode/*.json` → `tests/Arv.Cli.Tests/Toon/Fixtures/`, плюс `LICENSE` (MIT) і `README.md` з джерелом і комітом; додати їх у `tests/Arv.Cli.Tests/Arv.Cli.Tests.csproj` як `None` з `CopyToOutputDirectory=PreserveNewest` (R-TOON-4)
- [ ] T002 [P] Додати `src/Arv.Cli/Output/ExitCodes.cs` (`Ok=0`, `Error=1`, `ChangesRequested=2`, `Timeout=3`); `ShowCommand.ExitChangesRequested` лишити, але через `ExitCodes.ChangesRequested`

## Phase 2: Foundational (блокує US1 і зміни виводу)

- [ ] T003 Остаточні тексти `next` у `src/Arv.Cli/Output/NextHints.cs` за таблицею contracts/cli.md: `Pending(r)`, `ChangesRequested` (з тредами), `ChangesRequestedNote`, `ChangesRequestedBare`, `WaitTimeout(r)`, `ReplyRemaining`, `ReplyDone`; `Approved`, `Closed`, `Unchanged` без змін
- [ ] T004 `src/Arv.Cli/Output/ShowOutput.cs`: поле `note` після `verdict` (TOON, JSON — лише непорожнє; Human — `Note: <перший рядок>` другим рядком); `Next(state)` з варіантами `changes_requested` за відкритими тредами і приміткою; перевантаження `Toon/Json/Human(state, string next)` для таймауту `wait` (FR-011, FR-021)
- [ ] T005 Винести визначення рев'ю з `src/Arv.Cli/Commands/ShowCommand.cs` у новий `src/Arv.Cli/Commands/ReviewLookup.cs` (`Resolve(CommandContext, string? id, string commandName) → ReviewState`, тексти помилок 002 без змін); `ShowCommand` користується ним
- [ ] T006 Оновити тести 002 під нові `next` і додати тести `note`: `tests/Arv.Cli.Tests/ShowCommandTests.cs`, `SubmitCommandTests.cs`, `MultiProcessTests.cs` (лише очікувані рядки `next`; інші очікування не чіпати); нові випадки: примітка є/немає, з комою/переносом рядка, `changes_requested` без тредів з приміткою і без

**Checkpoint**: усі тести 002 зелені з новими текстами.

## Phase 3: User Story 1 — `arv wait` (P1) 🎯 MVP

**Goal**: блокування до вердикту з виводом `show` (FR-007…FR-014).
**Independent test**: окремий процес `wait` + вердикт з ядра → завершення ≤ 1 с, коди 0/2; таймаут → 3.

- [ ] T007 [US1] `src/Arv.Cli/Waiting/VerdictWaiter.cs`: `Wait(ArvStore, ReviewService, ReviewId, TimeSpan timeout) → (ReviewState State, bool TimedOut)`; перший `Get`; окреме з'єднання з `PRAGMA data_version` кожні `PollInterval` (internal, типово 250 мс); `Get` при зміні і на дедлайні; дедлайн за `Stopwatch`; `SQLITE_BUSY`/`SQLITE_LOCKED` — пропуск циклу (R-WAIT-1…3); `wait` нічого не пише
- [ ] T008 [US1] `src/Arv.Cli/Commands/WaitCommand.cs`: аргументи `[<id>] [--timeout N]`, `--help`; перевірка `--timeout` (0…86400, типово 90) до звернення до бази; `ReviewLookup`; Human — рядок у stderr перед очікуванням (крім `--timeout 0`); вивід через `ShowOutput` (таймаут — з `NextHints.WaitTimeout`); коди за contracts/cli.md
- [ ] T009 [US1] Тести в процесі `tests/Arv.Cli.Tests/WaitCommandTests.cs`: вердикт уже є (approved → 0, changes_requested → 2, stdout == `show`), закрите рев'ю (як `show`), `--timeout 0` → 3 одразу, `--timeout 1` → 3 за 1–2 с, вердикт з іншого потоку під час очікування, новий раунд під час очікування (чекає далі), `--format json` == JSON `show`, помилки аргументів і id (тексти contracts/cli.md), `.arv/` не створюється при помилці аргументів, інше з'єднання тримає `BEGIN IMMEDIATE` під час очікування — `wait` не падає і прокидається після звільнення (FR-013)
- [ ] T010 [P] [US1] Багатопроцесні тести `tests/Arv.Cli.Tests/WaitProcessTests.cs` через `ArvProcess`: процес `arv wait --timeout 20` + вердикт через `ReviewService.SetVerdict` з тесту → вихід ≤ 1 с після запису, коди 0 і 2, 5 повторів (SC-002); `wait --timeout 2` без вердикту → код 3 за 2–3 с (SC-003); процесорний час процесу `wait --timeout 5` (`Process.TotalProcessorTime`) < 5% від 5 с як груба перевірка SC-006 (ціль ≤ 1%, межа з запасом проти шуму старту процесу)

## Phase 4: User Story 2 — `arv reply` (P1)

**Goal**: відповідь агента в треді, `--fixed` атомарно (FR-015…FR-018).
**Independent test**: тред через ядро → `arv reply t<n> -m … [--fixed]` → коментар `agent`, статус, вивід.

- [ ] T011 [US2] Ядро: `ReplyResult` у кінці `src/Arv.Core/Reviews/Entities.cs`; `ReviewService.Reply(ThreadId, Author, string body, bool resolve)` одразу після `AddComment` у `src/Arv.Core/Reviews/ReviewService.cs` через `InThreadTransaction` (перевірки як у `AddComment`; `UpdateThreadStatus(Resolved)` за `resolve`) (R-REPLY-1)
- [ ] T012 [US2] `tests/Arv.Core.Tests/ReviewServiceReplyTests.cs`: коментар + resolved в одній транзакції; без `resolve` статус не змінюється; `resolved` лишається `resolved`; NotFound/Conflict(закрите)/Invalid(порожнє тіло) — нічого не записано; коментар прив'язаний до останнього раунду
- [ ] T013 [US2] `src/Arv.Cli/Output/ReplyOutput.cs` (TOON/JSON/Human за contracts/cli.md, `next` за `open`) і `src/Arv.Cli/Commands/ReplyCommand.cs` (`<thread> -m|--message <text> [--fixed]`, `--help`, перевірки до звернення до бази, `ReviewService.Reply` + `Get` для `open`)
- [ ] T014 [US2] `tests/Arv.Cli.Tests/ReplyCommandTests.cs`: успіх з/без `--fixed` (TOON, JSON, Human), `open` і обидва `next`, багаторядковий текст зберігається як є, усі помилки з contracts/cli.md (код 1, stdout порожній, база без змін), `show` після `--fixed` не показує тред; `reply` у процесі `arv` завершується < 300 мс після прогріву (SC-006, медіана з 5)
- [ ] T015 Додати `new ReplyCommand(),` і `new WaitCommand(),` у `src/Arv.Cli/Commands/CommandRegistry.cs` (алфавітний порядок); перевірити `arv --help` (тест у `tests/Arv.Cli.Tests/VersionAndHelpTests.cs`, якщо там перелічено команди)

## Phase 5: User Story 3 — повний TOON-енкодер (P1)

**Goal**: енкодер TOON v4.4 (FR-001…FR-006), `ToonWriter` — фасад без зміни виводу.
**Independent test**: 160/160 фікстур; тести 002 `ToonWriterTests` і виводу `submit`/`show` без змін.

- [ ] T016 [P] [US3] `src/Arv.Cli/Output/Toon/ToonValue.cs` (`ToonValue`, `ToonPrimitive`, `ToonObject`, `ToonArray`), `ToonOptions.cs`, `ToonNumber.cs` (канонічні числа §2: `long`; `double` — NaN/∞ → null, -0 → 0, розгортання експоненти в `[1e-6, 1e21)`, інакше `1e-7`/`1e+21`)
- [ ] T017 [US3] `src/Arv.Cli/Output/Toon/ToonEncoder.cs`: ключі §7.3, рядки §7.2/§7.1 (роздільник документа, U+FEFF для кореня, непарний сурогат → помилка), поля, keyed tabular §9.5, inline §9.1, tabular з вкладеними групами §9.3, list form §9.4 і §10 (перше поле на рядку з дефісом, d+1/d+2), масиви в масивах §9.2 (`- [0]:`), корінь (об'єкт, масив, примітив), роздільники `\t`/`|` у заголовках, `IndentSize`; без кінцевого `\n`
- [ ] T018 [US3] Тести `tests/Arv.Cli.Tests/Toon/ToonFixtureTests.cs` (файл+індекс як ім'я, `minSpecVersion` > 4.4 — пропуск, мета 160/160) і `tests/Arv.Cli.Tests/Toon/ToonEncoderTests.cs` (непарний сурогат, дублікат ключа, експонентні числа, NaN, -0, `long.MinValue`, порожні корені, ключ з цифрою)
- [ ] T019 [US3] `src/Arv.Cli/Output/ToonWriter.cs` → фасад над `ToonEncoder` (R-TOON-5): ті самі методи, суворі ключі `^[A-Za-z_][A-Za-z0-9_.]*$`, `ToString()` = документ + `\n`, новий `Field(string, ToonValue)`; `ToonCell` без змін; `tests/Arv.Cli.Tests/ToonWriterTests.cs` — наявні тести без змін + `Field(ToonValue)` і ключ з цифрою → `ArgumentException`

## Phase 6: Polish

- [ ] T020 [P] `tests/Arv.Cli.Tests/AgentLoopTests.cs` (SC-007): `submit` → тред людини і `changes_requested` (ядро) → `wait` (2) → `reply --fixed` → `submit` → `approved` → `wait` (0), через процес `arv`
- [ ] T021 [P] `tests/Arv.Cli.Tests/WorkTreeUntouchedTests.cs`: + `wait --timeout 0` і `reply` не змінюють робоче дерево, індекс, HEAD і refs (SC-004 002)
- [ ] T022 [P] Документація спільних контрактів: `specs/002-review-core/contracts/core-api.md` (+ `Reply`, `ReplyResult`, позначка 005), `specs/002-review-core/contracts/cli.md` (позначка: остаточні `next` і `note` — у 005 contracts/cli.md)
- [ ] T023 Повний прогін: `dotnet test -p:ArvSkipWeb=true`, `ARV_PUBLISH_TEST=1 dotnet test -p:ArvSkipWeb=true`, `dotnet publish src/Arv.Cli -c Release -r osx-arm64` з підрахунком `IL[0-9]{4}` = 0
- [ ] T024 Пройти quickstart.md §3 на AOT-бінарнику і заповнити «Фактичні результати»; нотатка `005-progress.md` у спільній теці сесій; коміт у гілку worktree

## Dependencies

- T001, T002 — без залежностей.
- T003 → T004 → T005 → T006.
- US1: T004, T005 → T007 → T008 → T009; T010 після T008 і T015.
- US2: T011 → T012; T011, T003 → T013 → T014 (після T015).
- T015 після T008 і T013.
- US3: T016 → T017 → T018; T017 → T019. US3 не залежить від US1/US2 (інші файли).
- Polish: T020, T021 після T015 і T019; T022 після T011; T023 після всього; T024 останній.

## Parallel Execution Examples

- Хвиля A (субагенти, непересічні файли): T001 + T016→T017→T018 (енкодер) | T011→T012 (ядро reply) | я: T002, T003→T006.
- Хвиля B: T007→T009 (wait) | T013→T014 (reply CLI) | T019 (фасад, після T017).
- Хвиля C: T015 (я), потім T010 | T020 | T021 | T022 паралельно.

## Implementation Strategy

MVP — US1 (`wait`) поверх нових `next`/`note` (Phase 2). US2 і US3 незалежні й ідуть паралельно.
Критерій готовності 005 перевіряють T009/T010 (`wait`) і T006/T009 (форма §4.3).
