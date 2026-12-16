# Quickstart: Lessons (007)

Перевірка критерію 007 (SC-001) вручну на AOT-бінарнику. **Лише в тимчасовому репозиторії**: збірка 007
мігрує `.arv/arv.db` до схеми v3, а глобальний `arv` (v2) у хуках будь-якого worktree таку базу не
відкриє і закриє гейт (research R-SCHEMA-1).

## Підготовка

```bash
cd <корінь worktree arv>
dotnet publish src/Arv.Cli -c Release -r osx-arm64 -o out/007
```

```bash
export ARV="$PWD/out/007/arv"
T=$(mktemp -d) && cd "$T" && git init -q -b main && git commit -q --allow-empty -m init
git switch -q -c feature && printf 'a\nb\n' > a.txt
```

## Сценарій

1. `"$ARV" submit -m "first"` → `r_1`, раунд 1. `"$ARV" serve` у другому терміналі; відкрити UI.
2. В UI на `a.txt:1` створити тред, натиснути «Lesson». (Або `curl` до REST: `POST /api/reviews/r_1/threads`,
   `PATCH /api/threads/t1 {"is_lesson": true}`.)
3. `"$ARV" show` → є `lessons[1]{thread,file,lines,note,body}` з `t1`, `next` згадує `arv lesson propose`.
4. `"$ARV" lesson propose t1 --title "Compare strings ordinally" -m "Pass StringComparison.Ordinal."` → код 0,
   `status: pending`; UI показує пропозицію без оновлення сторінки.
5. В UI «Approve» → `.arv/lessons/compare-strings-ordinally.md` з `count: 1` і одним походженням.
6. `"$ARV" lesson list` → `compare-strings-ordinally,1,…`.
7. Друге рев'ю на іншій гілці: `git switch -q -c feature2 main`, змінити файл, `submit` → `r_2`; тред t2
   позначити уроком.
8. `"$ARV" lesson propose t2 --repeats compare-strings-ordinally` → `kind: repeat`; в UI «Approve».
9. `"$ARV" lesson list` → `count` 2; файл має `count: 2` і два рядки походжень; нових файлів немає.
10. Відхилення: позначити ще один тред, запропонувати, «Reject» з приміткою → `show` показує тред знову з `note`.

## Фактичні результати

### SC-001 на AOT-бінарнику (T027, 2026-12-16, osx-arm64, `dotnet publish -c Release -r osx-arm64`)

Тимчасовий репозиторій; дії людини — через REST запущеного `arv serve` (як UI), дії агента — CLI.
Ключ бази замінено на `<key>`.

```text
$ arv submit -m "first"
review: r_1
round: 1
files: 1
next: Run arv wait r_1 to block until the human verdict.
(exit 0)

(REST: t1 created on a.txt:1-2 and marked as a lesson)

$ arv show
review: r_1
round: 1
verdict: pending
summary: first
threads[1]{id,type,file,lines,status,body}:
  t1,blocking,a.txt,1-2,open,Culture-sensitive comparison.
lessons[1]{thread,file,lines,note,body}:
  t1,a.txt,1-2,"",Culture-sensitive comparison.
next: "Propose each lesson with arv lesson propose <thread> --title <title> -m <text>, then run arv wait r_1."
(exit 0)

$ arv lesson propose t1 --title "Compare strings ordinally" -m "Pass StringComparison.Ordinal."
thread: t1
review: r_1
kind: new
status: pending
waiting: 0
next: The human approves lessons in the UI. Continue with the review.
(exit 0)

(REST: approve t1)

$ arv lesson list
lessons[1]{id,count,title,file}:
  compare-strings-ordinally,1,Compare strings ordinally,.arv/lessons/compare-strings-ordinally.md
next: "When a marked thread repeats a lesson, run arv lesson propose <thread> --repeats <id>."
(exit 0)

$ arv submit -m "second"
review: r_2
round: 1
files: 1
next: Run arv wait r_2 to block until the human verdict.
(exit 0)

(REST: t2 created on a.txt:1-2 of r_2 and marked as a lesson)

$ arv lesson propose t2 --repeats compare-strings-ordinally
thread: t2
review: r_2
kind: repeat
repeats: compare-strings-ordinally
status: pending
waiting: 0
next: The human approves lessons in the UI. Continue with the review.
(exit 0)

(REST: approve t2)

$ arv lesson list
lessons[1]{id,count,title,file}:
  compare-strings-ordinally,2,Compare strings ordinally,.arv/lessons/compare-strings-ordinally.md
next: "When a marked thread repeats a lesson, run arv lesson propose <thread> --repeats <id>."
(exit 0)

$ cat .arv/lessons/compare-strings-ordinally.md
---
title: Compare strings ordinally
count: 2
created: 2026-12-16
updated: 2026-12-16
---

Pass StringComparison.Ordinal.

## Occurrences

- 2026-12-16 <key>/r_1/t1 feature a.txt:1-2
- 2026-12-16 <key>/r_2/t2 feature2 a.txt:1-2

$ ls .arv/lessons
compare-strings-ordinally.md
```

