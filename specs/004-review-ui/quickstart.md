# Quickstart: Review UI (004)

Перевірка критерію готовності (SC-001) і решти сценаріїв. Перевіряється на macOS arm64. Windows
перевірить CI, тут він не стверджується.

## Передумови

- .NET SDK 11.0.100, Node.js з npm, git.
- Збірка: `dotnet publish src/Arv.Cli -c Release -r osx-arm64 -o out/arv` → один бінарник `arv` з вбудованим UI.

## Автоматичні перевірки

```bash
cd web && npm ci && npm test
```

```bash
dotnet test
```

```bash
ARV_PUBLISH_TEST=1 dotnet test --filter FullyQualifiedName~PublishTests
```

Очікується:
- `npm test` зелений;
- `dotnet test` зелений, зокрема `ReviewUiCycleTests` (повний цикл через REST UI і `arv show`/`wait`)
  і `WebUiServingTests` (вбудований UI за прямими адресами);
- AOT-публікація без IL-попереджень.

## Демо-репозиторій

```bash
export ARV="$PWD/out/arv/arv"   # з кореня репозиторію arv
mkdir /tmp/arv-demo && cd /tmp/arv-demo && git init -b main && git commit --allow-empty -m init
git switch -c feature/login
printf 'line 1\nline 2\nline 3\n' > a.txt && printf 'x\r\ny\r\n' > crlf.txt && head -c 64 /dev/urandom > bin.dat
$ARV submit -m "Add login"
$ARV serve --open
```

## Сценарій SC-001 (повний цикл, людина лише в браузері)

1. Список рев'ю показує `r_1`, `feature/login → main`, раунд 1 `pending`, 0 відкритих тредів.
2. Відкрити `r_1`: файли `a.txt`, `crlf.txt` (бейдж `CRLF`), `bin.dat` (позначка binary, без
   рядків).
3. Створити три треди: `blocking` на рядку 2 `a.txt`, `question` на діапазоні 1–3 (клік і
   Shift+клік), `nit` на `crlf.txt`.
4. Поставити `changes_requested` з приміткою. В іншому терміналі `$ARV wait` одразу дає код 2,
   примітку і три відкриті треди.
5. Агент: `$ARV reply t1 -m "Fixed" --fixed`. UI без перезавантаження показує відповідь агента, а
   `t1` стає розв'язаним.
6. Агент змінює `a.txt` і робить `$ARV submit -m "Fix"`. UI показує повідомлення про раунд 2,
   поточний перегляд не перемикається.
7. Перейти до раунду 2 та interdiff 1→2: видно лише зміну `a.txt`. Треди раунду 1 видно з позначкою
   «from round 1».
8. Позначити `t2` уроком і розв'язати `t2`, `t3`. Поставити `approved`.
9. `$ARV show` дає код 0 і `verdict: approved`, `$ARV wait` теж дає код 0.

## Інші перевірки

- Пряма адреса `/reviews/r_1?from=1&to=2` у новій вкладці відкриває interdiff.
- Зупинка `arv serve` показує банер «live updates paused», а після повторного запуску банер зникає
  і стан перечитується.
- Недописаний коментар під час `arv reply` з терміналу не губиться (SC-005).
- Великий diff (SC-003): згенерувати 100 файлів по 50 рядків, `submit`, відкрити й перевірити
  прокрутку.
- DevTools → Network: жодного запиту поза `127.0.0.1:<port>` (SC-004).

## Фактичні результати

2026-11-23, macOS arm64 (Darwin 27), .NET SDK 11.0.100, Node 24.22.2 / npm 11.19.1. Windows не
запускався (перевірить CI).

**Автоматичні перевірки**

- `cd web && npm ci && npm test`: 7 файлів, 117 тестів, усі зелені.
- `ARV_PUBLISH_TEST=1 dotnet test` (web збирається через MSBuild): 1009 тестів, 1009 зелених, 0
  пропущених. Серед них `ReviewUiCycleTests` (SC-001 через REST-запити UI і `arv wait`/`show`/
  `reply`/`submit`, плюс SSE `comment.created` від CLI) і `WebUiServingTests` (прямі адреси →
  `index.html`, ресурси з абсолютними шляхами `/assets/…`).
