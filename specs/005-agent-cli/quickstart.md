# Quickstart: перевірка спеки 005

Сценарії доводять критерій готовності з `docs/plan.md` §5 («вивід збігається з 4.3; `wait`
прокидається після вердикту») і критерії успіху спеки. Команди виконуються з кореня репозиторію
на macOS. Windows перевіряє CI після створення GitHub-репозиторію.

## Передумови

Ті самі, що для 002 ([002 quickstart](../002-review-core/quickstart.md)), і `sqlite3` у `PATH`
(є в macOS). У 005 ще немає UI чи REST для вердикту (це 003/004), тож у ручному сценарії вердикт
записується прямо в базу, так само як його записала б доменна операція ядра.

## 1. Тести

```bash
dotnet build Arv.slnx -p:ArvSkipWeb=true
dotnet test -p:ArvSkipWeb=true
```

Очікування: 0 попереджень, усі тести зелені. Критерії перевіряють:

- `ShowCommandTests`, `WaitCommandTests` — SC-001 (форма §4.3, `note`, `next`);
- `WaitProcessTests` — SC-002 (окремий процес, 5 повторів), SC-003;
- `ToonEncoderTests`, `ToonFixtureTests` — SC-004;
- тести 002 — SC-005;
- `AgentLoopTests` — SC-007.

## 2. AOT-публікація без попереджень (SC-008)

```bash
ARV_PUBLISH_TEST=1 dotnet test -p:ArvSkipWeb=true --filter "FullyQualifiedName~PublishTests"
dotnet publish src/Arv.Cli -c Release -r osx-arm64 -o out 2>&1 | tee publish.log
grep -cE 'IL[0-9]{4}' publish.log   # очікується 0
```

## 3. Цикл агента вручну з AOT-бінарника

```bash
ARV="$PWD/out/arv"
R=$(mktemp -d) && cd "$R" && git init -q -b main && git config user.name t && git config user.email t@t
printf 'one\ntwo\n' > a.txt && git add a.txt && git commit -qm init && git switch -qc feature
printf 'one\nTWO\n' > a.txt
"$ARV" submit -m "first"                       # next: Run arv wait r_1 to block until the human verdict.
"$ARV" wait --timeout 0; echo "exit=$?"        # exit=3, verdict: pending, next: No verdict yet…
```

Тред людини і вердикт `changes_requested`, поки `wait` чекає в фоні:

```bash
( "$ARV" wait --timeout 30 > wait.out; echo "exit=$?" >> wait.out ) &
sleep 1
sqlite3 .arv/arv.db "INSERT INTO thread (review_id, round_id, file, side, line_start, line_end, type) VALUES (1, 1, 'a.txt', 'new', 2, 2, 'blocking');
INSERT INTO comment (thread_id, round_id, author, body, created_at) VALUES (1, 1, 'human', 'Why upper case?', '2026-11-17T00:00:00.000Z');
UPDATE round SET verdict = 'changes_requested', verdict_note = 'See the thread' WHERE review_id = 1 AND number = 1;"
wait; cat wait.out
```

Очікування: `wait` завершився менш ніж за 1 с після `UPDATE`, вивід — форма §4.3:
`review: r_1`, `round: 1`, `verdict: changes_requested`, `note: See the thread`, `threads[1]{…}:` з
`t1,blocking,a.txt,2,open,Why upper case?`, `next: "Fix each open thread, …"` і `exit=2`. Він
побайтово збігається з `"$ARV" show` (крім рядка `exit=`).

```bash
"$ARV" reply t1 -m "Reverted, it was a typo" --fixed; echo "exit=$?"   # status: resolved, open: 0, exit=0
printf 'one\ntwo\n' > a.txt && "$ARV" submit -m "second"
sqlite3 .arv/arv.db "UPDATE round SET verdict = 'approved' WHERE review_id = 1 AND number = 2; UPDATE review SET status = 'approved' WHERE id = 1;"
"$ARV" wait; echo "exit=$?"                                             # verdict: approved, threads: [], exit=0
"$ARV" --format json wait                                               # той самий стан одним JSON-об'єктом
```

## 4. Фактичні результати

Прогін 2026-11-17, macOS arm64, .NET SDK 11.0.100, гілка `claude/005-agent-cli-2348f3`. Windows не
перевірялася (перевірить CI після появи GitHub-репозиторію).

| Перевірка | Результат |
|---|---|
| `ARV_PUBLISH_TEST=1 dotnet test` (з вбудованим web) | 715/715 пройдено, 0 пропусків |
| `dotnet test -p:ArvSkipWeb=true` | 715 тестів: 711 пройдено, 4 пропуски (web без `web/dist`, publish без `ARV_PUBLISH_TEST`) |
| `ARV_PUBLISH_TEST=1 … PublishTests` | 2/2 пройдено, 0 збігів `IL[0-9]{4}` |
| `dotnet publish src/Arv.Cli -c Release -r osx-arm64` | код 0, 0 збігів `IL[0-9]{4}`, бінарник 3,98 МБ; один рядок `warning` — нотатка `dsymutil` про debug map у `libRuntime.WorkstationGC.a` рантайму .NET, не MSBuild/AOT |
| Фікстури TOON v4.4 (`ToonFixtureTests`) | 160/160 |
| SC-002 (`WaitProcessTests`, 5 повторів × approved/changes_requested) | усі пройдено; затримка < 1 с від запису вердикту |
| SC-003 | `wait --timeout 2` → код 3 за 2–3,5 с |
| SC-006 | `reply`: медіана 65 мс (5 запусків debug-apphost); `wait`: < 200 мс CPU за 4 с очікування |

Ручний сценарій §3 на AOT-бінарнику:

- `submit` → `next: Run arv wait r_1 to block until the human verdict.`; `wait --timeout 0` → стан
  `pending`, `next: No verdict yet. Run arv wait r_1 again.`, код 3.
- Фоновий `wait --timeout 30` завершився одразу після `UPDATE` через `sqlite3` (в межах точності
  вимірювання оболонкою) з кодом 2. Вивід — форма §4.3 з `note: See the thread`, рядком треду
  `t1,blocking,a.txt,2,open,Why upper case?` і `next` у лапках (кома); `diff` з `arv show` —
  ідентичні.
- `reply t1 … --fixed` → `status: resolved`, `open: 0`, `next: Run arv submit -m <summary> to submit
  the fixes.`
- Другий `submit` → `round: 2` (`files: 4`, бо файли виводу сценарію `wait.out` тощо лежать у
  робочому дереві тимчасового репозиторію й потрапили в знімок; це властивість сценарію, не
  дефект).
- `wait` після `approved` → `verdict: approved`, `threads: []`, `next: Approved. Commit without changing
  files.`, код 0; `--format json wait` → той самий стан одним JSON-об'єктом.