Автоматично той самий сценарій перевіряє `tests/Arv.Cli.Tests/LessonsDoneCriteriaTests.cs` (T026) через
apphost: один файл, `count: 2`, два походження, `arv lesson list` → 2, поза `.arv/` нічого не змінено.

- Базова точка (T001, 2026-11-26, до змін 007): `dotnet test -p:ArvSkipWeb=true` — 1598 passed; `npm test` — 117 passed.

### Перевірка UI (T025, 2026-12-16, збірка 007, тимчасовий репозиторій, вбудований браузер)

- US1: позначка «Lesson» на треді → блок «Waiting for the agent…» з’являється без перезавантаження;
  `arv lesson propose t1 …` з CLI → пропозиція в картці треда за подією `lesson.updated`.
- US2: «Edit» → назву змінено → «Approve» → блок «Lesson · approved» з посиланням на урок; файл має
  виправлену назву. «Reject» з приміткою → «proposal rejected», примітку видно, «Write it yourself» доступна.
- US3: `arv lesson propose t2 --repeats …` → «This repeats <урок> — seen once so far»; «Approve» →
  «seen twice so far», `count: 2`, два походження.
- US5: «Write it yourself» на новому позначеному треді: порожня форма → «Give the lesson a title.»;
  назва й текст → «Approve» → урок затверджено одразу, автор «You». Вкладка «Repeat of a lesson» на
  іншому треді → вибір уроку → «Approve» → «seen 3 times so far».
- Зняття позначки з треда з очікуваною пропозицією → «Lesson · proposal withdrawn».
- US4: `/lessons` — уроки за лічильником, текст із переносами, походження; рядок з чужим `store_key`
  (дописаний руками) — без посилання; нечитабельний файл — у попередженні «Skipped…»; посилання з картки
  треда відкриває `/lessons#<id>` і підсвічує урок.

![Пропозиція агента, темна тема](screenshots/proposal-dark.jpg)
![Затверджений урок людини, світла тема](screenshots/approved-light.jpg)
![Сторінка /lessons, темна тема](screenshots/lessons-dark.jpg)
![Сторінка /lessons, світла тема, підсвічений урок](screenshots/lessons-light.jpg)

### Фінальна перевірка (T028, 2026-12-16)

- `dotnet test` (з вебзбіркою): 2120, з них 2070 пройшли, 50 пропущено, 0 помилок.
- `cd web && npm test`: 9 файлів, 163 тести пройшли.
- `ARV_PUBLISH_TEST=1 dotnet test`: 2072 пройшли, 48 пропущено, 0 помилок; AOT-публікація без IL/AOT-попереджень.
- Нових залежностей немає (package.json і csproj 007 не змінювала).
