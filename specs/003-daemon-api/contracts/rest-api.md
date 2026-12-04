# Contract: REST API демона (003 → 004)

Зовнішній контракт для UI (спека 004). Реалізує `docs/plan.md` §4.4. Зміна після фази plan 003
погоджується з власником, бо на ній стоїть 004. Події — в [events.md](events.md), запуск і
`daemon.json` — у [serve-cli.md](serve-cli.md).

## Загальні правила

- База: `http://127.0.0.1:<port>`; усі ендпоінти під `/api`. Порт береться з `.arv/daemon.json`
  або з виводу `arv serve`. UI, вбудований у бінарник, ходить на той самий origin відносними
  шляхами (`/api/...`).
- Тіла — JSON, UTF-8. Відповіді мають `Content-Type: application/json; charset=utf-8`.
- **Ключі — `snake_case`** (як колонки §4.1). Порядок ключів у відповіді — як у прикладах, але
  клієнт не повинен на нього покладатися.
- **Усі ключі присутні завжди.** Необов'язкове значення — `null`, а не відсутній ключ. Масиви
  ніколи не `null` (порожній — `[]`).
- **Ідентифікатори**: рев'ю — рядок `r_<n>`, тред — рядок `t<n>`, раунд — ціле число `number`,
  коментар — ціле число `id`. Розбір id у шляху суворий (FR-032 002): `r12`, `t_3`, `r_0`, `r_01`
  дають 400.
- **Переліки** — рядки схеми:

  | Поле | Значення |
  |---|---|
  | `review.status` | `open`, `approved`, `closed` |
  | `review.kind` | `code`, `spec`, `plan`, `tasks` |
  | `round.verdict` | `pending`, `approved`, `changes_requested` |
  | `thread.type` | `blocking`, `suggestion`, `question`, `nit` |
  | `thread.status` | `open`, `resolved` |
  | `thread.side` | `old`, `new` |
  | `comment.author` | `human`, `agent` |
  | `file.status` | `added`, `modified`, `deleted`, `renamed` |
  | `line.kind` | `context`, `added`, `deleted` |

- **Час** — рядок `UtcTimestamp` 001: `2026-11-17T10:21:03.123Z`.
- **Запити, що змінюють дані** (`POST`, `PATCH`):
  - MUST мати `Content-Type: application/json` (параметр `charset` дозволено), інакше 415.
  - Невідомі ключі в тілі відхиляються з 400 (`invalid_request`). Зокрема, поля `author` немає:
    автор завжди `human`.
  - Якщо є заголовок `Origin`, він MUST бути `http://127.0.0.1:<port>` або
    `http://localhost:<port>`, інакше 403. Запит без `Origin` (curl, тести) приймається.
- **Host**: кожен запит, зокрема статика й SSE, MUST мати `Host` `127.0.0.1:<port>` або
  `localhost:<port>` (регістр імені не важливий), інакше 400 `bad_host` до будь-якої обробки.
- **CORS** немає: заголовків `Access-Control-*` демон не надсилає, `OPTIONS` не обробляє.
- **Dev-проксі 004** (Vite): проксі на `/api` MUST переписувати `Host` (`changeOrigin: true`) і
  прибирати або переписувати `Origin` на `http://127.0.0.1:<port>`, інакше записи дадуть 403.

## Помилки

Тіло кожної відповіді з кодом ≥ 400 (крім SSE після старту потоку):

```json
{"error": {"code": "not_found", "message": "review r_7 not found."}}
```

| HTTP | `code` | Коли |
|---|---|---|
| 400 | `invalid_id` | id рев'ю/треда чи номер раунду в шляху не розбирається |
| 400 | `invalid_request` | тіло не JSON, порожнє, не об'єкт, невідомий ключ, бракує обов'язкового ключа, тип значення не той, невідомий рядок переліку, бракує чи неправильний параметр запиту |
| 400 | `invalid` | правило ядра порушене (`ReviewErrorKind.Invalid`): порожнє тіло коментаря, рядки поза файлом, бінарний файл, файл не в diff, вердикт не для останнього раунду тощо |
| 400 | `bad_host` | заголовок `Host` не дозволений |
| 403 | `forbidden_origin` | чужий `Origin` на записі |
| 404 | `not_found` | `ReviewErrorKind.NotFound`: немає рев'ю, раунду, треда або знімок раунду зник з git |
| 404 | `no_route` | невідомий шлях під `/api/` |
| 404 | `web_ui_missing` | шлях поза `/api`, а вебчастину не вкладено |
| 405 | `method_not_allowed` | відомий шлях, інший метод; є заголовок `Allow` |
| 409 | `conflict` | `ReviewErrorKind.Conflict`: рев'ю закрите |
| 415 | `unsupported_media_type` | запис без `Content-Type: application/json` |
| 500 | `internal` | інша помилка (`ArvException`, git, база); `message` — текст помилки без стеку |
| 503 | `busy` | база зайнята довше за тайм-аут очікування (SQLITE_BUSY) |

