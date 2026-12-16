# Data Model: 010 mcp

Схема бази не змінюється, міграцій немає. Нижче — типи в пам'яті `Arv.Cli` (усі `internal`).

## Протокол (`Arv.Cli.Mcp`)

| Тип | Поля | Примітки |
|---|---|---|
| `JsonRpcMessage` | `Kind` (`Request`, `Notification`, `Response`, `Invalid`), `Id` (сирий JSON-токен або `null`), `Method`, `Params` (`JsonElement?`) | будується з одного рядка stdin через `JsonDocument`; `Id` зберігається як текст і пишеться назад `WriteRawValue` |
| `JsonRpcError` | `Code`, `Message` | коди з контракту: `-32700`, `-32600`, `-32601`, `-32602` |
| `McpServer` | вхідний і вихідний `Stream`, формат (`Toon`/`Json`), робоча тека, `Func<string,string?>` для env, активні виклики (`ConcurrentDictionary<string, CancellationTokenSource>`), замок запису | один екземпляр на процес |

## Інструменти

| Тип | Поля |
|---|---|
| `ToolDefinition` | `Name`, `Description`, `InputSchemaJson` (готовий JSON-рядок), `Arguments` (перелік `ToolArgument`), `BuildArgv` (`Func<ToolArguments, string[]>`) |
| `ToolArgument` | `Name`, `Type` (`String`, `Integer`, `Boolean`), `Required` |
| `ToolArguments` | розібрані значення: рядок, сирий текст числа, булеве; `null` — не передано |
| `ToolResult` | `Text`, `IsError` |

Відповідність інструментів командам — [contracts/mcp.md](contracts/mcp.md#інструменти).

## Вивід `reviews`

Поля рядка таблиці з `ReviewSummary` (003): `id` = `Review.Id.Format()`, `branch` = `Review.Branch`,
`target` = `Review.TargetBranch`, `status` = `Review.Status`, `round` = `LatestRound.Number`, `verdict` =
`LatestRound.Verdict`, `open` = `OpenThreads`.

## Стан між викликами

Немає: кожен виклик — новий `CommandContext` (`RepoInfo`, `ArvStore`, `ReviewService`), як окремий процес
CLI. Сервер не пам'ятає й узгодженої версії: кожен `initialize` відповідає за своїм запитом.
