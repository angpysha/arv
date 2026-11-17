# Research: Daemon API (003)

Спайк Phase 0 виконав субагент в окремій теці (не в репо) на macOS arm64 з AOT-бінарником.
Позначка ✔ — перевірено запуском; *припущення* — не запускалося. Оркестратор повторно відтворив
AOT-публікацію спайка (кількість `IL[0-9]{4}`).

## R-HOST-1. Хост і AOT ✔

- **Decision**: `Microsoft.NET.Sdk` + `<FrameworkReference Include="Microsoft.AspNetCore.App" />`,
  `WebApplication.CreateSlimBuilder`, Kestrel `Listen(IPAddress.Loopback, port)`,
  `AddServerHeader = false`. Request Delegate Generator активний на звичайному SDK без
  `EnableRequestDelegateGenerator`.
- **Результат**: AOT `osx-arm64` — 0 `IL[0-9]{4}`; лише шум dsymutil/clang.
- **Gotcha**: RDG падає з CS9144 на `MapGet(path, async (HttpContext ctx) => …)`. Обробники
  реєструються як `(RequestDelegate)(async ctx => …)`; параметри з маршруту читаються з
  `ctx.Request.RouteValues`, тож прив'язка параметрів RDG не потрібна взагалі.
- **Gotcha**: `ConfigureKestrel` потребує `using Microsoft.AspNetCore.Hosting;`.

## R-HOST-5. Власна таблиця маршрутів `/api` ✔

- **Decision**: замість маршрутизації Minimal API — власний `ApiRouter` (`src/Arv.Cli/Daemon/Api/ApiRouter.cs`):
  точні сегментні шаблони з `{name}`, ординальне порівняння, невідомий шлях → 404 `no_route`, інший
  метод → 405 `method_not_allowed` з `Allow`. Обробники отримують `HttpContext` і значення сегментів.
- **Rationale**: вбудовані 404/405 маршрутизації мають порожнє тіло і без нашого `Allow`, а контракт
  вимагає JSON-тіла помилок; RDG має ваду CS9144. Дев'ять маршрутів не виправдовують складнішого рішення.
  Без рефлексії й без RDG — AOT-чисто за побудовою.

## R-HOST-2. Порт 7878 → вільний ✔

- **Decision**: спершу збирається й стартує застосунок на 7878. `IOException` з
  `InnerException is AddressInUseException` → застосунок звільняється (`DisposeAsync`), будується
  **новий** на порті 0. Фактичний порт — з `IServerAddressesFeature`. З `--port N` фолбеку немає:
  та сама помилка → код 1.
- **Alternatives**: пробний `TcpListener` перед стартом — гонка між перевіркою і прив'язкою;
  відкинуто.

## R-JSON-1. JSON ✔

- **Decision**: власний `ApiJsonContext : JsonSerializerContext` з
  `[JsonSourceGenerationOptions(PropertyNamingPolicy = SnakeCaseLower, RespectNullableAnnotations =
  true, RespectRequiredConstructorParameters = true, UnmappedMemberHandling = Disallow)]`. Відповіді
  пишуться явно (`JsonSerializer.SerializeAsync(body, value, ApiJsonContext.Default.X)`), тіла
  запитів читаються явно (`DeserializeAsync(..., ApiJsonContext.Default.X)` у `try/catch
  (JsonException)`), без `ConfigureHttpJsonOptions` і прив'язки параметрів.
- **Rationale**: прив'язка параметрів Minimal API дає 400/415 з **порожнім** тілом і мовчки
  приймає відсутнє не-nullable поле як `null`; контракт вимагає власного тіла помилки.
  `TypeInfoResolverChain.Insert(0, Ctx.Default)` **ігнорує** `JsonSourceGenerationOptions`
  контексту (вийшли camelCase і числові enum-и) — тому глобальні HTTP JSON options не
  використовуються.
- **Переліки**: у DTO вони — рядки, відображені через `ToDbString()`/`TryParse*` ядра (`ReviewEnums`),
  а не `JsonStringEnumConverter`. Так невідомий рядок дає 400 `invalid_request` з нашим текстом, а
  значення гарантовано збігаються зі схемою. (`JsonStringEnumConverter<T>(SnakeCaseLower)` і
  `[JsonStringEnumMemberName]` теж працюють під AOT ✔, але не потрібні.)
- **PATCH**: `bool?`/`string?` не відрізняють відсутній ключ від `null`. Тіло `PATCH` читається через
  `JsonDocument` (AOT-безпечний DOM) з явною перевіркою ключів і типів.
- **Необов'язкові поля конструктора** при `RespectRequiredConstructorParameters` мусять мати
  типове значення (`string? Note = null`).

## R-SSE-1. Потік подій ✔

- **Decision**: власний запис `text/event-stream`: `DisableBuffering()`, `Cache-Control: no-cache`,
  `Response.StartAsync`, кадри `event:`/`data:` з `\n` на всіх ОС, `FlushAsync` після кожного
  кадру, `: ping` після 15 с тиші. Токен — `CreateLinkedTokenSource(RequestAborted,
  IHostApplicationLifetime.ApplicationStopping)`.
- **Rationale**: явний контроль `ready`/`retry`/ping. `TypedResults.ServerSentEvents` теж AOT-чистий
  ✔, але тягне глобальні JSON options (R-JSON-1). Стискання в slim-білдері немає — кадри йдуть
  одразу навіть з `Accept-Encoding: gzip` ✔.
