# Quickstart: Daemon API (003)

Перевірка 003 наскрізно на macOS arm64. Windows перевіряє CI після першого пушу; тут Windows не
стверджується.

## Передумови

- .NET SDK 11.0.100, git ≥ 2.31, Node/npm (збірка `web/`), `curl`.
- Корінь репозиторію `arv`.

## 1. Тести

```bash
dotnet test
```

```bash
ARV_PUBLISH_TEST=1 dotnet test
```

Очікування: усі тести зелені; тест публікації рахує 0 `IL[0-9]{4}`.

## 2. AOT-бінарник

```bash
dotnet publish src/Arv.Cli -c Release -r osx-arm64 -o out/arv
```

Очікування: 0 попереджень; `out/arv/arv` — один файл.

## 3. Сценарій у тимчасовому репозиторії

```bash
export ARV="$PWD/out/arv/arv"; export R="$(mktemp -d)"; cd "$R" && git init -q -b main && git commit -q --allow-empty -m init && git switch -q -c feature && printf 'a\nb\nc\n' > a.txt && "$ARV" submit -m "first"
```

```bash
"$ARV" serve --port 7999 > serve.out &
```

Очікування:

- `serve.out` містить `url: "http://127.0.0.1:7999/"`, `port: 7999`, `pid: …`.
- `.arv/daemon.json` має ті самі `pid` і `port`; `git status --porcelain` не показує нічого в
  `.arv/` (крім `?? .arv/` у репо без `arv init`, а сам `daemon.json` ігнорується).

```bash
curl -s http://127.0.0.1:7999/api/reviews
```

Очікування: `{"reviews":[{"review":{"id":"r_1",…},"latest_round":{"number":1,"verdict":"pending",…},"open_threads":0}]}`.

```bash
curl -s http://127.0.0.1:7999/api/reviews/r_1/rounds/1/diff
```

Очікування: `files[0].path` = `a.txt`, `status` = `added`, три рядки `added`.

```bash
curl -s -X POST -H 'Content-Type: application/json' -d '{"round":1,"file":"a.txt","side":"new","line_start":2,"line_end":2,"type":"nit","body":"rename"}' http://127.0.0.1:7999/api/reviews/r_1/threads
```

Очікування: 201, `id` = `t1`, `comments[0].author` = `human`.

У другому терміналі підписатися на події:

```bash
curl -sN http://127.0.0.1:7999/api/events
```

Повернутися в перший, змінити файл і подати раунд 2 з CLI:

```bash
printf 'a\nB\nc\n' > a.txt && "$ARV" submit -m "second"
```

Очікування: у потоці за ≤ 1 с з'являється `event: round.created` з `{"review":"r_1","round":2}`.

```bash
curl -s -X POST -H 'Content-Type: application/json' -d '{"verdict":"approved"}' http://127.0.0.1:7999/api/reviews/r_1/rounds/2/verdict && "$ARV" show
```

Очікування: у потоці `verdict.changed` і `review.updated` (`approved`); `arv show` — `verdict:
approved`, код 0.

Перевірки безпеки:

```bash
curl -s -o /dev/null -w '%{http_code}\n' -H 'Host: evil.example:7999' http://127.0.0.1:7999/api/reviews
```

```bash
curl -s -o /dev/null -w '%{http_code}\n' -X POST -H 'Origin: http://evil.example' -H 'Content-Type: application/json' -d '{"body":"x"}' http://127.0.0.1:7999/api/threads/t1/comments
```

Очікування: `400`, потім `403`.

Зупинка:

```bash
kill -INT %1; sleep 1; ls .arv
```

Очікування: процес завершився з кодом 0, `daemon.json` немає.

## Фактичні результати

_Заповнюється після реалізації._
