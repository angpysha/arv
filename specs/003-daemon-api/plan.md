# Implementation Plan: Daemon API

**Branch**: `003-daemon-api` (worktree `claude/003-daemon-api-775d8d`) | **Date**: 2026-11-17 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/003-daemon-api/spec.md`

## Summary

Локальний HTTP-демон `arv serve` поверх ядра 002:

- **Хост**: ASP.NET Core Minimal API на `WebApplication.CreateSlimBuilder` (§2 плану), Kestrel лише
  на `127.0.0.1`, порт 7878 або виділений системою. Плаский `Microsoft.NET.Sdk` +
  `FrameworkReference Microsoft.AspNetCore.App` (R-BUILD-2 001).
- **REST** §4.4 з явними DTO і source-generated JSON (`snake_case`), єдиним тілом помилок і
  відображенням `ReviewErrorKind` → 404/400/409. Кожен запит створює власний `ReviewService`.
- **SSE** `GET /api/events`: один цикл опитування `StoreChangeFeed` (ядро; `PRAGMA data_version` +
  водяні знаки, OQ-1) розсилає кадри в обмежені черги підписників.
- **Статика**: `EmbeddedWeb.Files` → static files + SPA-фолбек на `index.html`.
- **Безпека**: перевірка `Host`, `Origin` на записах, обов'язковий JSON-тип вмісту, без CORS.
- **`daemon.json`** атомарно, ексклюзивний `daemon.lock` проти другого демона, `.arv/.gitignore`
  доповнюється `daemon.*` (OQ-2).
- **Ядро** отримує лише додаткові `ReviewService.List`, `ReviewService.GetThread`,
  `StoreChangeFeed` і зміну `.gitignore` ([contracts/core-api-additions.md](contracts/core-api-additions.md)).

Технічні рішення перевірено спайком, див. [research.md](research.md).

## Рішення власника (контрольна точка 1)

OQ-1…OQ-4 закрито 2026-11-17 (рекомендовані варіанти), див. [spec.md](spec.md#clarifications);
перенесено в `docs/plan.md` §2, §4.4, §9.

Уточнення в межах рішень; власник затвердив їх на контрольній точці 2 (2026-11-17):

| № | Що | Чому |
|---|---|---|
| P-1 | Рядок `.arv/.gitignore` — `daemon.*`, а не `daemon.json` | крім `daemon.json` є `daemon.json.tmp` (атомарний запис) і `daemon.lock` (захист від другого демона); одне правило покриває всі три |
| P-2 | Додатково до `List()` — `ReviewService.GetThread(ThreadId)` | `PATCH /threads/{id}` повертає тред, а без нього не знайти рев'ю треда; додаткова операція читання |
| P-3 | Виявлення змін (`StoreChangeFeed`) живе в `Arv.Core`, а не в `Arv.Cli` | той самий принцип, що OQ-4: SQL схеми й відображення переліків лишаються в ядрі; тестується в `Arv.Core.Tests` |
| P-4 | `PATCH` зі статусом і уроком записується двома наявними операціями ядра, не однією транзакцією | не змінювати наявних операцій ядра; обидва значення перевіряються до запису; частковий результат можливий лише при закритті рев'ю між двома записами |

## Technical Context

**Language/Version**: C# latest, .NET 11 (SDK 11.0.100, як у 001/002).

**Primary Dependencies**: нових NuGet немає (принцип VI). Додається `FrameworkReference
Microsoft.AspNetCore.App` (частина спільного фреймворку .NET, рішення §2 плану, AOT перевірено в 001
і в спайку R-HOST-1). JSON — `System.Text.Json` source generator (BCL). Тести — справжній Kestrel на
`127.0.0.1:0` і `HttpClient`, без `Microsoft.AspNetCore.TestHost` (зайва залежність).

**Storage**: `.arv/arv.db` без змін схеми. Новий службовий стан — файли `.arv/daemon.json`,
`.arv/daemon.lock`.

**Testing**: MSTest 4.5.3. `Arv.Core.Tests`: `List`, `GetThread`, `StoreChangeFeed`, `.gitignore`.
`Arv.Cli.Tests`: інтеграційні тести кожного ендпоінта на `TempGitRepo` + внутрішньопроцесний
демон на виділеному порті; процесні тести `arv serve` через `ArvProcess` (старт, `daemon.json`,
другий демон, зупинка, SSE від окремого процесу `arv submit`).

**Target Platform**: macOS arm64 перевіряється локально; Windows x64 — CI після створення
репозиторію. Код пишеться під обидві (R-PLAT-1), але Windows не стверджується.

**Project Type**: CLI з вбудованим локальним вебсервером + бібліотека ядра.

**Performance Goals**: старт < 1 с (SC-003); подія ≤ 1 с від коміту (SC-004), опитування 250 мс;
стан рев'ю з 20 тредами і diff 50 файлів < 300 мс (SC-006).

**Constraints**:
- 0 IL2xxx/IL3xxx і 0 MSBuild-попереджень (TWAE з 001).
- Жодних змін поза `.arv/` і `refs/arv/` (SC-007).
- Лише `127.0.0.1`, без вихідних з'єднань.
- Без рефлексії: DTO і `JsonSerializerContext`, переліки через `ToDbString`.
- stdout `serve` — лише запис старту; усе інше — stderr.

**Scale/Scope**: близько 15 нових C#-файлів продакшн-коду в `Arv.Cli/Daemon`, 3 у `Arv.Core`,
близько 120 нових тестів.

## Constitution Check

*GATE: перевірено до Phase 0 і повторно після Phase 1.*

| Принцип | Як дотримано | Статус |
|---|---|---|
| I. Local-first | Kestrel лише на `IPAddress.Loopback`; перевірка `Host` (DNS rebinding), `Origin` і JSON-типу на записах, без CORS (FR-035…FR-037); жодних вихідних з'єднань; `--open` лише запускає браузер системи | ✔ |
| II. AOT без компромісів | slim-білдер, власна таблиця маршрутів без RDG (R-HOST-5), source-gen JSON, DTO без поліморфізму; тест публікації рахує `IL[0-9]{4}`; спайк R-HOST-1 — 0 попереджень | ✔ |
| III. Агент — користувач першого класу | `serve` друкує компактний запис старту (TOON/JSON/людський), коди 0/1 задокументовано ([serve-cli.md](contracts/serve-cli.md)); `next` для довгоживучого процесу недоречний | ✔ |
| IV. Не чіпати роботу користувача | записи лише через ядро; службові файли лише в `.arv/`; `.gitignore` у `.arv/` доповнюється, решта рядків не чіпається; тест SC-007 на кожному сценарії | ✔ |
| V. Гейт не залежить від агента | демон гейта не торкається; гейт (006) працює без демона | ✔ (н/з) |
| VI. Мінімум залежностей | нових пакетів немає; `Microsoft.AspNetCore.App` — фреймворк, зафіксований §2; TestHost не додається | ✔ |
| VII. Тести на реальному git | усі тести API на `TempGitRepo` з реальним `submit`; SSE перевіряється з окремим процесом `arv` | ✔ |
| Делегування субагентам | спайк Phase 0 — субагент, ключові твердження відтворено оркестратором; реалізація хвилями `[P]` з непересічними файлами ([tasks.md](tasks.md)) | ✔ |

Порушень немає; Complexity Tracking порожній.

## Project Structure

### Documentation (this feature)

```text
specs/003-daemon-api/
├── spec.md
├── plan.md                         # цей файл
├── research.md                     # Phase 0 (спайк)
├── data-model.md                   # Phase 1
├── quickstart.md                   # Phase 1; «Фактичні результати» після реалізації
├── contracts/
│   ├── rest-api.md                 # REST для 004
│   ├── events.md                   # SSE для 004
│   ├── serve-cli.md                # arv serve, daemon.json
│   └── core-api-additions.md       # List, GetThread, StoreChangeFeed, .gitignore
├── checklists/requirements.md
└── tasks.md                        # Phase 2
```

### Source Code (repository root)

```text
src/Arv.Core/
├── Reviews/
│   ├── ReviewService.cs             # + List(), GetThread() (додатково)
│   ├── ReviewRepository.cs          # + SQL для List, GetThread
│   ├── ReviewSummary.cs             # нове: record ReviewSummary
│   └── StoreChangeFeed.cs           # нове: StoreChangeKind, StoreChange, StoreChangeFeed
└── Storage/ArvStore.cs              # GitignoreContent + дописування рядків