`message` — людський текст англійською, як у CLI; UI може його показувати. Машинна логіка
спирається лише на HTTP-код і `code`.

## Об'єкти

### Review

```json
{
  "id": "r_12",
  "branch": "feature/login",
  "target_branch": "main",
  "kind": "code",
  "feature": null,
  "status": "open",
  "created_at": "2026-11-17T10:21:03.123Z"
}
```

### Round

```json
{
  "number": 2,
  "base_sha": "4b825dc642cb6eb9a060e54bf8d69288fbee4904",
  "head_sha": "9fceb02d0ae598e95dc970b74767f19372d61af8",
  "tree_hash": "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678",
  "summary": "Fix token refresh",
  "verdict": "pending",
  "verdict_note": null,
  "created_at": "2026-11-17T10:25:40.001Z"
}
```

### Thread

`round` — номер раунду, у якому тред створено (якір, незмінний). `comments` — за `id`, перший —
тіло треда.

```json
{
  "id": "t3",
  "review": "r_12",
  "round": 1,
  "file": "src/Auth/TokenService.cs",
  "side": "new",
  "line_start": 41,
  "line_end": 48,
  "type": "blocking",
  "status": "open",
  "is_lesson": false,
  "comments": [ /* Comment */ ]
}
```

### Comment

`round` — останній раунд рев'ю на момент запису.

```json
{
  "id": 17,
  "thread": "t3",
  "round": 2,
  "author": "human",
  "body": "Token is never refreshed after 401.",
  "created_at": "2026-11-17T10:30:00.000Z"
}
```

### ReviewState

```json
{
  "review": { /* Review */ },
  "rounds": [ /* Round, за зростанням number */ ],
  "threads": [ /* Thread, за id; усі, відкриті й розв'язані */ ]
}
```

### Diff

