# Changelog

Dokimos release versions are declared by `<Version>` in `Directory.Build.props`
and published as the GitHub release `dokimos-v<Version>` by
`.github/workflows/release.yml`.

## Unreleased

### Changed

- A policy member the published schema does not name, at any level, is refused
  (exit 2) instead of dropped; `$schema` is allowed. A 1.0.0 policy with rules
  that need 1.1.0 is refused too, and the schema now says so.
- `dokimos verification coverage` refuses unknown `--scope` names, an empty
  scope and `--require-verified` values other than `true` or `false` (exit 2),
  and a plan without obligations under `--require-verified true` (exit 3).
  Scope names are trimmed.
- `dokimos verification coverage` rejects every result when the tree has tracked
  changes, and names the changed files in `rejectedRuns`.
- Git history is exported with `-z`, and a rename counts under the new name, so
  change counts of renamed files and of files with non-ASCII names rise from 0.
  History exported without `-z` is still read. `dokimos.git-temporal` is now
  version 2.
- The quality-gate action has a `test-outcome` input, set by the workflow that
  `dokimos init` writes. Existing adopters receive it with `dokimos upgrade`.

### Fixed

- A TRX file whose run failed without a failed test, or that lacks its main
  counts, is a failed collection instead of zero failed tests.
  `dokimos.dotnet-test-results` is now version 2.
- The quality gate compares a run with itself only when no baseline was ever
  accepted or the evidence branch does not exist. A damaged or unreachable
  evidence store exits 3.
- An interrupted evidence-store write no longer blocks the store, and a failed
  write reports the write error.

## 0.13.0

### Changed

- `dokimos init` and `dokimos upgrade` write a managed workflow
  (`.github/workflows/dokimos.yml`) that passes Conditor's portfolio CI policy
  (`conditor ci-policy check`, Conditor 0.10.34) (WI-0043):
  - CIP-002: a workflow-level concurrency group per workflow, event and ref,
    `${{ github.workflow }}-${{ github.event_name }}-${{ github.ref }}`. The
    group never includes the commit (CIP-001). Superseded runs on pull requests
    and branches are cancelled; runs on the default branch are never cancelled.
    A `workflow_dispatch` baseline acceptance on the default branch has its own
    group, so a push run cannot cancel or queue behind it.
  - CIP-005: the `quality` job has `timeout-minutes: 30`.
  - Existing adopters receive the new workflow with `dokimos upgrade`, which
    replaces a workflow carrying the "Managed by Dokimos" header. Pass the same
    `--source`, `--build-target`, `--evidence-branch`, `--default-branch` and
    `--package-sha256` values the installation was created with.

### Fixed

- `dokimos verification coverage` without `--candidate` judges results against
  the HEAD commit of the Git work tree containing `--root` instead of the
  candidate the results manifest names, so a passing result recorded at an
  earlier commit no longer verifies a later tree (Dokimos.Cli `GitHead`; PR #83,
  WI-0042). Outside Git, and with an explicit `--candidate`, behaviour is
  unchanged.
