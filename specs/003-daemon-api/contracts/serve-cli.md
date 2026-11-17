# Contract: `arv serve` і `.arv/daemon.json` (003)

Доповнює [001 contracts/cli.md](../../001-foundation/contracts/cli.md) (глобальні опції, помилки
`arv: <текст>` у stderr) і `docs/plan.md` §2, §4.3.

## Синтаксис

```text
arv serve [--port <N>] [--open]
arv serve --port=<N>
```

| Опція | Значення |
|---|---|
| `--port` | ціле 1…65535. Без неї: 7878, а якщо зайнятий — порт, виділений системою |
| `--open` | після старту відкрити адресу в браузері системи (`open` на macOS, `xdg-open` на Linux, оболонка Windows). Неуспіх — попередження `arv: could not open a browser: …` у stderr, демон працює далі |

Інших опцій і позиційних аргументів немає (`ArgReader` 001: невідома опція → код 1).

## Життєвий цикл

1. Знайти корінь worktree (`RepoLocator`) і відкрити сховище (`ArvStore.Open`, створює `.arv/`).
2. Захопити `.arv/daemon.lock` (ексклюзивно, до кінця процесу). Не вдалося — уже працює інший демон
   цього worktree: код 1, повідомлення з адресою з його `daemon.json`, якщо той читається.
   ОС звільняє замок, коли процес гине, тому `daemon.json` після `kill -9` вважається застарілим і
   просто перезаписується (FR-007).
3. Почати слухати `127.0.0.1:<port>`.
4. Записати `.arv/daemon.json` атомарно (`daemon.json.tmp` → перейменування із заміною).
5. Надрукувати запис старту в stdout (нижче) і, з `--open`, відкрити браузер.
6. Працювати до Ctrl+C (SIGINT), SIGTERM або закриття консолі.
7. Зупинка: закрити потоки подій, зупинити сервер, видалити `daemon.json` (лише якщо в ньому
   досі наш `pid`), звільнити замок. Код 0.

## Запис старту (stdout)

TOON (stdout не термінал або `--format toon`):

```text
url: "http://127.0.0.1:7878/"
port: 7878
pid: 4242
```

JSON (`--format json`), один рядок:

```json
{"url":"http://127.0.0.1:7878/","port":7878,"pid":4242}
```

Людський текст (термінал):

```text
arv serving /path/to/repo at http://127.0.0.1:7878/ (Ctrl+C to stop)
```

Після запису старту stdout більше нічого не отримує. Журнал (помилки обробки запитів, попередження)
іде в stderr; журнал кожного запиту не пишеться.

## Коди виходу

| Код | Коли |
|---|---|
| 0 | штатна зупинка сигналом |
| 1 | помилка старту: поза репозиторієм, неправильний `--port`, порт зайнятий (з `--port`), уже працює демон цього worktree, неможливо записати `daemon.json`, неможливо відкрити базу |

Тексти помилок (stderr, з префіксом `arv: `):

| Випадок | Текст |
|---|---|
| зайнятий `--port` | `port 7878 is already in use; choose another with --port or omit it.` |
| неправильний `--port` | `option '--port' expects an integer between 1 and 65535.` |
| уже працює | `a daemon is already running for this work tree at http://127.0.0.1:7878/ (pid 4242).` (без адреси, якщо `daemon.json` не читається: `a daemon is already running for this work tree.`) |

## `.arv/daemon.json`

```json
{
  "pid": 4242,
  "port": 7878,
  "url": "http://127.0.0.1:7878/",
  "root": "/path/to/repo",
  "started_at": "2026-11-17T10:21:03.123Z",
  "version": "0.1.0"
}
```

- Ключі `snake_case`, усі присутні. `root` — нативний абсолютний шлях кореня worktree; `version` —
  версія `arv`.
- Файл з'являється лише після того, як демон почав слухати, і до першої відповіді.
- Атомарний: читач бачить або старий, або повний новий файл.
- Наявність файлу не гарантує, що демон живий (після `kill -9` він лишається). Надійна ознака —
  зайнятий `.arv/daemon.lock` або успішне з'єднання з `url`.
- `.arv/.gitignore` виключає `daemon.*` (див. [core-api-additions.md](core-api-additions.md) §3),
  тож `daemon.json`, `daemon.json.tmp` і `daemon.lock` не видно в `git status`.
