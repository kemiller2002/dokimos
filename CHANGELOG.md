# Changelog

Dokimos release versions are declared by `<Version>` in `Directory.Build.props`
and published as the GitHub release `dokimos-v<Version>` by
`.github/workflows/release.yml`.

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
