# Quickstart: перевірка спеки 002

Сценарії доводять критерій готовності з `docs/plan.md` §5 і критерії успіху спеки. Команди
виконуються з кореня репозиторію на macOS. Windows перевіряє CI після створення
GitHub-репозиторію.

## Передумови

- Те саме, що для 001 ([001 quickstart](../001-foundation/quickstart.md)), і git ≥ 2.31.

## 1. Тести

```bash
dotnet build Arv.slnx -p:ArvSkipWeb=true
dotnet test -p:ArvSkipWeb=true
```

Очікування: 0 попереджень, усі тести зелені. Критерії перевіряють такі тести:

- `DoneCriteriaTests` — SC-001…SC-003;
- `MultiProcessTests` — SC-005, SC-006;
- `WorkTreeUntouchedTests` — SC-004.

## 2. AOT-публікація без попереджень (SC-009)

```bash
dotnet publish src/Arv.Cli -c Release -r osx-arm64 -o out 2>&1 | tee publish.log
grep -cE 'IL[0-9]{4}' publish.log   # очікується 0
```

Також можна запустити `ARV_PUBLISH_TEST=1 dotnet test -p:ArvSkipWeb=true` (тест публікації з 001).

## 3. Два раунди вручну з AOT-бінарника (SC-001…SC-003)

Опублікований бінарник `out/arv`. Тимчасовий репозиторій:

```bash
R=$(mktemp -d) && cd "$R" && git init -q -b main && git config user.name t && git config user.email t@t
printf 'one\ntwo\n' > a.txt && git add a.txt && git commit -qm init && git switch -qc feature
printf 'one\nTWO\n' > a.txt && mkdir -p new/dir && echo hi > new/dir/b.txt && echo x > ignored.log && echo '*.log' > .gitignore
git status --porcelain > /tmp/before.txt
"$OLDPWD/out/arv" submit -m "first"; echo "exit=$?"
```

Очікування:
- вивід містить `review: r_1`, `round: 1`, `files: 3` (`a.txt`, `.gitignore`, `new/dir/b.txt`);
- `exit=0`;
- `git status --porcelain` збігається з `/tmp/before.txt`, крім рядка `?? .arv/`: до `arv init` кореневий
  `.gitignore` не змінюється, а базу виключає `.arv/.gitignore` (001, FR-016);
- `git for-each-ref refs/arv` показує один ref.

```bash
git show --stat "$(git for-each-ref --format='%(refname)' refs/arv | head -1)"   # містить new/dir/b.txt, без ignored.log і .arv/
printf 'one\nTWO\nthree\n' > a.txt
"$OLDPWD/out/arv" submit -m "second"; "$OLDPWD/out/arv" submit -m "again"
"$OLDPWD/out/arv" show; echo "exit=$?"
```

Очікування:
- другий `submit` дає `round: 2`;
- третій дає `unchanged: true`;
- `show` друкує `round: 2`, `verdict: pending`, `threads: []` і `exit=0`;
- у `git for-each-ref refs/arv` два ref-и.

`"$OLDPWD/out/arv" --format json show` (`--format` — глобальна опція, стоїть перед командою) друкує той самий стан одним JSON-об'єктом.

Interdiff 1→2 (рівно один доданий рядок `three` у `a.txt`) перевіряє `DoneCriteriaTests` через
`ReviewService.GetInterdiff`. Окремої CLI-команди для diff у 002 немає (UI — 003/004).

## 4. Помилки

```bash
cd "$(mktemp -d)" && git init -q && "$OLDPWD/out/arv" submit -m x; echo "exit=$?"   # no commits → 1
```

Інші випадки перелічено в [contracts/cli.md](contracts/cli.md) і покрито `SubmitCommandTests` та
`ShowCommandTests`.
