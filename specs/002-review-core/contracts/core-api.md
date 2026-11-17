# Contract: публічне API ядра для 003, 005, 006

Внутрішній контракт між 002 і наступними спеками. Зміни після 002 погоджуються з адвайзором, бо
це спільний код (`docs/plan.md` §6). Сигнатури орієнтовні щодо імен параметрів. Склад операцій,
типи результатів і поведінка обов'язкові.

Простори імен: `Arv.Core` (розширення `Git`), `Arv.Core.Repo` (`RepoState`),
`Arv.Core.Snapshots`, `Arv.Core.Diffs`, `Arv.Core.Reviews`.

## 1. `Git` (розширення 001, FR-039)

```csharp
public sealed record GitRunOptions
{
    public IReadOnlyDictionary<string, string?>? Environment { get; init; } // null = прибрати змінну
    public byte[]? StandardInput { get; init; }                             // пишеться асинхронно
}
public sealed record GitRawResult(int ExitCode, byte[] Stdout, string Stderr) { public bool Success { get; } }

public sealed class Git
{
    public GitResult Run(string workingDirectory, params string[] args);                        // як у 001
    public GitResult Run(string workingDirectory, GitRunOptions options, params string[] args); // нове, options не null
    public GitRawResult RunRaw(string workingDirectory, GitRunOptions? options, params string[] args); // без \r\n → \n
}
```

Змінні середовища з конструктора застосовуються першими, а `options.Environment` їх перекриває.
`RunRaw` не нормалізує лише stdout; stderr нормалізується, як у `Run`.
`LC_ALL=C` задається завжди. Буде відображено в
[001 extension-points §3](../../001-foundation/contracts/extension-points.md).

## 2. `CommandContext.Git` (розширення 001)

`CommandContext` отримує властивість `public Git Git { get; }`: це той самий екземпляр, яким
користуються `Repo` і `Store`. Команди не створюють власних `Git`.

## 3. Стан репозиторію (`Arv.Core.Repo`)

```csharp
public sealed record HeadState(string Branch, string Sha);           // Branch без refs/heads/
public sealed record ResolvedTarget(string Name, string RefName, string Sha);

public static class RepoState
{
    public static HeadState GetHead(RepoInfo repo, Git git);          // ArvException: немає комітів / detached
    public static ResolvedTarget ResolveTarget(RepoInfo repo, Git git, string name); // refs/heads → refs/remotes/origin
    public static string MergeBase(RepoInfo repo, Git git, string a, string b);      // ArvException без спільного предка
    public const string NoCommits = "repository has no commits; create an initial commit first.";
    public const string DetachedHead = "HEAD is detached; switch to a branch first.";
}
```

## 4. Знімки (`Arv.Core.Snapshots`)

```csharp
public static class Snapshotter
{
    public static string ComputeTree(RepoInfo repo, Git git);                          // FR-005, для гейта 006
    public static string CreateCommit(RepoInfo repo, Git git, string tree, string parentSha, string message);
}

public static class ArvRefs
{
    public static string RoundRef(string storeKey, ReviewId review, int round);        // refs/arv/<key>/r_<id>/<n>
    public static string ReviewPrefix(string storeKey, ReviewId review);               // з кінцевим '/'
}
```

`ComputeTree` не створює коміт і ref і не змінює нічого поза тимчасовим індексом, який видаляє
сам. Для того самого стану файлів він повертає той самий хеш.

## 5. Diff (`Arv.Core.Diffs`)

```csharp
public static class DiffEngine
{
    public static TreeDiff Compute(RepoInfo repo, Git git, string fromTreeish, string toTreeish);
}
public static class DiffLimits { public const int MaxChangedLines = 10_000; public const int MaxPatchBytes = 1 << 20; }
```

