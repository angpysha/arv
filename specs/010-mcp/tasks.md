---
description: "Task list for 010 mcp"
---

# Tasks: MCP

**Input**: `specs/010-mcp/` — [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md),
[data-model.md](data-model.md), [contracts/mcp.md](contracts/mcp.md), [quickstart.md](quickstart.md).

**Tests**: обов'язкові (конституція VII, SC-001…SC-006). Тести пишуться разом з кодом задачі.

**Спільні правила для кожної задачі** (повторювати в кожному дорученні субагенту):

- Windows-сумісність (FR-020): шляхи лише через `Path.Combine`; вхід приймає `\r\n`, вивід — завжди `'\n'`
  (`WriteLine`/`Environment.NewLine` заборонені в `Mcp/` і `Output/`); ординальні порівняння;
  `CultureInfo.InvariantCulture`; Windows-специфічні тести — `Assert.Inconclusive` на інших ОС; не
  стверджувати, що Windows працює.
- AOT: без рефлексії, без `JsonSerializer` з типами (лише `JsonDocument`/`Utf8JsonWriter`); 0 попереджень.
- stdout сервера — лише протокол; жодних `Console.Write*` у `Mcp/`.
- Не змінювати `Arv.Core`, команди 002/005/006 (крім T010–T011), файли `Init*`, `Gate*`, `Serve*`, `Daemon/`.
- Збірка/тести: `dotnet build Arv.slnx -p:ArvSkipWeb=true`, `dotnet test -p:ArvSkipWeb=true`.

## Phase 1: Setup

- [x] T001 [P] Тестовий клієнт `tests/Arv.Cli.Tests/TestSupport/McpClient.cs`: над парою `Stream` пише запити/нотифікації рядками, читає рядки у фоні, `Request(method, paramsJson) → JsonElement` з очікуванням відповіді за `id` (тайм-аут), `Notify`, `ReadRawLines` для перевірки рамкування
- [x] T002 [P] `tests/Arv.Cli.Tests/TestSupport/McpProcess.cs`: запуск apphost `arv mcp` (як `ArvProcess`) з двоспрямованими stdin/stdout (UTF-8 без BOM), stderr окремо, `CloseStdin()`, `WaitForExit(timeout)`; повертає `McpClient` над потоками процесу

## Phase 2: Foundational — транспорт і протокол (етап рев'ю 3)

- [x] T003 `src/Arv.Cli/Mcp/JsonRpc.cs`: розбір рядка (`JsonDocument`, ліміт 4 MiB) у запит / нотифікацію / відповідь клієнта / невалідне повідомлення за contracts/mcp.md «Транспорт»; `id` як сирий токен (рядок або число, зокрема `0`); запис результату й помилки через `Utf8JsonWriter` в один рядок з `\n`, не-ASCII як є
- [x] T004 `src/Arv.Cli/Mcp/McpServer.cs`: цикл читання (`StreamReader` UTF-8, `\r\n`, порожні рядки пропускаються), методи `initialize` (узгодження версії, `serverInfo` з `VersionInfo`, `instructions`), `ping`, `tools/list`, `tools/call` (поки через `McpTools` без виконання), нотифікації, `-32601` для решти (зокрема `server/discover`); запис під замком; кінець stdin → повернення 0
- [x] T005 `src/Arv.Cli/Commands/McpCommand.cs` + рядок `new McpCommand(),` між `InitCommand` і `ReplyCommand` у `CommandRegistry.cs`: довідка, помилки аргументів (001 `ArgReader`), формат `Json` → JSON, інакше TOON; stdin/stdout процесу без BOM; `McpServer` не торкається `ctx.Repo`/`ctx.Store`
- [x] T006 [P] `tests/Arv.Cli.Tests/Mcp/McpProtocolTests.cs`: рамкування й `\r\n`; `initialize` для 4 підтримуваних версій, невідомої й відсутньої; `id` рядок/число/`0`; batch, не-JSON, довгий рядок, нотифікація без відповіді, відповідь клієнта ігнорується; `-32601` для `server/discover`; `tools/list` не створює `.arv/`; `arv mcp --help`, зайвий аргумент
- [x] T007 [P] `tests/Arv.Cli.Tests/Mcp/McpProcessTests.cs`: apphost — `initialize` + `tools/list` + закриття stdin → код 0 ≤ 1 с; stdout містить лише валідні рядки JSON-RPC; stderr порожній; вивід без BOM

**Checkpoint**: сервер відповідає на протокол; інструменти ще не виконуються.

## Phase 3: US1 + US2 + US3 — інструменти, паритет, межа безпеки (P1, етап рев'ю 4) 🎯 MVP

