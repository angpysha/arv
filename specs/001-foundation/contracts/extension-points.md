# Contract: точки розширення для спек 002–006

Внутрішній контракт між фундаментом і наступними спеками. Синхронізовано з реалізацією 001
(2026-11-15); зміна після 001 узгоджується з адвайзором (спільний код, розділ 6 плану).

Простори імен: `Arv.Cli.Cli` (диспетчер, контекст), `Arv.Cli.Commands` (реєстр), `Arv.Cli.Web`,
`Arv.Core` (`ArvException`, `UtcTimestamp`, `Git`, `GitResult`, `RepoInfo`, `RepoLocator`),
`Arv.Core.Storage` (`ArvStore`).

## 1. Команда CLI (`Arv.Cli`)

```csharp
public interface ICommand
{
    string Name { get; }          // "submit"
    string Summary { get; }       // один рядок для arv --help
    int Run(CommandContext ctx);  // повертає код виходу з розділу 4.3 плану
}
```

Додавання команди:

1. Новий файл `src/Arv.Cli/Commands/<Name>Command.cs` з реалізацією `ICommand`.
2. Один рядок у `src/Arv.Cli/Commands/CommandRegistry.cs`, у алфавітному порядку:
   `new SubmitCommand(),`.

Більше нічого не змінюється. Розбір аргументів команди — у самій команді через
`ctx.Args` (масив після імені команди) і допоміжний `ArgReader` з 001.

## 2. Контекст команди

```csharp
public sealed class CommandContext : IDisposable
{
    public CommandContext(IReadOnlyList<string> args, OutputFormat format, bool stdoutIsTerminal,
                          TextWriter @out, TextWriter err, string workingDirectory, Git? git = null);
    public IReadOnlyList<string> Args { get; }     // аргументи після імені команди
    public OutputFormat Format { get; }            // Toon | Json | Human (з --format і isatty)
    public bool StdoutIsTerminal { get; }
    public TextWriter Out { get; }                 // stdout
    public TextWriter Err { get; }                 // stderr
    public string WorkingDirectory { get; }
    public RepoInfo Repo { get; }                  // лінивий; кидає ArvException поза репо
    public ArvStore Store { get; }                 // лінивий; відкриває/мігрує .arv/arv.db
    public Git Git { get; }                        // (002) той самий екземпляр, що для Repo/Store
    public void Dispose();                         // закриває Store; викликає диспетчер після Run
}
```

Розбір аргументів команди — `ArgReader` (`Arv.Cli.Cli`); його помилки — `ArvException` з текстами з
[cli.md](cli.md).

- `Repo` і `Store` обчислюються при першому зверненні; команда, що їх не чіпає (як `--version`),
  не викликає `git` і не створює `.arv/`.
- `ArvException(message)` будь-де → диспетчер друкує `arv: <message>` у stderr і повертає 1.
  Інший виняток → те саме, стек лише з `--debug`/`ARV_DEBUG=1`.

## 3. Репозиторій (`Arv.Core`)

```csharp
public sealed record RepoInfo(string Root, string GitDir);   // абсолютні нативні шляхи
public static class RepoLocator { public static RepoInfo Locate(string workingDirectory, Git git); }
public sealed class Git
{
    public Git(string? searchPath = null, IReadOnlyDictionary<string, string>? environment = null);
    public string ExecutablePath { get; }                                  // git / git.exe з PATH
    public GitResult Run(string workingDirectory, params string[] args);   // LC_ALL=C, \r\n → \n
    // (002) env/stdin на один виклик; options не null
    public GitResult Run(string workingDirectory, GitRunOptions options, params string[] args);
    // (002) stdout сирими байтами, без нормалізації \r\n; stderr нормалізований
    public GitRawResult RunRaw(string workingDirectory, GitRunOptions? options, params string[] args);
}
public sealed record GitResult(int ExitCode, string Stdout, string Stderr) { public bool Success { get; } }
public sealed record GitRunOptions                                          // (002)
{
    public IReadOnlyDictionary<string, string?>? Environment { get; init; } // null = прибрати змінну
    public byte[]? StandardInput { get; init; }
}
public sealed record GitRawResult(int ExitCode, byte[] Stdout, string Stderr) { public bool Success { get; } }
```

