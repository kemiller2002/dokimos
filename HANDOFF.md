# Dokimos handoff

## Objective

Operate Dokimos as Echelon Foundry's longitudinal code-quality evidence system and complete its standardized Echelon distribution path.

## Current state

- Dokimos is operational: self-measurement, immutable snapshots, comparison, policy evaluation, durable evidence history, quality gates, results projection, Forma UI, and Folio output are implemented.
- The current release is `dokimos-v0.12.0` (2026-12-01, `main` commit `3cbb1df`). Releases 0.3.0 through 0.12.0 added construction, completion and requirement verification, evidence reuse, the verification compiler and the Forma icon audit; `context/CURRENT-STATE.md` lists them.
- Standard Echelon distribution is complete: `dokimos-v0.2.0` declared `echelon.repository-lifecycle` v1 and passed Conditor's clean-host proof with zero drift (conditor#23). Do not duplicate Conditor's resolver inside Dokimos.
- Dokimos is a member of Registry profile `echelon-engineering` 0.2.0 (pinned at 0.2.0) and of `echelon-current` 1.43.0 (range `>=0.2.0 <1.0.0`).

## Validation

Run:

```bash
./praxis registry check
./praxis validate
dotnet restore Dokimos.sln
dotnet build Dokimos.sln --configuration Release
dotnet test Dokimos.sln --configuration Release --no-build
```

Release validation additionally runs Dokimos's own gate, package installation, native publishing, archive checks, Registry release-contract generation, checksums, and GitHub provenance attestation.

## Ownership boundary

- `.dokimos/policy.json`: created if missing, then user-owned and preserved by upgrade.
- `.github/workflows/dokimos.yml`: Dokimos-owned only when it carries the Dokimos ownership header; upgrade may replace it.
- `.dokimos/installation.json`: Dokimos-owned lifecycle record; upgrade may replace it.
- Unknown ownership fails closed rather than overwriting user content.

## Next action

1. Pick the next item from `./praxis work ready` or the open issues listed in `context/CURRENT-STATE.md`.
2. Catalog future releases in Echelon Registry from the exact published `dokimos.release.json`; decide whether `echelon-engineering` should move to a successor version pinning a newer Dokimos.
3. Run a macOS clean-host proof when infrastructure exists.
4. Provenance adoption remains issue #12.