src/Arv.Cli/
├── Arv.Cli.csproj                   # + FrameworkReference Microsoft.AspNetCore.App
├── Commands/
│   ├── CommandRegistry.cs           # + new ServeCommand(), (перед ShowCommand)
│   └── ServeCommand.cs              # розбір опцій, життєвий цикл, запис старту
└── Daemon/
    ├── DaemonHost.cs                # збирає WebApplication: Kestrel, порт, middleware, маршрути
    ├── DaemonOptions.cs             # repo, store, git, порт, файли статики, інтервал опитування
    ├── DaemonFiles.cs               # daemon.lock, daemon.json (атомарно), читання для помилки
    ├── BrowserLauncher.cs           # --open: macOS / Linux / Windows
    ├── Api/
    │   ├── ApiJsonContext.cs        # JsonSerializerContext, snake_case
    │   ├── ApiDtos.cs               # відповіді й запити, мапінг з ядра
    │   ├── ApiErrors.cs             # тіло помилки, відображення винятків
    │   ├── ApiRequests.cs           # читання тіла, суворий розбір, id з шляху
    │   ├── ApiRouter.cs             # власна таблиця маршрутів /api: 404 no_route, 405 + Allow (R-HOST-5)
    │   ├── RequestGuards.cs         # Host, Origin, Content-Type
    │   ├── ReviewReadEndpoints.cs   # реєстрація GET-маршрутів §4.4
    │   ├── ReviewWriteEndpoints.cs  # реєстрація POST/PATCH-маршрутів §4.4
    │   └── Endpoints/               # по файлу на маршрут: static class з Map і HandleAsync (рефакторинг 2026-12-04)
    ├── Events/
    │   ├── EventHub.cs              # цикл опитування StoreChangeFeed, підписники, ping
    │   └── EventStream.cs           # GET /api/events, формат кадрів
    └── StaticWeb.cs                 # static files + SPA-фолбек + web_ui_missing