- (002) Порядок середовища: `LC_ALL=C`, далі env конструктора, далі `options.Environment`.

- `RepoLocator` робить один виклик `git rev-parse --is-bare-repository --is-inside-git-dir
  --absolute-git-dir --show-toplevel`. Усередині `.git/` `--show-toplevel` завершується кодом 128,
  тож корінь виводиться з git dir. Це важливо для 006: хук може запускатися з `.git/hooks`.
- `searchPath` і `environment` у `Git` — для тестів (порожній `PATH`, ізольований git config).

- `Git` — єдина точка запуску `git` CLI; спеки 002 і 006 додають свої операції поверх `Run`, без
  власних `Process.Start`.
- Шляхи в `RepoInfo` — нативні для ОС, абсолютні.

## 4. Сховище (`Arv.Core`)

```csharp
public sealed class ArvStore : IDisposable
{
    public static ArvStore Open(RepoInfo repo);           // створює .arv/, .gitignore, мігрує
    public SqliteConnection OpenConnection();             // нове з'єднання з PRAGMA foreign_keys/busy_timeout
    public string DatabasePath { get; }
    public int SchemaVersion { get; }
    public string StoreKey { get; }                       // (002) 12 hex з таблиці meta, ключ ref-ів
}
```

- (002) Міграція `0002_meta.sql` додає таблицю `meta (key, value)` з `store_key`; ref-и знімків
  мають вигляд `refs/arv/<store_key>/r_<id>/<n>` (`docs/plan.md` §4.2).
- (002) `ArvException` більше не `sealed`: від нього походить `ReviewException`.

- (003) `.arv/.gitignore` містить `arv.db`, `arv.db-wal`, `arv.db-shm`, `daemon.*`; `Open` дописує
  відсутні рядки в наявний файл, решту рядків не змінює. 006 (`arv init`) не переписує його цілком.
- Провайдер SQLite вибирається один раз у статичному ініціалізаторі сховища (R-SQL-1).
- Нова міграція: лише новий файл `src/Arv.Core/Storage/Migrations/NNNN_<назва>.sql`, де `NNNN` —
  цільова версія. Він вкладається автоматично (`LogicalName`
  `Arv.Core.Storage.Migrations.<файл>`); `Migrator` — `internal`, коду міняти не треба. У скрипті не
  писати `BEGIN`/`COMMIT` і `PRAGMA user_version` — це робить мігратор. Номери не повторюються;
  паралельні спеки, яким потрібна міграція, узгоджують номер з адвайзором.
- (007) Міграція `0003_lessons.sql` (схема v3) додає таблицю `lesson_proposal` (пропозиції уроків
  позначених тредів). Старіший бінарник (v2) базу v3 не відкриває: після злиття 007 глобальний `arv`
  перезбирається до першого запуску в будь-якому worktree (007 research R-SCHEMA-1).
- Скрипти міграцій виконуються через `ExecuteReader` + `NextResult` (R-SQL-3).
- Час записується через `UtcTimestamp.Now()` → `2026-11-15T20:52:03.123Z` (FR-018a).

## 5. Вкладена вебчастина (`Arv.Cli`)

```csharp
public static class EmbeddedWeb
{
    public static bool IsAvailable { get; }                    // є маніфест (web зібрано)
    public static IFileProvider Files { get; }                 // ManifestEmbeddedFileProvider("webroot")
    public static bool TryRead(string relativePath, out byte[] content);
    public static IReadOnlyList<string> List();               // усі файли, шляхи з '/', ординально
}
```