Модель diff ядра 002 ([data-model 002](../../002-review-core/data-model.md#модель-diff-fr-019fr-025))
без втрати полів.

```json
{
  "review": "r_12",
  "from": null,
  "to": 2,
  "files": [
    {
      "path": "src/Auth/TokenService.cs",
      "old_path": null,
      "status": "modified",
      "old_mode": "100644",
      "new_mode": "100644",
      "is_binary": false,
      "is_too_large": false,
      "added": 3,
      "deleted": 1,
      "hunks": [
        {
          "old_start": 40,
          "old_count": 4,
          "new_start": 40,
          "new_count": 6,
          "header": "public sealed class TokenService",
          "lines": [
            {"kind": "context", "old_line": 40, "new_line": 40, "text": "    {", "no_newline_at_end": false},
            {"kind": "deleted", "old_line": 41, "new_line": null, "text": "        return token;", "no_newline_at_end": false},
            {"kind": "added", "old_line": null, "new_line": 41, "text": "        return Refresh(token);", "no_newline_at_end": false}
          ]
        }
      ]
    }
  ]
}
```

- Diff раунду: `from` — `null` (база раунду, `base_sha`), `to` — номер раунду.
- Interdiff: `from` і `to` — номери раундів із запиту.
- `path` — нова сторона з `/`; для `deleted` — стара. `old_path` — лише для `renamed`.
- `old_mode`/`new_mode` — `null`, коли сторони немає.
- `hunks` порожній для бінарних, завеликих, порожніх файлів, зміни лише режиму і R100.
- `text` — без `\n`; `\r` CRLF-рядка зберігається.

### ReviewSummary (елемент переліку)

```json
{
  "review": { /* Review */ },
  "latest_round": {
    "number": 2,
    "verdict": "pending",
    "summary": "Fix token refresh",
    "created_at": "2026-11-17T10:25:40.001Z"
  },
  "open_threads": 3
}
```

## Ендпоінти

### `GET /api/reviews`

200: `{"reviews": [ReviewSummary, ...]}` — усі рев'ю worktree, `review.id` спадно (нові першими).
Порожня база — `{"reviews": []}`.

### `GET /api/reviews/{id}`

200: `ReviewState`. Помилки: 400 `invalid_id`, 404 `not_found`.

### `GET /api/reviews/{id}/rounds/{n}/diff`

200: `Diff` (`from: null`, `to: n`). `n` — ціле ≥ 1. Помилки: 400 `invalid_id`, 404 `not_found`
(рев'ю, раунд, знімок).

### `GET /api/reviews/{id}/rounds/{n}/file?path={path}`

Додано після MVP (рішення власника 2026-12-04, markdown-превʼю в UI). 200:
`{"review": "r_12", "round": 2, "path": "docs/spec.md", "text": "# Spec\n..."}` — вміст файлу зі
знімка раунду `n` (будь-якого файлу знімка, не лише зміненого). `path` — відносний шлях з `/`, як у
`Diff`; `text` — UTF-8, `\r\n` зберігається, BOM прибирається. Помилки: 400 `invalid_request`
(`path` бракує, порожній або повторено), 400 `invalid_id`, 400 `invalid` (шлях з `..`, `.`,
порожнім сегментом, `\`, `:`, абсолютний або в `.arv/`; бінарний файл; файл більший за 1 MiB),
404 `not_found` (рев'ю, раунд, знімок, немає такого файлу).

### `GET /api/reviews/{id}/diff?from={n}&to={m}`

200: `Diff` (`from: n`, `to: m`). Обидва параметри обов'язкові, цілі ≥ 1, у будь-якому порядку;
`n = m` дає `files: []`. Помилки: 400 `invalid_request` (бракує, не ціле, < 1, повторено), 400
`invalid_id`, 404 `not_found`.

### `POST /api/reviews/{id}/threads`

Тіло (усі ключі обов'язкові):

```json
{"round": 1, "file": "src/Auth/TokenService.cs", "side": "new", "line_start": 41, "line_end": 48, "type": "blocking", "body": "Token is never refreshed after 401."}
```

201: `Thread` з одним коментарем автора `human`; заголовок `Location: /api/threads/t3`.
Помилки: 400 `invalid_id` / `invalid_request` / `invalid`, 404 `not_found` (рев'ю, раунд, знімок),
409 `conflict`, 403, 415.

### `POST /api/threads/{id}/comments`

Тіло: `{"body": "…"}`. 201: `Comment` автора `human`. Помилки: 400 `invalid_id` /
`invalid_request` / `invalid` (порожнє тіло), 404 `not_found`, 409 `conflict`, 403, 415.

### `PATCH /api/threads/{id}`

Тіло: `{"status": "resolved"}`, `{"is_lesson": true}` або обидва. Хоча б один ключ обов'язковий;
`null` як значення — 400 `invalid_request`. 200: `Thread` після змін. Обидва значення
перевіряються до запису. Якщо задано обидва, спершу записується `status`, потім `is_lesson`;
відмова ядра (404/409) може статися лише до першого запису, тож частковий результат можливий хіба
при закритті рев'ю між двома записами. Помилки: 400 `invalid_id` / `invalid_request`, 404
`not_found`, 409 `conflict`, 403, 415.

### `POST /api/reviews/{id}/rounds/{n}/verdict`

Тіло: `{"verdict": "approved", "note": null}`. `verdict` — `approved` або `changes_requested`
(`pending` — 400 `invalid`); `note` — необов'язковий (ключ можна пропустити або дати `null`;
порожній чи з пробілів зберігається як `null`). 200: `ReviewState` після вердикту. Помилки: 400
`invalid_id` / `invalid_request` / `invalid` (не останній раунд), 404 `not_found`, 409 `conflict`,
403, 415.

### `GET /api/events`

SSE, див. [events.md](events.md).

### Статика (поза `/api`)

| Запит | Відповідь |
|---|---|
| `GET /` | `index.html` вбудованого UI |
| `GET /<файл>`, файл є серед вбудованих | файл, тип вмісту за розширенням |
| `GET /<шлях>`, файлу немає (маршрут UI, напр. `/reviews/r_12`) | `index.html` (200) |
| будь-що поза `/api`, вебчастину не вкладено | 404 `web_ui_missing` (JSON) |
| `GET /api/<невідомо>` | 404 `no_route` (JSON), ніколи не `index.html` |
| не-GET/HEAD поза `/api` | 405 `method_not_allowed` |

`index.html` віддається з `Cache-Control: no-cache`.
