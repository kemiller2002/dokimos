# Current State

Updated: 2026-12-04

## Established

- Project charter, comprehensive requirements, and architecture boundaries.
- Ordo/SDE 1.3.0 and ROS 3.1.4 canonical foundation artifacts.
- Requirement 0: longitudinal evidence is foundational.
- Versioned Dokimos snapshot schema and metric catalog.
- Immutable bootstrap observations from real CI history.
- Comparison/trend engine with unavailable and incompatible evidence semantics.
- Finding lifecycle including resurfacing.
- Baseline threshold and best-demonstrated-state ratchet policy.
- Git temporal model for commit frequency, churn, first/last change, and rename evidence.
- Confidence-bearing repeated-region history.
- Decomposable hotspot evidence without a universal opaque score.
- First conservative F# structural source analyzer.
- Dokimos CLI measurement surface.
- CI self-measurement and Git-history evidence artifact generation.
- Candidate rule DOK-FS-001 discovered from repeated F# record-inference failures.
- Snapshot-to-snapshot comparison pipeline.
- Forma, Folio, and Aegis integration requirements aligned.

## Website (DOK-WEB-001)

- Static public site in `site/`, built with `npm run build` into `dist/` and deployed by `.github/workflows/deploy-pages.yml` to `dokimos.echelonfoundry.com`.
- Pull requests run `.github/workflows/site-validation.yml` (ROS, Visual Engineering, site tests, build, browser audit) without deploying.
- Pending external actions: Pages source = GitHub Actions, custom domain, DNS CNAME, HTTPS enforcement, post-deploy verification. See `docs/website/DEPLOYMENT.md`.

## Operationalization (DOK-OPS, `requirements/OPERATIONAL-REQUIREMENTS.md`)

Dokimos is operational. PR #5 merged to `main` as `2923d18`; every DOK-OPS work
item is complete except DOK-OPS-026 (external). Run-by-run evidence is in
[`docs/operations/OPERATIONAL-EVIDENCE.md`](../docs/operations/OPERATIONAL-EVIDENCE.md).

- Self-CI on `main` runs the full loop and persists to branch `dokimos-evidence`; the first schema-2.0.0 baseline was accepted by dispatch (DOK-OPS-003).
- Release `dokimos-v0.1.0` published from `main` (DOK-OPS-009): .NET tool `EchelonFoundry.Dokimos.Cli`, native archives, checksums, release manifest, package validation.
- Registered in kemiller2002/echelon-registry (DOK-OPS-012/027).
- Second-repository proof in kemiller2002/aegis (DOK-OPS-010/025): pinned reusable action and released package; PR gate, `main` persistence, accepted baseline and history retrieval all shown by real runs.
- Results UI (Forma) and printable report (Folio) render from the `dokimos.results` contract (DOK-OPS-019/020). CLI faults go through Aegis (DOK-OPS-021).

Standard Echelon distribution (DOK-OPS-026 … 029) is proven:

- `dokimos-v0.2.0` published from `main` commit `e641048` with six self-contained native archives and a shared-contract `echelon.release/v2` manifest; it declares Registry's generic `echelon.repository-lifecycle` v1 contract.
- Cataloged in Echelon Registry (kemiller2002/echelon-registry#21) with the `dokimos-proof` 0.1.0 profile.
- Conditor's generic Registry lifecycle path (kemiller2002/conditor#23) installed, initialized, verified and re-applied Dokimos 0.2.0 on a clean linux-x64 host with zero drift (Actions run 37003356848). Conditor contains no Dokimos-specific code.

Registry profile membership:

- `echelon-engineering` 0.2.0 (kemiller2002/echelon-registry#23, merged 2026-10-14) pins Dokimos 0.2.0 as a `repository-lifecycle` component; its linux-x64 set passed Conditor's clean-host proof with zero drift (Actions run 37019901126). `echelon-engineering` 0.1.0 and the frozen Indy Init 2026 profile are unchanged.
- `echelon-current` 1.43.0 requires Dokimos in the range `>=0.2.0 <1.0.0`.
- Registry catalogs Dokimos 0.2.0 and 0.6.0 through 0.12.0; 0.3.0, 0.4.0 and 0.5.0 are released but not cataloged.

## Releases since 0.2.0

The current release is `dokimos-v0.12.0` (2026-12-01, commit `3cbb1df`); `Directory.Build.props` declares 0.12.0. Each release was published by the release workflow from `main`.

| Release | Date | Headline (merged PRs) |
|---|---|---|
| 0.3.0 | 2026-10-13 | Change-quality ratchet and exceptions (#18), Forma icon enforcement (#26, #27), source-conservation audit (#29), construction verification (#31, #33), behavioral oracle (#32) |
| 0.4.0, 0.5.0 | 2026-10-13 | Ordo pattern-recognition audit (#37), decision-completeness verification (#38) |
| 0.6.0 | 2026-10-19 | Independent completion verification (#44, #45, #46) |
| 0.7.0 | 2026-10-20 | Attested completion evidence (#47) |
| 0.8.0 | 2026-10-27 | Evidence reuse with content-addressed identity and freshness (#56, #57) |
| 0.9.0 | 2026-10-28 | Failures block reuse; release checkpoint refuses reuse (#58, #59, #60) |
| 0.10.0 | 2026-11-02 | Verification compiler (#62, #63, #64) |
| 0.11.0, 0.11.1 | 2026-11-03/04 | Manifest-driven requirement verification, url-input component (#65, #67, #69) |
| 0.12.0 | 2026-12-01 | Forma icon usage audit (#79), quality-gate install retries (#80) |

Unreleased on `main`: none (the 0.12.0 release is the `main` head, `3cbb1df`).

Open, external or owner decisions:

- A macOS clean-host proof of the Registry lifecycle path has not been run.
- Open issues: #12 (Praxis provenance adoption), #16 (change-quality ratchet and architectural delta evidence), #17 (copied Praxis repository identity), #22 (test-value and anti-greenwash signals), #28 (ECIR-004 coverage and drift), #30 (CONSTRUCT-005 provenance), #34 (UI layout/action conformance), #41 (color token conformance). Several were partly addressed by merged PRs; check each issue before treating it as unstarted.
- Conditor's broader Registry consumption remains kemiller2002/conditor#12.
- nuget.org publication needs Trusted Publishing (`DOKIMOS_NUGET_PUBLISH`, `DOKIMOS_NUGET_USER`, environment `nuget`).
- Source available under PolyForm Noncommercial 1.0.0 for permitted noncommercial uses. Commercial use requires a separate license from Echelon Foundry. Previously distributed versions remain subject to the licenses under which they were released.

## Resume point

1. Pick the next item from `./praxis work ready` or the open issues above.
2. Catalog future releases in Echelon Registry from the exact published `dokimos.release.json`, and decide whether `echelon-engineering` should move to a successor version that pins a newer Dokimos.
3. Run a macOS clean-host proof when infrastructure is available.
