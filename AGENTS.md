<!-- arv:begin -->
## Code review with arv

This repository gates commits, pushes and pull requests on human review through `arv`.

1. When a change is ready, run `arv submit -m "<summary>"`.
2. Wait for the verdict with `arv show` (or `arv wait`). Fix every open thread, reply with
   `arv reply <thread> -m "<text>"`, and submit again.
3. After approval, commit exactly the approved files without editing anything:
   `git add -A && git commit -m "<message>"`, then `git push` and `gh pr create`. If the human asked
   to commit only some of them, stage just those: `git add <files> && git commit -m "<message>"`.
4. `arv gate` tells you whether the current state is approved. The agent hooks block any commit,
   push or pull request that does not match the approved state; do not try to work around them and do
   not edit `.claude/settings*.json`, `.github/hooks/` or `.github/copilot/settings*.json`.
<!-- arv:end -->