Спека 003 передає `EmbeddedWeb.Files` у `UseStaticFiles` (`src/Arv.Cli/Daemon/StaticWeb.cs`, через
`DaemonOptions.WebFiles`). `Arv.Cli.csproj` (003) має `<FrameworkReference Include="Microsoft.AspNetCore.App" />`;
хост демона живе в `src/Arv.Cli/Daemon/`.

## 6. Тестова інфраструктура (`tests/`)

- `TempGitRepo` — створює тимчасовий репозиторій (`git init`, локальні `user.name`/`user.email`,
  опційно перший коміт), видаляє його в `Dispose`; має `Snapshot()` стану робочого дерева,
  індексу і refs для перевірки SC-007.
- `TempGitRepo` (простір імен `Arv.TestSupport`) — у `tests/Arv.Core.Tests/TestSupport/`, до
  `Arv.Cli.Tests` підключений як linked-файл. API: `new TempGitRepo(withInitialCommit)`, `Root`
  (канонічний шлях від git), `PathOf`, `WriteFile`, `CreateDirectory`, `RunGit`, `RunGitIn`,
  `Snapshot()` (без `.arv/`), `GitEnvironment`; git ізольований від глобального/системного config.
  (002) `Snapshot(excludeArvRefs: true)` не враховує ref-и `refs/arv/`; `Commit(message)` —
  `add -A` + коміт, повертає sha; `SwitchNewBranch(name)`.
- `ArvProcess.RunExecutable(...)` → `ProcessResult(ExitCode, Stdout, Stderr)`; запускає apphost
  `arv`/`arv.exe` з bin тестів. `RepoRootFinder.Find()` — корінь репо (підйом до `Arv.slnx`).
- `Dispatcher.Run(string[] args, IReadOnlyList<ICommand> commands, ConsoleIo io)` — внутрішньопроцесний
  запуск; `new ConsoleIo(out, err, workingDirectory, getEnvironmentVariable, stdoutIsRedirected)`.
- `StubCommand(name, summary, run)` у `tests/Arv.Cli.Tests/TestSupport/` — команда-заглушка.
- (006) `GateRepo` (`Arv.TestSupport`, `tests/Arv.Core.Tests/TestSupport/GateRepo.cs`, linked-файл і в
  `Arv.Cli.Tests`) — `TempGitRepo` на гілці `feature` з `Submit()`, `Approve()`, `RequestChanges()`;
  `ArvStdinProcess` (`tests/Arv.Cli.Tests/TestSupport/`) — apphost зі stdin-байтами й env.

## 7. Гейт (`Arv.Core.Gate`, 006)

Нова тека; наявні файли `Arv.Core` не змінювалися. Публічні типи (детально —
[006 plan](../../006-gate-and-init/plan.md), [data-model](../../006-gate-and-init/data-model.md)):

- `ShellLexer.Lex(text, LexMode)`, `CommandAnalyzer.Analyze(text, cwd, aliasResolver[, LexMode])` →
  `GatedAction` (`CommitAction`, `PushAction`, `PullRequestAction`, `TamperAction`,
  `UnresolvableAction`, `DirectoryAction`), `ProtectedPaths`.
- `TreeNormalizer.WithoutArv` / `PredictCommitTree` (поверх `internal` `TempIndex`), `ApprovalLookup.Find`
  (не створює `.arv/`), `ProjectScope` (спільний git-каталог).
- `GateEvaluator` (`EvaluateWorkTree`, `Evaluate`, `CheckApproval`), `PrePushEvaluator`, `GateHook`
  (`EvaluateCommand`, `EvaluatePath`), `GateDecision`, `GateReasons` (тексти контракту 006).

Команди `arv gate` і `arv init` — `src/Arv.Cli/Commands/`; `GateCommand(Func<Stream>? stdin,
Func<string,string?>? environment)` і `InitCommand(Func<string,string?>? environment)` мають шви для тестів
у конструкторі, тож `ConsoleIo`/`CommandContext` не змінювалися.

