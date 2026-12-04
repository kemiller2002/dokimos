# Verification: handoff and current-state rewrite (WI-0041, 2026-12-04)

Each fact added to `HANDOFF.md` and `context/CURRENT-STATE.md` was checked
against a primary source before it was written.

| Claim | Check | Result |
|---|---|---|
| Current release is 0.12.0 at `main` head | GitHub releases API: `dokimos-v0.12.0` target `3cbb1dfa`; `git log origin/main -1` = `3cbb1df`; `Directory.Build.props` `<Version>0.12.0</Version>` | match |
| Release dates 0.3.0 … 0.12.0 | GitHub releases API `published_at` | match |
| PR-to-release attribution in the release table | each PR's `merge_commit_sha` from the pulls API tested with `git merge-base --is-ancestor` against the release tag; #37 is first contained in 0.4.0, #38 in 0.5.0, #39 in 0.6.0 | match |
| `echelon-engineering` 0.2.0 pins Dokimos 0.2.0 | `profiles/echelon-engineering-0.2.0.profile.json` on Registry `main` | `exact: 0.2.0` |
| Merged proof bytes | `resolved/echelon-engineering/0.2.0/linux-x64.json` on Registry `main` sha256 `d28e308b…`, equal to the set proven by Conditor run 37019901126; proof commit `b36f486` is an ancestor of Registry `main` | match |
| `echelon-current` 1.43.0 Dokimos range | `profiles/echelon-current.profile.json` on Registry `main` | `range: >=0.2.0 <1.0.0` |
| Cataloged Dokimos releases | `releases/dokimos/` on Registry `main` | 0.2.0, 0.6.0–0.12.0 |
| Open issues | issues API `state=open` | #12, #16, #17, #22, #28, #30, #34, #41 |
| Dokimos #10 closed, Conditor #12 open | issues API | match |
| Repository governance | `./praxis validate` | passed |