- [x] T008 `src/Arv.Cli/Mcp/McpTools.cs`: шість визначень (ім'я, опис, `inputSchema` з `additionalProperties: false`) за contracts/mcp.md; перевірка аргументів (невідома властивість, тип, `null`) з текстами контракту; побудова `argv` (`--format`, `--message=`, `--target=`, `--timeout=<сирий текст числа>`, `--fixed`, позиційні після `--`)
- [x] T009 `src/Arv.Cli/Mcp/ToolRunner.cs`: `Dispatcher.Run(argv, commands, ConsoleIo(StringWriter, StringWriter, cwd, env, stdoutIsRedirected: true))`; коди 0/2/3 → текст stdout, `isError:false`; 1 → stderr без кінцевого `\n`, `isError:true`; список команд на виклик: `CommandRegistry.All` + `ReviewsCommand` (у фазі 4 — власний `WaitCommand(token)` на виклик)
- [x] T010 [P] `src/Arv.Cli/Commands/ReviewsCommand.cs` (internal, не в `CommandRegistry`) + `src/Arv.Cli/Output/ReviewsOutput.cs`: TOON-таблиця/`reviews: []` і JSON за contracts/mcp.md «`reviews`», `next` для порожнього й непорожнього; `Human` = TOON (не досяжний з MCP); тести `tests/Arv.Cli.Tests/ReviewsOutputTests.cs` (порожньо, кілька рев'ю, кома й не-ASCII у гілці, JSON)
- [x] T011 Підключити `tools/call` у `McpServer` до `McpTools` + `ToolRunner` на пулі потоків (`Task.Run`), результат за contracts/mcp.md «Результат»; `-32602` для невідомого інструмента / неправильних `params`
- [x] T012 [P] `tests/Arv.Cli.Tests/Mcp/McpToolsTests.cs`: `tools/list` = рівно 6 інструментів у порядку контракту, схеми валідні JSON; невідомі імена (`set_verdict`, `close`, `init`, `approve`) → `-32602` без `.arv/`; помилки типів і невідомих полів; значення `--help`/`-x` у `review`, `thread`, `summary`, `message` не стають опціями; `reply` завжди дає автора `agent` (SC-003)
- [x] T013 [P] `tests/Arv.Cli.Tests/Mcp/McpParityTests.cs` (SC-002): ≥ 12 станів — немає рев'ю, `pending`, `changes_requested` з тредами і приміткою, без тредів з приміткою, без нічого, `approved`, `closed`, гейт відкритий і закритий, `wait` з `timeout: 0` на `pending`, неіснуючий тред, порожній текст відповіді, неправильний id, `submit` без змін; текст інструмента == stdout/stderr `Dispatcher.Run` з тими самими аргументами; для TOON і JSON
- [x] T014 `tests/Arv.Cli.Tests/Mcp/McpDoneCriteriaTests.cs` (SC-001): apphost `arv mcp` у `GateRepo`: `submit` → `changes_requested` з тредом через `ReviewService` → `wait` → `reply` з `fixed` → `submit` → `approved` → `wait` → `gate` (`open`) → справжній `git commit` і `arv gate --hook` для нього → дозвіл; стан бази: 2 раунди, тред `resolved`, коментар `agent`

**Checkpoint**: повний цикл через MCP проходить; вивід збігається з CLI.

## Phase 4: US4 — паралельність і скасування (P2, етап рев'ю 5)

- [x] T015 `src/Arv.Cli/Waiting/VerdictWaiter.cs`: `Wait(id, initial, timeout, CancellationToken = default)` — очікування через `token.WaitHandle.WaitOne`, після скасування `OperationCanceledException`; `src/Arv.Cli/Commands/WaitCommand.cs`: конструктор `WaitCommand(CancellationToken cancellation = default)`; вивід і коди CLI без змін; тест скасування в `tests/Arv.Cli.Tests/WaitCommandTests.cs`
- [x] T016 `McpServer`: активні виклики `id → CancellationTokenSource`; `notifications/cancelled` скасовує і прибирає відповідь; кінець stdin скасовує всі, чекає ≤ 1 с і повертає 0
- [x] T017 [P] `tests/Arv.Cli.Tests/Mcp/McpConcurrencyTests.cs` (SC-004): під час `wait` (`timeout: 30`) `ping` і `show` відповідають ≤ 1 с; скасування `wait` → немає відповіді, наступний `ping` ≤ 1 с; кінець stdin під час `wait` → вихід ≤ 1 с (у процесі й через apphost); два одночасні `submit` → коректні раунди; скасування невідомого id ігнорується

## Phase 5: US5 і Polish (етап рев'ю 6)

- [x] T018 Перевірка SC-006: тест `show` через MCP ≤ 1 с у репозиторії з 50 рев'ю (у `McpToolsTests` або окремо в `PerformanceTests`)
- [ ] T019 (частково: MCP-підключення в Claude Code підтверджено; повний живий цикл пропущено за рішенням власника 2026-12-06, автентифікація CLI протермінована; SC-001 — через apphost-тест) Живий прогін з Claude Code за quickstart: тимчасовий репозиторій, `--mcp-config` на тимчасовий файл (конфігурація користувача не змінюється), PATH з новим бінарником для хуків; записати фактичні результати в `quickstart.md`
- [x] T020 [P] Оновити `specs/001-foundation/contracts/extension-points.md`: розділ про 010 (`Mcp/`, `ReviewsCommand`, `WaitCommand(CancellationToken)`); `AGENTS.md` і хуки не змінюються
- [x] T021 Фінальна перевірка: `dotnet test -p:ArvSkipWeb=true`, `ARV_PUBLISH_TEST=1 dotnet test` (0 IL-попереджень), перевірка FR-021 (у `src/Arv.Cli/Mcp/` немає `System.Net`, сокетів і портів), фактичні цифри в `quickstart.md`

## Dependencies

- T001–T002 → тести фаз 2–5. T003 → T004 → T005; T006–T007 після T005.
- T008, T009, T010 → T011 → T012–T014.
- T015 → T016 → T017. Фаза 4 після фази 3 (той самий `McpServer.cs`).
- T018–T021 після фази 4.

## Parallel

- T001 ∥ T002; T006 ∥ T007; T010 ∥ (T008 → T009); T012 ∥ T013; T020 ∥ T019.
