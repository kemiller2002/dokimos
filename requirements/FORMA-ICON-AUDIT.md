---
id: RQ-DOKIMOS-ICON-001
title: Audit Forma icon usage in static HTML against a pinned registry
status: draft
version: 0.1.0
owners: [dokimos-maintainers]
created: 2026-11-30
updated: 2026-11-30
priority: high
related_documents:
  - https://github.com/kemiller2002/dokimos/issues/25
  - docs/forma-icon-audit.md
tags: [forma, icons, accessibility, verification, evidence]
provenance:
  contributions:
    EXE-20261130T202743308Z-9eb5550c:
      operations: [created]
      at: 2026-11-30T20:34:39.853Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "GH-25 Forma icon audit requirement"
---

# Audit Forma icon usage in static HTML against a pinned registry

Tracked by Dokimos issue [#25](https://github.com/kemiller2002/dokimos/issues/25).
Implemented by `dokimos icons audit` (`src/Dokimos.Core/IconAudit.fs`,
`src/Dokimos.Cli/IconsCommand.fs`); behaviour and limits are in
[`docs/forma-icon-audit.md`](../docs/forma-icon-audit.md).

## Requirements

- **DOKIMOS-ICON-001.1:** Dokimos SHALL provide a deterministic, dependency-light, opt-in audit of generated or static HTML against an explicitly pinned Forma icon registry (`icons/registry.json` of a named Forma release). A registry that does not declare the pinned version SHALL be refused, never treated as a pass.
- **DOKIMOS-ICON-001.2:** The audit SHALL diagnose unknown icon IDs, deprecated icon names (from an explicit consumer policy), native icon-only controls with no accessible name, and explicit icon sizes outside the reviewed set (16, 20, 24, 32, 48 px).
- **DOKIMOS-ICON-001.3:** Each finding SHALL report file, one-indexed line, rule and severity, and the audit SHALL emit a machine-readable report (`dokimos.icon-audit/1`) whose exit code carries the verdict.
- **DOKIMOS-ICON-001.4:** The audit SHALL read local files only: no remote fetch, no execution of the audited page and no change to application state. It SHALL NOT register icon runtime behaviour.
- **DOKIMOS-ICON-001.5:** The audit SHALL state that dynamic JSX/templates, custom-element runtime state and the browser accessibility tree are outside its evidence and require a real-browser (Playwright) check. A value it cannot prove statically SHALL be a warning, never a pass.

## Acceptance criteria

- Positive and adversarial tests cover every rule (`tests/Dokimos.Core.Tests/IconAuditTests.fs`, `tests/Dokimos.Cli.Tests/IconsCliTests.fs`).
- Repository CI runs the audit only when the repository variable `DOKIMOS_ICON_AUDIT` is `true`.