- **Gotcha**: відкритий SSE-потік без `ApplicationStopping` змушує зупинку чекати повний
  `ShutdownTimeout` (виміряно 3,0 с); зі зв'язаним токеном — миттєво, клієнт отримує чистий EOF ✔.
- **Розсилка**: один фоновий цикл (`EventHub`) кожні 250 мс викликає `StoreChangeFeed.Poll()` і
  кладе кадри в `Channel<string>` кожного підписника (обмежений, 128, `FullMode = Wait` з
  `TryWrite`: переповнення → підписника відключають). Цикл і запити REST не блокуються повільним
  клієнтом.

## R-SQL-DV-1. `PRAGMA data_version` ✔

- **Decision**: `StoreChangeFeed` тримає власне з'єднання (`ArvStore.OpenConnection`) і читає
  `PRAGMA data_version` в автокомміт-режимі; водяні знаки знімає в коротку read-транзакцію лише
  після зміни.
- **Перевірено**: з'єднання A бачить зміну після коміту з'єднання B того самого процесу (2 → 3) і
  після коміту процесу `sqlite3` (→ 4); власний коміт A значення не змінює. З A, що опитує, п'ять
  записів B і `wal_checkpoint(TRUNCATE)` проходять (busy = 0), WAL стискається до 0 байт —
  автокомміт-`PRAGMA` не тримає знімка.
- *Припущення*: опитування всередині відкритої транзакції блокувало б checkpoint — тому
  транзакція лише на час знімання водяних знаків.
- **Порядок без втрат**: спершу `data_version`, потім знімок. Коміт між ними потрапить у знімок, а
  наступне опитування побачить нове `data_version`, зніме знімок ще раз і дасть порожню різницю —
  без втрат і повторів.
- **Alternatives**: тригери з журналом подій (міграція `0003`), FileSystemWatcher — відкинуто
  власником (OQ-1).

## R-HOST-3. Перевірка `Host` ✔

- **Decision**: перша middleware: `ctx.Request.Host` — порт дорівнює фактичному і ім'я
  `127.0.0.1` (ординально) або `localhost` (без регістру); інакше 400 `bad_host` JSON.
  `HostFiltering` не підходить: порт відомий лише після старту.
- Спайк відповідав 421; контракт фіксує 400 `bad_host` (різниця лише в коді, обидва працюють).

## R-HOST-4. Журнал і stdout ✔

- **Decision**: `Logging.ClearProviders()`, консольний провайдер з
  `LogToStandardErrorThreshold = LogLevel.Trace` (усе в stderr), мінімум `Warning`, фільтр
  `Microsoft.Extensions.Hosting.Internal.Host` → `None` (прибирає очікуваний стек помилки
  прив'язки). stdout отримує лише запис старту `serve`.
- **Gotcha**: slim-білдер типово пише «Now listening», «Application started», «Content root» і
  стек помилки прив'язки в **stdout**.
- SIGINT і SIGTERM → код 0 ✔. Для тестів: фонова задача `&` у неінтерактивній оболонці ігнорує
  SIGINT; процесні тести шлють сигнал з коду (`kill` через `Process`), Windows-гілка —
  *припущення* (див. R-PLAT-1).

## R-LOCK-1. Другий демон і застарілий `daemon.json`

- **Decision**: `FileStream(".arv/daemon.lock", OpenOrCreate, ReadWrite, FileShare.None)`
  тримається весь час роботи. .NET на Unix реалізує `FileShare.None` через `flock(LOCK_EX|LOCK_NB)`,
  на Windows — режимом спільного доступу; ОС звільняє замок, коли процес гине. Невдача →
  `IOException` → «уже працює». Тоді й лише тоді читаємо `daemon.json` для адреси в повідомленні.
- **Rationale**: перевірка pid ненадійна (повторне використання pid, `Win32Exception` для чужого
  процесу на Windows). Замок закриває і гонку двох одночасних `serve`.
- Перевіряється тестом (два процеси; `kill -9` → новий старт успішний).

## R-PLAT-1. Windows (*припущення*, не запускалося)

- Браузер: `open <url>` (macOS), `xdg-open <url>` (Linux), `new ProcessStartInfo(url) {
  UseShellExecute = true }` (Windows); гілки через `OperatingSystem.Is*`. У тестах не викликається.
- Шляхи через `Path.Combine`; `File.Move(tmp, path, overwrite: true)` атомарний на NTFS і POSIX
  у межах тома.
- SSE-кадри завжди `\n`; JSON — UTF-8 без BOM.
- Сигнали: Ctrl+C у консолі Windows обробляє `ConsoleLifetime` slim-білдера; процесні тести
  сигналів на Windows дають `Assert.Inconclusive`.
- Порівняння рядків ординальні; числа — `CultureInfo.InvariantCulture`.

## R-TEST-1. Тестовий хост

- **Decision**: `DaemonHost.StartAsync(DaemonOptions)` повертає запущений застосунок і фактичний
  порт; тести запускають його в процесі на порті 0 з `TempGitRepo` і `HttpClient`. `IFileProvider`
  статики — параметр опцій (тести статики можуть дати власні файли). Процесні тести — через
  `ArvProcess` з 001.
- **Alternatives**: `Microsoft.AspNetCore.TestHost` — нова NuGet-залежність без потреби
  (принцип VI); відкинуто.
