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

_Заповнюється після реалізації._