Типи `TreeDiff`, `FileDiff`, `DiffHunk`, `DiffLine`, `FileChangeStatus`, `DiffLineKind` описано
в [data-model.md](../data-model.md#модель-diff-fr-019fr-025). Це records з init-only властивостями,
придатні для source-generated JSON.

## 6. Рев'ю (`Arv.Core.Reviews`)

```csharp
public readonly record struct ReviewId(long Value) { string Format(); static bool TryParse(string s, out ReviewId id); }
public readonly record struct ThreadId(long Value) { string Format(); static bool TryParse(string s, out ThreadId id); }

public sealed class ReviewService
{
    public ReviewService(RepoInfo repo, ArvStore store, Git git, TimeProvider? time = null);

    // Подання
    public SubmitResult Submit(string summary, string? target);
    // Читання
    public ReviewState? FindForBranch(string branch);    // open/approved, інакше останнє; null — немає
    public ReviewState Get(ReviewId id);
    public TreeDiff GetRoundDiff(ReviewId id, int round);
    public TreeDiff GetInterdiff(ReviewId id, int fromRound, int toRound);
    // Зміни
    public ThreadView CreateThread(NewThread request);   // NewThread(ReviewId, Round, File, Side, LineStart, LineEnd, Type, Body, Author)
    public Comment AddComment(ThreadId thread, Author author, string body);
    public ReplyResult Reply(ThreadId thread, Author author, string body, bool resolve); // (005) коментар + resolved в одній транзакції
    public void SetThreadStatus(ThreadId thread, ThreadStatus status);
    public void SetLesson(ThreadId thread, bool isLesson);
    public void SetVerdict(ReviewId id, int round, Verdict verdict, string? note);
    public void Close(ReviewId id);
}

public sealed record SubmitResult(ReviewId Review, int Round, int FilesChanged, bool Unchanged, bool CreatedReview);
public sealed record ReplyResult(ReviewId Review, ThreadStatus ThreadStatus, Comment Comment); // (005)

// (003) додаткові операції читання й виявлення змін, specs/003-daemon-api/contracts/core-api-additions.md
public sealed record ReviewSummary(Review Review, Round LatestRound, int OpenThreads);
// ReviewService.List(): IReadOnlyList<ReviewSummary> — усі рев'ю, id спадно, одна read-транзакція
// ReviewService.GetThread(ThreadId): ThreadView — NotFound, якщо треда немає
public enum StoreChangeKind { ReviewStatus, RoundCreated, VerdictChanged, ThreadUpdated, CommentCreated }
public sealed record StoreChange(StoreChangeKind Kind, ReviewId Review, int? Round, ThreadId? Thread, long? Comment,
    ReviewStatus? ReviewStatus, Verdict? Verdict, ThreadStatus? ThreadStatus, bool? IsLesson);
public sealed class StoreChangeFeed : IDisposable { StoreChangeFeed(ArvStore store); IReadOnlyList<StoreChange> Poll(); }

public enum ReviewErrorKind { NotFound, Invalid, Conflict }
public sealed class ReviewException : ArvException { public ReviewErrorKind Kind { get; } }
```

- 003 відображає `ReviewErrorKind` на HTTP так: `NotFound` → 404, `Invalid` → 400,
  `Conflict` → 409.
- Кожна операція відкриває власне з'єднання (`ArvStore.OpenConnection`). Записи виконуються в
  одній транзакції `BEGIN IMMEDIATE`, тому `ReviewService` безпечний для багатьох процесів. Між
  потоками екземпляр не ділиться; кожен потік створює свій.
- `Submit` описано в research R-CONC-1. Внутрішній шов для тестів —
  `internal SubmitResult SubmitTree(string summary, string? target, string tree)` (готове дерево
  замість знімка).
- `MergeBase` будує текст помилки з аргументів, відкидаючи `refs/heads/` і `refs/remotes/origin/`,
  тому `Submit` передає `refs/heads/<гілка>` і `ResolvedTarget.RefName`.
- Відхилення недопустимих значень enum-ів (`ThreadType`, `Side`, `Author`, `ThreadStatus`,
  `Verdict`) — `Invalid`, а не `ArgumentOutOfRangeException`.
- Коментарі, зокрема перший коментар треда, прив'язуються до останнього раунду на момент запису
  (FR-028). Тіла зберігаються як є; примітка до вердикту обрізається, порожня стає `null`.
- `Close` фіксує статус `closed`, а ref-и видаляє після `COMMIT`. Якщо видалення ref-ів не
  вдалося, рев'ю лишається закритим і летить `ArvException` (рішення для 003/005 — у follow-up).
- `TimeProvider` використовується для `created_at` через `UtcTimestamp` (формат 001).
- Відкриття сховища, міграції й `.arv/` лишаються в 001 (`ArvStore`). `ArvStore` отримує
  `public string StoreKey { get; }` (OQ-5).
- (005) `Reply` — для `arv reply [--fixed]`: перевірки й порядок помилок як у `AddComment`; з
  `resolve` тред стає `resolved` у тій самій транзакції; `ThreadStatus` у результаті — статус після
  операції (specs/005-agent-cli research R-REPLY-1).