## 8. MCP-сервер (`Arv.Cli.Mcp`, 010)

Нова тека `src/Arv.Cli/Mcp/`; `Arv.Core` не змінювався, міграцій немає. Деталі —
[010 contracts/mcp.md](../../010-mcp/contracts/mcp.md), [data-model](../../010-mcp/data-model.md).

- `McpCommand` (`arv mcp`) — рядок у `CommandRegistry`; шов для тестів —
  `McpCommand(Func<Stream> openInput, Func<Stream> openOutput)`.
- `McpServer` (stdio JSON-RPC 2.0, рядки до 4 MiB), `JsonRpc`, `LineReader`; без мережі (FR-021).
- `McpTools` — шість інструментів і відображення аргументів у argv CLI; `ToolRunner` виконує argv тим самим
  `Dispatcher.Run` з виводом у пам'ять. Новий інструмент = визначення в `McpTools.All` + гілка в
  `McpTools.Prepare`; доменні правила лишаються в командах і `Arv.Core`.
- `ReviewsCommand` (`internal`, не в `CommandRegistry`) + `Output/ReviewsOutput` — вивід інструмента `reviews`.
- `WaitCommand(CancellationToken cancellation = default)` і
  `VerdictWaiter.Wait(id, initial, timeout, CancellationToken = default)` — скасування `wait` з MCP; CLI
  передає типовий токен, вивід і коди не змінилися.
- Тести: `tests/Arv.Cli.Tests/TestSupport/IMcpClient.cs` (`IMcpClient`, `IMcpHost`), `McpClient` +
  `InProcessMcp` (сервер у процесі над `Pipe`), `McpProcess` (apphost).

## 9. Уроки (`Arv.Core.Lessons`, 007)

Нова тека `src/Arv.Core/Lessons/`. Деталі — [007 data-model](../../007-lessons/data-model.md),
[contracts/cli.md](../../007-lessons/contracts/cli.md), [rest-api.md](../../007-lessons/contracts/rest-api.md),
[lesson-file.md](../../007-lessons/contracts/lesson-file.md).

- `LessonService(RepoInfo, ArvStore, TimeProvider?)`: `Propose`, `ProposeRepeat`, `Approve` (з необов'язковою
  правкою назви й тексту), `Reject`, `AuthorAndApprove` / `AuthorRepeatAndApprove` (US5), `Requests`
  (треди, що чекають пропозиції), `Current` (поточна пропозиція кожного треда). Кожен запис — одна
  транзакція `BEGIN IMMEDIATE`; файл уроку пишеться всередині неї до `COMMIT` (R-ATOMIC-1).
- `LessonDirectory` (`.arv/lessons/`, атомарний запис, `List()` без бази), `LessonFile` (розбір і рендер
  файлу), `LessonId`, `LessonText` (обмеження вводу), записи `LessonProposal`, `Lesson`,
  `LessonOccurrence`, `LessonCatalog`, `LessonRequest`. `LessonRepository` — `internal`.
- `ReviewService.SetLesson(thread, false)` у тій самій транзакції переводить `pending` пропозицію в
  `withdrawn`.
- `StoreChangeKind.LessonUpdated` (останнім в enum) і останній параметр `StoreChange.LessonStatus`; демон
  перетворює їх на подію SSE `lesson.updated`.
- CLI: `LessonCommand` (`arv lesson propose|list`) — рядок у `CommandRegistry`; `show`/`wait` отримали
  поле `lessons`, лише коли є треди, що чекають пропозиції (інакше вивід побайтово як до 007). REST:
  `POST /api/threads/{t}/lesson[/approve|/reject]`, `GET /api/lessons`, ключ `lesson` у `Thread`.
- MCP (010) інструментів для уроків поки не має (у tasks.md 007 їх немає): новий інструмент додається за
  правилом розділу 8 (`McpTools.All` + `McpTools.Prepare`) поверх тих самих argv `arv lesson …`.
