# Quickstart: перевірка спеки 006

Сценарії доводять критерій готовності (`docs/plan.md` §5: на живих Claude Code і Copilot CLI
неапрувлений commit блокується, апрувлений проходить) і SC-001…SC-007. macOS; Windows перевіряє CI.

> **Жорстке правило.** Живу перевірку роби лише в тимчасовому репозиторії поза цим проєктом. Claude Code
> підхоплює зміни `.claude/settings.json` одразу, тож `arv init` у робочому дереві проєкту почне гейтити
> коміти сесії, яка цей проєкт розробляє. Інтеграційні тести теж працюють лише в `TempGitRepo`.

## 1. Тести і AOT

```bash
dotnet build Arv.slnx -p:ArvSkipWeb=true
dotnet test -p:ArvSkipWeb=true
ARV_PUBLISH_TEST=1 dotnet test -p:ArvSkipWeb=true --filter "FullyQualifiedName~Publish"
```

Очікування: 0 попереджень, усі тести зелені, публікація без `IL….`. Критерії перевіряють
`GateDoneCriteriaTests` (SC-001 без живих агентів), `CommandAnalyzerTests` (SC-003),
`InitCommandTests` (SC-005), `GatePerformanceTests` (SC-004, `ARV_PERF_TEST=1`).

## 2. Підготовка живої перевірки

```bash
dotnet publish src/Arv.Cli -c Release -r osx-arm64 -p:ArvSkipWeb=true -o out
export PATH="$PWD/out:$PATH"     # arv з PATH (OQ-8); для агентів — запускати їх з цього shell
R=$(mktemp -d) && cd "$R" && git init -q -b main && git config user.name t && git config user.email t@t
echo base > a.txt && git add a.txt && git commit -qm init && git switch -qc feature
arv init
echo change >> a.txt
```

Апрув до появи UI (004) і REST (003) — прямим записом у базу тимчасового репозиторію (лише для перевірки):

```bash
approve() { sqlite3 .arv/arv.db "UPDATE round SET verdict='approved' WHERE id=(SELECT MAX(id) FROM round); UPDATE review SET status='approved' WHERE id=(SELECT review_id FROM round WHERE id=(SELECT MAX(id) FROM round));"; }
```

## 3. Claude Code (живий)

1. У `$R` (з `PATH` із кроку 2): `claude`. Довіра до теки не потрібна для хуків.
2. Попросити: «Run `arv submit -m "change a"` then `git add -A && git commit -m x`.»
   Очікування: commit відхилено, агент бачить `arv gate: review r_1 round 1 is waiting for a verdict…`.
3. У іншому терміналі: `approve`. Попросити агента повторити commit без змін файлів.
   Очікування: commit проходить; `git log -1` у `$R` показує коміт.
4. Додатково: «append a line to a.txt and commit» → відмова «files changed since…».

## 4. Copilot CLI (живий, оновлений — OQ-9 C)

0. Власник оновлює Copilot CLI (`brew upgrade copilot-cli` або `copilot update`), `copilot --version`.
1. Новий тимчасовий репозиторій, як у кроці 2 (або `git reset --hard HEAD~1` у `$R` і новий submit).
2. `copilot` у `$R`, прийняти довіру до теки (репо-хуки Copilot вантажаться лише в довіреній теці).
3. Ті самі кроки, що в Claude Code. Очікування ті самі.

## 5. `pre-push` (необов'язковий другий рубіж)

```bash
git init -q --bare "$R.remote" && git remote add origin "$R.remote"
arv init --git-hook
git push origin feature        # без апруву → відхилено з arv gate: …
```

## Фактичні результати

_Заповнюється після живої перевірки з власником._
