# Contract: `arv mcp` (010)

Доповнює [001 contracts/cli.md](../../001-foundation/contracts/cli.md) (глобальні опції, помилки),
[002](../../002-review-core/contracts/cli.md), [005](../../005-agent-cli/contracts/cli.md) і
[006](../../006-gate-and-init/contracts/cli.md) (вивід команд, які обгортають інструменти). Рішення
OQ-1…OQ-4 — у [spec.md](../spec.md#clarifications); вибір транспорту — [research.md](../research.md).

## Команда

```text
arv [--format toon|json] mcp
arv mcp --help
```

| Ситуація | Поведінка |
|---|---|
| `arv mcp` | stdio-сервер; повертається з кодом 0 після кінця stdin (≤ 1 с, навіть під час `wait`) |
| `arv --format json mcp` | те саме, але текст результатів — JSON-форма команд |
| `arv --format toon mcp`, без `--format`, stdout — термінал | TOON (людського формату в MCP немає) |
| `arv mcp --help` / `-h` | довідка в stdout, код 0, сервер не стартує |
| `arv mcp x` | `arv: unexpected argument 'x' for 'mcp'. Run 'arv mcp --help'.`, код 1 |
| `arv mcp --x` | `arv: unknown option '--x' for 'mcp'. Run 'arv mcp --help'.` (001 `ArgReader`), код 1 |

Довідка:

```text
Usage: arv mcp

Runs an MCP server on stdio for coding agents. Tools: submit, show, wait, reply, gate, reviews.
Each tool returns exactly what the matching arv command prints (TOON; JSON with arv --format json mcp).
The server exits when stdin closes.
```

## Транспорт

- JSON-RPC 2.0, одне повідомлення на рядок UTF-8 (без BOM); вхідні рядки закінчуються `\n` або `\r\n`;
  вихідні — `\n`. Порожні рядки на вході пропускаються.
- stdout — лише повідомлення протоколу. stderr — нічого, крім фатальної помилки самого сервера
  (`arv: <текст>`, код 1), наприклад, коли stdout закрито.
- Рядок понад 4 MiB → помилка `-32700`, рядок відкидається, сервер працює далі.
- Масив (batch) → `-32600` з `id: null` (batch прибрано з MCP 2025-06-18).
- Запит — об'єкт з `method` і властивістю `id` (рядок або число; `id`, що є, але має інший тип, → `-32600`).
  Нотифікація — об'єкт з `method` без властивості `id`. Відповіді від клієнта (`result`/`error` без
  `method`) ігноруються.
- `id` повертається у відповіді без змін (той самий JSON-токен).
- Відповіді на різні запити можуть іти в будь-якому порядку; кожне повідомлення пишеться цілим рядком.

### Методи

| Метод | Відповідь |
|---|---|
| `initialize` | див. нижче; повторний `initialize` відповідає так само |
| `ping` | `{}` |
| `tools/list` | `{"tools":[…]}` — шість інструментів у порядку таблиці нижче, без пагінації (`cursor` ігнорується) |
| `tools/call` | результат інструмента (нижче) |
| `notifications/initialized` | — (ігнорується) |
| `notifications/cancelled` | скасовує виклик з `params.requestId`; невідомий id — ігнорується |
| будь-яка інша нотифікація | — (ігнорується) |
| будь-який інший запит (зокрема `server/discover`, `resources/list`, `prompts/list`) | `-32601 Method not found` |

### `initialize`

Підтримувані ревізії: `2025-11-25`, `2025-06-18`, `2025-03-26`, `2024-11-05`. Якщо
`params.protocolVersion` — одна з них, сервер повертає її; інакше (або без поля) — `2025-11-25`.

```json
{"protocolVersion":"2025-11-25","capabilities":{"tools":{"listChanged":false}},"serverInfo":{"name":"arv","version":"0.1.0+2a308d4"},"instructions":"…"}
```

`version` — те саме, що `arv --version` без префікса `arv `. `instructions`:

> arv gates commits, pushes and pull requests on human review. When a change is ready, call submit, then wait
> for the verdict. On changes_requested fix every open thread, answer it with reply (fixed: true when fixed)
> and submit again. After approval commit exactly the approved files with git in the shell. Tool results are
> the arv CLI output; the next field names CLI commands, each matching the tool of the same name.

### Коди помилок JSON-RPC

| Код | Коли | `message` |
|---|---|---|
| `-32700` | рядок не є JSON або довший за 4 MiB | `Parse error` |
| `-32600` | не об'єкт, batch, немає `method`, `id` неправильного типу | `Invalid Request` |
| `-32601` | невідомий метод | `Method not found: <method>` |
| `-32602` | `tools/call` без `params.name` (не рядок), `arguments` не об'єкт, невідомий інструмент | `Unknown tool: <name>` / `Invalid params: <що не так>` |

