---
description: "Task list for 003 daemon-api"
---

# Tasks: Daemon API

**Input**: `specs/003-daemon-api/` — [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md),
[data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: обов'язкові — критерій готовності плану (SC-001) і принцип VII. Тести кожного
ендпоінта на `TempGitRepo` з реальним HTTP.

**Спільні правила для кожної задачі** (повторюються в кожному дорученні субагенту):

- Windows-сумісність (FR-038): `Path.Combine`, жодного захардкодженого `/` у шляхах ОС; `git.exe`
  через спільний `Git`; `\r\n` у виводі git; ординальні порівняння (`StringComparison.Ordinal`);
  `CultureInfo.InvariantCulture`; гілки `OperatingSystem.IsWindows()`, де поведінка різниться.
  Windows-only тести → `Assert.Inconclusive`. На Windows не запускати й не стверджувати.
- AOT: жодної рефлексії; JSON лише через `ApiJsonContext` (source gen); 0 попереджень (TWAE).
- Не чіпати файли 005/006 (`Commands/Wait*`, `Reply*`, `Gate*`, `Init*`, `Output/ToonWriter.cs`) і
  наявні сигнатури `Arv.Core`. Міграцій не додавати.
- Збірка для тестів: `dotnet test` (вебчастина збирається; без npm —
  `-p:ArvSkipWeb=true`, тоді тести статики з `EmbeddedWeb` дають Inconclusive).

## Format: `[ID] [P?] [Story] Description`

## Phase 1: Setup

- [X] T001 Додати `<FrameworkReference Include="Microsoft.AspNetCore.App" />` у src/Arv.Cli/Arv.Cli.csproj; переконатися, що `dotnet build` і наявні тести зелені (R-HOST-1)

---

## Phase 2: Foundational (блокує всі історії)

Ядро (додатки за [core-api-additions.md](contracts/core-api-additions.md)) і каркас демона.

- [X] T002 [P] Додати `ReviewSummary` (src/Arv.Core/Reviews/ReviewSummary.cs), `ReviewService.List()` і `ReviewService.GetThread(ThreadId)` (src/Arv.Core/Reviews/ReviewService.cs, SQL у src/Arv.Core/Reviews/ReviewRepository.cs): одне з'єднання, одна read-транзакція, без N+1, `NotFound` для неіснуючого треда; тести tests/Arv.Core.Tests/ReviewServiceListTests.cs (порожньо, порядок id спадно, latest round, open_threads, GetThread з коментарями, NotFound)
- [X] T003 [P] Реалізувати `StoreChangeKind`, `StoreChange`, `StoreChangeFeed` у src/Arv.Core/Reviews/StoreChangeFeed.cs (R-SQL-DV-1: власне з'єднання, `PRAGMA data_version` в автокомміті, знімок водяних знаків у короткій read-транзакції лише після зміни, порядок подій за контрактом); тести tests/Arv.Core.Tests/StoreChangeFeedTests.cs: кожен вид зміни через `ReviewService` на іншому з'єднанні, відсутність подій без змін, нові треди/рев'ю/раунди без зайвих подій, повтор значення без події, кілька змін за одне опитування
- [X] T004 [P] Змінити `ArvStore.GitignoreContent` на `arv.db\narv.db-wal\narv.db-shm\ndaemon.*\n` і дописування відсутніх рядків у наявний `.arv/.gitignore` (src/Arv.Core/Storage/ArvStore.cs, контракт §3); оновити очікування в tests/Arv.Core.Tests/StoreOpenTests.cs; нові тести tests/Arv.Core.Tests/StoreGitignoreTests.cs (старий вміст 001 доповнюється, CRLF, без кінцевого `\n`, користувацькі рядки збережено, повторне відкриття нічого не дублює, файл лише для читання не валить відкриття — на Windows атрибут ReadOnly)
- [X] T005 [P] DTO відповідей і запитів та мапінг з ядра в src/Arv.Cli/Daemon/Api/ApiDtos.cs і `ApiJsonContext` у src/Arv.Cli/Daemon/Api/ApiJsonContext.cs за [rest-api.md](contracts/rest-api.md) і [serve-cli.md](contracts/serve-cli.md) (`daemon.json`, запис старту JSON): `snake_case`, усі ключі завжди, ids через `Format()`, переліки через `ToDbString()`, `UnmappedMemberHandling = Disallow`, `RespectNullableAnnotations`, `RespectRequiredConstructorParameters` (R-JSON-1)
- [X] T006 [P] Помилки і читання запитів: src/Arv.Cli/Daemon/Api/ApiErrors.cs (тіло `{"error":{code,message}}`, відображення `ReviewException.Kind` → 404/400/409, `SqliteException` BUSY → 503, інше → 500) і src/Arv.Cli/Daemon/Api/ApiRequests.cs (розбір `r_<n>`/`t<n>`/номера раунду з маршруту → 400 `invalid_id`; тіло через `DeserializeAsync` з `ApiJsonContext` → 400 `invalid_request` з текстом; `null`-тіло; PATCH через `JsonDocument`; query `from`/`to`)
- [X] T007 Каркас хоста: src/Arv.Cli/Daemon/DaemonOptions.cs, src/Arv.Cli/Daemon/DaemonHost.cs (`CreateSlimBuilder`, Kestrel на `IPAddress.Loopback`, 7878→0 фолбек або фіксований порт, `AddServerHeader=false`, журнал у stderr з фільтрами R-HOST-4, обробник винятків → `ApiErrors`, 404 `no_route` для `/api/*`, 405 з `Allow`), src/Arv.Cli/Daemon/Api/RequestGuards.cs (Host → 400 `bad_host`; запис з чужим `Origin` → 403; запис без JSON-типу → 415); `StartAsync` повертає запущений застосунок і фактичний порт (R-TEST-1). Залежить від T005, T006
- [X] T008 Тестова інфраструктура tests/Arv.Cli.Tests/TestSupport/TestDaemon.cs: `TempGitRepo` з гілкою і `submit` (через `ReviewService`), внутрішньопроцесний демон на порті 0, `HttpClient` з базовою адресою, помічники JSON (`JsonDocument`), SSE-читач з тайм-аутом (чекає `ready`, збирає кадри), `Dispose` зупиняє демон. Залежить від T007

**Checkpoint**: ядро й каркас готові — історії можна вести паралельно.

---

## Phase 3: User Story 1 — Людина запускає демон і відкриває UI (P1) 🎯 MVP

**Goal**: `arv serve` слухає `127.0.0.1`, пише `daemon.json`, віддає вбудований UI, прибирає за собою.

**Independent Test**: процес `arv serve` у тимчасовому репо → `daemon.json`, `/`, файл статики; SIGINT → код 0, файлу немає.

- [X] T009 [P] [US1] src/Arv.Cli/Daemon/DaemonFiles.cs: замок `.arv/daemon.lock` (`FileShare.None`, R-LOCK-1), атомарний запис `daemon.json` (`daemon.json.tmp` + `File.Move(overwrite: true)`), читання для повідомлення, видалення лише свого pid; тести tests/Arv.Cli.Tests/Daemon/DaemonFilesTests.cs
- [X] T010 [P] [US1] src/Arv.Cli/Daemon/StaticWeb.cs: static files з `IFileProvider` опцій (типово `EmbeddedWeb.Files`), SPA-фолбек `index.html` для GET/HEAD поза `/api`, `Cache-Control: no-cache` для `index.html`, 404 `web_ui_missing` без вебчастини, 405 для інших методів поза `/api`; під'єднати в `DaemonHost`; тести tests/Arv.Cli.Tests/Daemon/StaticWebTests.cs (власний `PhysicalFileProvider` у тимчасовій теці або тестовий провайдер; `/`, файл, маршрут UI, `/api/x` → 404 JSON, без вебчастини, `EmbeddedWeb` — Inconclusive, якщо не вкладено)
- [X] T011 [P] [US1] src/Arv.Cli/Daemon/BrowserLauncher.cs: `open` / `xdg-open` / `UseShellExecute` на Windows (R-PLAT-1), неуспіх → попередження в stderr; у тестах не викликається
- [X] T012 [US1] src/Arv.Cli/Commands/ServeCommand.cs і рядок `new ServeCommand(),` перед `ShowCommand` у src/Arv.Cli/Commands/CommandRegistry.cs: розбір `--port`/`--open` (`ArgReader`), репо й сховище, замок, старт хоста, `daemon.json`, запис старту (TOON через `ToonWriter`, JSON, людський), очікування зупинки, прибирання; тексти помилок за [serve-cli.md](contracts/serve-cli.md). Залежить від T007, T009, T010, T011
- [X] T013 [US1] Процесні тести tests/Arv.Cli.Tests/ServeCommandTests.cs через `ArvProcess` (довгоживучий процес, читання stdout до запису старту): запис старту TOON і `--format json`, `daemon.json` = pid/порт, `GET /` і `/api/reviews` відповідають, `--port` зайнятий → 1 з текстом, без `--port` при зайнятому 7878 → інший порт (якщо 7878 вільний на машині — тест сам займає його), другий `serve` → 1 з адресою, `kill -9` → новий старт успішний, SIGINT → код 0 і `daemon.json` немає (на Windows сигнали → Inconclusive), `git status --porcelain` не показує `daemon.*`, `arv --help` містить `serve`, поза репозиторієм → 1, `--port 0`/`70000`/`abc` → 1 з текстом контракту

---

## Phase 4: User Story 2 — UI читає рев'ю, раунди й diff (P1)

**Goal**: чотири GET-ендпоінти §4.4 з формою [rest-api.md](contracts/rest-api.md).

**Independent Test**: два `submit`, тред → відповіді збігаються з даними ядра.

- [X] T014 [P] [US2] src/Arv.Cli/Daemon/Api/ReviewReadEndpoints.cs: `GET /api/reviews`, `/api/reviews/{id}`, `/api/reviews/{id}/rounds/{n}/diff`, `/api/reviews/{id}/diff?from&to`; новий `ReviewService` на запит; реєстрація в `DaemonHost`
- [X] T015 [US2] tests/Arv.Cli.Tests/Daemon/ReviewsReadApiTests.cs: порожній перелік; перелік з кількома рев'ю (порядок, latest_round, open_threads); стан з раундами і тредами (відкриті й розв'язані, коментарі за id); diff раунду (added/modified/deleted/renamed, бінарний, рядки й номери, `from: null`); interdiff (`n<m`, `n>m`, `n=m` → `[]`); помилки: `r12`/`r_0` → 400 `invalid_id`, `r_99` → 404, раунд 9 → 404, `from` відсутній/`abc`/`0` → 400 `invalid_request`, ref знімка видалено → 404. Залежить від T008, T014

---

## Phase 5: User Story 3 — Людина коментує і виносить вердикт (P1)

**Goal**: чотири записувальні ендпоінти §4.4.

**Independent Test**: цикл тред → коментар → розв'язання → `changes_requested` → CLI-раунд 2 → `approved`; `arv show` бачить те саме.

- [X] T016 [P] [US3] src/Arv.Cli/Daemon/Api/ReviewWriteEndpoints.cs: `POST /api/reviews/{id}/threads` (201 + `Location`), `POST /api/threads/{id}/comments` (201), `PATCH /api/threads/{id}` (перевірка обох полів до запису, статус → урок, відповідь через `GetThread`), `POST /api/reviews/{id}/rounds/{n}/verdict` (відповідь — стан рев'ю); автор завжди `human`; реєстрація в `DaemonHost`
- [X] T017 [US3] tests/Arv.Cli.Tests/Daemon/ThreadsApiTests.cs і tests/Arv.Cli.Tests/Daemon/VerdictApiTests.cs: успіх кожного ендпоінта; поле `author`/невідомий ключ → 400; відсутнє поле, `null`, неправильний тип, невідомий `type`/`side`/`status` → 400 `invalid_request`; правила ядра (рядки поза файлом, бінарний файл, файл не в diff, порожнє тіло, `pending`, не останній раунд) → 400 `invalid`; неіснуючі → 404; закрите рев'ю (`ReviewService.Close`) → 409; PATCH порожній `{}` → 400; повний цикл SC-005 з `arv show` (процес) і SC-007 (робоче дерево не змінилось). Залежить від T008, T016

---

## Phase 6: User Story 4 — Живі оновлення (P2)

**Goal**: `GET /api/events` за [events.md](contracts/events.md), зміни з будь-якого процесу.

**Independent Test**: підписка → `arv submit` окремим процесом → `round.created` ≤ 1 с.

- [X] T018 [P] [US4] src/Arv.Cli/Daemon/Events/EventHub.cs (`IHostedService`-цикл кожні 250 мс з `StoreChangeFeed`, підписники — обмежені `Channel<string>` на 128, переповнення → відключення, кадри JSON через `ApiJsonContext`) і src/Arv.Cli/Daemon/Events/EventStream.cs (`GET /api/events`: `retry: 2000`, `ready`, кадри, `: ping` після 15 с, токен `RequestAborted` + `ApplicationStopping`, R-SSE-1); інтервали — у `DaemonOptions` (тести можуть скоротити ping); реєстрація в `DaemonHost`
- [X] T019 [US4] tests/Arv.Cli.Tests/Daemon/EventsApiTests.cs: `ready` першим і заголовки; кожен з п'яти типів подій (зміни через REST і через `ReviewService` на іншому з'єднанні); `submit` окремим процесом `arv` → `round.created` < 1 с, 10 повторів (SC-004); два підписники отримують ту саму подію; ping при скороченому інтервалі; відключення підписника не ламає інших; зупинка демона закриває потік швидко (< 1 с). Залежить від T008, T018

---

## Phase 7: User Story 5 — Захист від чужих сторінок (P2)

**Goal**: FR-035…FR-037 і загальні помилки API.

**Independent Test**: чужий `Host`/`Origin`/тип вмісту відхиляються, нічого не записано.

- [X] T020 [US5] tests/Arv.Cli.Tests/Daemon/GuardsTests.cs і tests/Arv.Cli.Tests/Daemon/ApiErrorsTests.cs: `Host` evil / інший порт / без порту → 400 `bad_host` для API, статики й SSE; `localhost:<port>` і `127.0.0.1:<port>` проходять; `Origin` чужий на POST/PATCH → 403, свій і відсутній → проходить, на GET не перевіряється; POST без `Content-Type` / `text/plain` → 415; жодного `Access-Control-*` у відповідях, `OPTIONS` → 405; невідомий `/api/x` → 404 `no_route`; `DELETE /api/reviews` → 405 з `Allow`; після кожної відмови база без змін; юніт-тест відображення `ApiErrors`: `SqliteException` з кодом 5 → 503 `busy`, `ArvException` → 500 `internal`. Залежить від T008 (і T014/T016 для реальних маршрутів)

---

## Phase 8: Polish & Cross-Cutting

- [X] T021 [P] tests/Arv.Cli.Tests/Daemon/ContractExamplesTests.cs: набір ключів і типи значень відповідей (`Review`, `Round`, `Thread`, `Comment`, `ReviewState`, `Diff`, `ReviewSummary`, помилка, кадри подій, `daemon.json`, запис старту JSON) точно збігаються з прикладами контрактів (SC-002)
- [X] T022 [P] tests/Arv.Cli.Tests/Daemon/DaemonPerformanceTests.cs: стан рев'ю з 20 тредами і diff раунду з 50 файлами < 300 мс (SC-006), старт демона < 1 с (SC-003)
- [X] T023 [P] Відобразити додатки ядра в specs/002-review-core/contracts/core-api.md (§6: `List`, `GetThread`, `ReviewSummary`, `StoreChangeFeed`) і specs/001-foundation/contracts/extension-points.md (§4 `.gitignore`, §5 використання `EmbeddedWeb` демоном, `FrameworkReference`)
- [X] T024 Повний прогін: `dotnet test` і `ARV_PUBLISH_TEST=1 dotnet test` зелені, AOT `osx-arm64` 0 `IL[0-9]{4}`; виконати [quickstart.md](quickstart.md) на AOT-бінарнику і заповнити розділ «Фактичні результати»
- [ ] T025 Оновити нотатки для паралельних сесій і закомітити все в гілку worktree

---

## Dependencies & Execution Order

- T001 → Phase 2. T002, T003, T004, T005, T006 — паралельно (різні файли). T007 ← T005, T006. T008 ← T007, T002.
- US1: T009, T010, T011 паралельно ← T007; T012 ← T009–T011; T013 ← T012.
- US2: T014 ← T007, T002; T015 ← T008, T014.
- US3: T016 ← T007, T002; T017 ← T008, T016.
- US4: T018 ← T007, T003; T019 ← T008, T018.
- US5: T020 ← T014, T016 (гварди — у T007).
- Polish ← усі історії.

Спільний файл `DaemonHost.cs`: T010, T014, T016, T018 лише додають по одному виклику реєстрації
(`StaticWeb.Map(app)`, `ReviewReadEndpoints.Map(app)`, …). Щоб паралельні субагенти не
конфліктували, T007 заздалегідь пише ці виклики з порожніми заглушками-класами, а задачі
наповнюють свої файли.

## Parallel Execution Examples

```text
Хвиля 1 (після T001): T002 | T003 | T004 | T005+T006 (один субагент)
Хвиля 2 (оркестратор): T007 → T008
Хвиля 3: T009+T011 | T010 | T014 | T016 | T018
Хвиля 4: T012 → T013 | T015 | T017 | T019
Хвиля 5: T020 | T021 | T022 | T023
Фінал (оркестратор): T024, T025
```

## Implementation Strategy

MVP — US1 (демон стартує й віддає UI) + US2 (читання): цього досить, щоб 004 показувала дані.
Далі US3 (записи) замикає цикл рев'ю в браузері; US4 і US5 — живі оновлення й захист. Кожна
хвиля закінчується перевіркою diff і тестів оркестратором.