- `dotnet publish src/Arv.Cli -c Release -r osx-arm64 -o out/arv`: 0 рядків `IL[0-9]{4}`; результат
  — один файл `arv` (13,9 МБ) з вбудованим UI.
- Бандл: JS 295 КБ (88 КБ gzip), CSS 54 КБ (9,5 КБ gzip).

**Сценарій SC-001 на AOT-бінарнику** (вбудований браузер, демо-репозиторій з повною, видаленою,
перейменованою, бінарною й CRLF-змінами):

1. Список: `r_1`, `feature/token-refresh → main`, раунд 1 «Awaiting review», 0 тредів. ✅
2. Diff: перейменування без змін, бейджі `CRLF` і «no newline at end of file», бінарний файл без
   рядків, видалений файл. ✅
3. Треди через UI: `blocking` на діапазоні нових рядків 21–24 (клік + Shift+клік), `question` на
   видаленому рядку 20 (сторона `old`), `nit` у CRLF-файлі. `arv show` показав усі три з
   правильними рядками. ✅
4. «Request changes» з приміткою → фоновий `arv wait` одразу завершився з кодом 2, примітка й три
   треди у виводі. ✅
5. Агент: `arv reply t1 --fixed`, `arv reply t2`, `arv reply t3 --fixed`, зміна файлів,
   `arv submit` → UI без перезавантаження показав відповіді агента, розв'язані треди і
   повідомлення «Round 2 submitted»; перегляд не перемкнувся. ✅
6. «What changed» → `/reviews/r_1?from=1&to=2`: лише 2 змінені файли; тред старої сторони — у
   «Threads outside this diff», `nit` раунду 1 — на своєму рядку з позначкою R1. ✅
7. Урок на `t2`, «Approve» → рев'ю `approved`. `arv show` → `verdict: approved`, код 0;
   `arv wait --timeout 0` → код 0. ✅

**Прохід власника** (2026-11-23, AOT-бінарник, свіжий демо-репозиторій, `arv serve` на 7878):
власник у браузері створив треди `suggestion` (`docs/windows.txt:2`) і `blocking` (видалений
`old.txt:1`) та поставив «Request changes». `arv show` з боку агента показав обидва треди, код 2.
Агент: `arv reply t1 --fixed`, `arv reply t2` (без розв'язання), зміна файлу, `arv submit` (раунд
2). Власник побачив відповіді й новий раунд без перезавантаження, розв'язав `t2` і поставив
«Approve». `arv show` → `verdict: approved`, код 0; `arv wait --timeout 0` → код 0. ✅

Діалог FR-025 перевірено окремо (власник розв'язав blocking-тред до апруву): при відкритому
`blocking` «Approve» показує «1 blocking thread is still open. Approve anyway?», вердикт до
підтвердження лишається `pending`, після «Approve anyway» — `approved`. ✅

**Інші перевірки**

- Чернетка відповіді пережила `arv reply`/`arv submit` з терміналу (SC-005). Знайдено і виправлено:
  тред, розв'язаний агентом під час набору, ховався фільтром «Open» разом із чернеткою; тепер тред
  із непорожньою чернеткою лишається видимим.
- Зупинка демона → банер «Live updates paused…» за ~2 с; новий `arv serve` на тому самому порті →
  банер зник через ~1 с, індикатор «Live», стан перечитано.
- SC-003: 100 файлів × 50 рядків (5 100 рядків таблиці) — від переходу до повного рендера 153 мс
  (разом із REST-запитом); відкриття форми коментаря — 1 мс.
- SC-004: `performance.getEntriesByType('resource')` — жодного запиту поза origin демона.
- Світла й темна теми перевірені візуально.
- Знайдено і виправлено: перемикач раундів на «закріпленому» останньому раунді показував новий
  раунд замість показаного.