Помилки аргументів відомого інструмента — це не JSON-RPC-помилки, а результат з `isError: true`
(ревізія 2025-11-25: «input validation errors» — tool execution errors).

## Інструменти

Кожен інструмент має `inputSchema` (`type: object`, `additionalProperties: false`) і опис англійською.

| Інструмент | Аргументи | Виконує |
|---|---|---|
| `submit` | `summary`: string (обов'язк.), `target`: string | `arv submit --message=<summary> [--target=<target>]` |
| `show` | `review`: string | `arv show [-- <review>]` |
| `wait` | `review`: string, `timeout`: integer (0…86400) | `arv wait [--timeout=<timeout>] [-- <review>]` |
| `reply` | `thread`: string (обов'язк.), `message`: string (обов'язк.), `fixed`: boolean | `arv reply --message=<message> [--fixed] -- <thread>` |
| `gate` | — | `arv gate` |
| `reviews` | — | `ReviewsCommand` (внутрішня, не зареєстрована в CLI; вивід нижче) |

Описи (`description`):

| Інструмент | Опис |
|---|---|
| `submit` | Snapshot the work tree and submit it for human review as a new round of the current branch's review. |
| `show` | Show a review's latest round: verdict, note, summary and open threads. Without review, the current branch's review. |
| `wait` | Block until the human gives a verdict on the latest round (default 90 s), then return the same as show. |
| `reply` | Answer a review thread as the agent; fixed: true also marks it resolved. |
| `gate` | Check whether the current work tree matches the approved round, so a commit would pass the gate. |
| `reviews` | List all reviews in this repository with branch, status, latest round, verdict and open thread count. |

### Відображення аргументів

1. Невідома властивість у `arguments` → `isError`, `arv: unknown argument '<name>' for '<tool>'.`
2. Тип: `string` — JSON-рядок; `integer` — JSON-число; `boolean` — `true`/`false`. Інакше → `isError`,
   `arv: argument '<name>' must be a string.` / `… must be an integer.` / `… must be a boolean.` Значення `null` = аргумент не передано.
3. Рядки передаються як `--option=<значення>` або після `--`, тож значення, що починається з `-`, не
   стає опцією. Число передається своїм JSON-текстом (`--timeout=1.5`), тож межі й формат перевіряє
   сама команда (`arv: invalid --timeout '1.5' (expected whole seconds from 0 to 86400).`).
4. `fixed: false` = прапорця немає.
5. Пропущений обов'язковий аргумент дає текст команди (`arv: option '--message' is required.`,
   `arv: missing thread id. Run 'arv reply --help'.`).

Перевірки 1–2 виконуються до запуску команди і не створюють `.arv/`.

### Результат

Команда виконується тим самим диспетчером, що CLI (`Dispatcher.Run`), з робочою текою процесу сервера,
глобальним `--format toon|json` і stdout/stderr у пам'яті.

| Код виходу команди | Результат |
|---|---|
| 0, 2, 3 | `{"content":[{"type":"text","text":"<stdout>"}],"isError":false}` |
| 1 | `{"content":[{"type":"text","text":"<stderr без кінцевого \n>"}],"isError":true}` |

`<stdout>` — побайтово stdout команди, з кінцевим `\n`. `structuredContent` і `outputSchema` не
використовуються (OQ-2): Claude Code показує моделі лише `structuredContent`, коли той є, а TOON має
дійти до моделі як є. Скасований виклик відповіді не отримує.

### `reviews`

Усі рев'ю в порядку `ReviewService.List()` (id спадно). TOON:

```text
reviews[2]{id,branch,target,status,round,verdict,open}:
  r_2,feature/login,main,open,3,changes_requested,2
  r_1,fix-typo,main,approved,1,approved,0
next: Run arv show <review> to see a review's verdict and open threads.
```

Порожньо:

```text
reviews: []
next: No reviews yet. Run arv submit -m <summary> to start one.
```

JSON: `{"reviews":[{"id":"r_2","branch":"feature/login","target":"main","status":"open","round":3,"verdict":"changes_requested","open":2},…],"next":"…"}`.

`open` — кількість відкритих тредів; `round`, `verdict` — останнього раунду.

## Скасування і завершення

- `notifications/cancelled` для `wait`: очікування припиняється ≤ 1 с (той самий інтервал 250 мс, що
  в `arv wait`), відповіді немає. Для інших інструментів виклик доводиться до кінця, але відповідь не
  надсилається.
- Кінець stdin: усі виклики скасовуються, сервер чекає їхнього завершення (≤ 1 с) і повертає 0.
  Відповіді на незавершені виклики не надсилаються.
- SIGINT/SIGTERM: типова поведінка .NET (процес завершується); сервер нічого не пише в базу між
  викликами, тож обрив безпечний (`wait` лише читає).
