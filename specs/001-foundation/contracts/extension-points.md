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
}
public sealed record GitResult(int ExitCode, string Stdout, string Stderr) { public bool Success { get; } }
```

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
}
```

- Провайдер SQLite вибирається один раз у статичному ініціалізаторі сховища (R-SQL-1).
- Нова міграція: лише новий файл `src/Arv.Core/Storage/Migrations/NNNN_<назва>.sql`, де `NNNN` —
  цільова версія. Він вкладається автоматично (`LogicalName`
  `Arv.Core.Storage.Migrations.<файл>`); `Migrator` — `internal`, коду міняти не треба. У скрипті не
  писати `BEGIN`/`COMMIT` і `PRAGMA user_version` — це робить мігратор. Номери не повторюються;
  паралельні спеки, яким потрібна міграція, узгоджують номер з адвайзором.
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

Спека 003 передає `EmbeddedWeb.Files` у `UseStaticFiles`.

## 6. Тестова інфраструктура (`tests/`)

- `TempGitRepo` — створює тимчасовий репозиторій (`git init`, локальні `user.name`/`user.email`,
  опційно перший коміт), видаляє його в `Dispose`; має `Snapshot()` стану робочого дерева,
  індексу і refs для перевірки SC-007.
- `TempGitRepo` (простір імен `Arv.TestSupport`) — у `tests/Arv.Core.Tests/TestSupport/`, до
  `Arv.Cli.Tests` підключений як linked-файл. API: `new TempGitRepo(withInitialCommit)`, `Root`
  (канонічний шлях від git), `PathOf`, `WriteFile`, `CreateDirectory`, `RunGit`, `RunGitIn`,
  `Snapshot()` (без `.arv/`), `GitEnvironment`; git ізольований від глобального/системного config.
- `ArvProcess.RunExecutable(...)` → `ProcessResult(ExitCode, Stdout, Stderr)`; запускає apphost
  `arv`/`arv.exe` з bin тестів. `RepoRootFinder.Find()` — корінь репо (підйом до `Arv.slnx`).
- `Dispatcher.Run(string[] args, IReadOnlyList<ICommand> commands, ConsoleIo io)` — внутрішньопроцесний
  запуск; `new ConsoleIo(out, err, workingDirectory, getEnvironmentVariable, stdoutIsRedirected)`.
- `StubCommand(name, summary, run)` у `tests/Arv.Cli.Tests/TestSupport/` — команда-заглушка.