tests/Arv.Core.Tests/
├── ReviewServiceListTests.cs
├── StoreChangeFeedTests.cs
└── StoreGitignoreTests.cs

tests/Arv.Cli.Tests/
├── TestSupport/TestDaemon.cs        # внутрішньопроцесний демон на 127.0.0.1:0 + HttpClient + SSE-читач
├── TestSupport/ServeProcess.cs      # процес arv serve: запис старту, SIGINT, kill
├── Daemon/DaemonHostSmokeTests.cs
├── Daemon/ReviewsReadApiTests.cs    # GET /reviews, /reviews/{id}, diff, interdiff
├── Daemon/ThreadsApiTests.cs        # POST threads, POST comments, PATCH thread
├── Daemon/VerdictApiTests.cs
├── Daemon/ApiErrorsTests.cs         # відображення винятків → HTTP (503 busy, 500 internal, …)
├── Daemon/GuardsTests.cs            # Host, Origin, CORS
├── Daemon/EventsApiTests.cs         # ready, усі типи подій, ping, кілька підписників
├── Daemon/StaticWebTests.cs
├── Daemon/DaemonFilesTests.cs
├── Daemon/ContractExamplesTests.cs  # форми JSON відповідають прикладам contracts/
└── ServeCommandTests.cs             # процесні: старт, порт, другий демон, SIGINT, SSE від arv submit
```

**Structure Decision**: увесь демон — у `src/Arv.Cli/Daemon/` (хост демона за §3 плану живе в
`Arv.Cli`); ядро отримує лише додаткові операції. Файли 005 (`Commands/Wait*`, `Reply*`,
`Output/ToonWriter.cs`) і 006 (`Gate*`, `Init*`) не чіпаються. `ToonWriter` лише використовується.

## Complexity Tracking

Порожньо.
