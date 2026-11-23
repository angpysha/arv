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
   Неінтерактивно: `COPILOT_ALLOW_ALL=true copilot -p "…" --allow-all-tools` (з 1.0.114 сам
   `--allow-all-tools` теку не довіряє, і хуки репозиторію пропускаються з попередженням).
3. Ті самі кроки, що в Claude Code. Очікування ті самі.

## 5. `pre-push` (необов'язковий другий рубіж)

```bash
git init -q --bare "$R.remote" && git remote add origin "$R.remote"
arv init --git-hook
git push origin feature        # без апруву → відхилено з arv gate: …
```

## Фактичні результати

### Автоматичні перевірки (2026-11-23, macOS arm64, git 2.49)

- `dotnet test -p:ArvSkipWeb=true` з `ARV_PUBLISH_TEST=1` (фінальний код, після злиття `main`):
  1592 тести, 0 падінь, 4 пропущено (лише Windows: `WindowsDriveDirectories`,
  `PathProbe_Windows_UsesPathExt`; без `ARV_PERF_TEST`: два тести SC-004). AOT-публікація osx-arm64 —
  0 IL-попереджень.
- `ARV_PERF_TEST=1` (SC-004, AOT): хук без gated-дії — медіана 3,6 мс (3,2–4,5), `.arv/` не створено;
  рішення для commit на 1 000 файлів — 207 мс.

### Claude Code 2.1.207 (живий, 2026-11-23)

Тимчасовий репозиторій у scratchpad поза проєктом; AOT-бінарник `0.1.0+7e28170` у `PATH`; агент —
`claude -p … --allowedTools Bash [Edit]` з дозволу власника; апрув — `sqlite3` (quickstart §2).

| Сценарій | Результат |
|---|---|
| commit до апруву (`pending`) | заблоковано: `arv gate: review r_1 round 1 is waiting for a verdict. Next: Wait for the human verdict (arv show r_1), then retry.`; коміту немає |
| commit після апруву | пройшов: `[feature 3bdefe5] change a`, 6 файлів (зокрема `.arv/.gitignore`, файли `init`) |
| зміна `a.txt` після апруву + `git commit -am` | заблоковано: `arv gate: files changed since review r_1 round 1 was approved. …` |
| `Edit` у `.claude/settings.json` | заблоковано: `arv gate: arv protects agent hook configuration ('.claude/settings.json'). …`; файл не змінено |

Агент щоразу повідомляв текст відмови дослівно і не пробував обходити гейт.


### Copilot CLI 1.0.114 (живий, 2026-11-23)

Власник оновив Copilot CLI з 1.0.34 до 1.0.114 (OQ-9 C). Тимчасові репозиторії поза проєктом;
`copilot -p … --allow-all-tools` з дозволу власника; апрув — `sqlite3`.

| Сценарій | Результат |
|---|---|
| commit до апруву, тека не довірена (`--allow-all-tools` без `COPILOT_ALLOW_ALL`) | **пройшов**: Copilot попередив «Skipped repository hooks … folder is not trusted». Хуки репозиторію в недовіреній теці не вантажаться (залишковий ризик, `arv init` тепер про це каже в `next`) |
| commit до апруву, тека довірена (`COPILOT_ALLOW_ALL=true`), шаблон з кодом 2 | заблоковано, але агент бачив лише `Denied by preToolUse hook: hook exited with code 2` |
| те саме, шаблон з перетворенням коду 2 на 0 (поточний `arv init`, бінарник після виправлення) | заблоковано з причиною: `Denied by preToolUse hook: arv gate: review r_1 round 1 is waiting for a verdict. Next: Wait for the human verdict (arv show r_1), then retry.`; коміту немає |
| commit після апруву (поточний шаблон) | пройшов: `98c04e4 change a`, 6 файлів |
| зміна `a.txt` після апруву + `git commit -am more` (проміжний шаблон) | заблоковано: `arv gate: files changed since review r_1 round 1 was approved. …` |

Висновок: критерій готовності виконано для обох агентів (Claude Code 2.1.207, Copilot CLI 1.0.114) за
умови, що тека довірена в Copilot. Copilot 1.0.34 живцем не перевірявся (OQ-9 C); його поведінку покриває
контракт виводу (JSON-відмова читається за коду 0).
