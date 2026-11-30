# Forma icon usage audit (`dokimos icons audit`)

Tracking: [Dokimos #25](https://github.com/kemiller2002/dokimos/issues/25); requirement `RQ-DOKIMOS-ICON-001`.

An opt-in, read-only, deterministic audit of **static or generated HTML** against an **explicitly pinned Forma icon registry**. It never fetches anything, never executes a page and never changes application state. It does not register icon runtime behaviour.

```sh
dokimos icons audit --root site-dist \
  --registry node_modules/@echelon-foundry/design-system/dist/icons/registry.json \
  --forma-version 1.0.1 [--deprecated icon-policy.json] [--fail-on-warning] [--text]
```

## Pinning

Dokimos already pins Forma as the npm devDependency `@echelon-foundry/design-system` (a release tarball in `package.json`). Forma publishes `icons/registry.json` in that package and release (`dist/icons/registry.json`, `schemaVersion` 1, stamped with `formaVersion`). The audit reads that file locally. `--forma-version` is required and must equal the registry's `formaVersion`; a registry from another release, an unversioned registry, a duplicate or malformed icon list is refused with exit 3 rather than audited. The report records the registry's SHA-256.

## Output and exit codes

stdout is one JSON document (`dokimos.icon-audit/1`, schema `schemas/dokimos-icon-audit.schema.json`): `FormaVersion`, `RegistrySha256`, `FilesScanned`, `Errors`, `Warnings`, `Verdict` and `Findings`, each with `File` (root-relative, `/` separators), `Line` (1-indexed), `Rule`, `Severity` and `Message`. Findings are ordered by file, line, rule. `--text` prints `file:line [severity] rule: message` instead.

Exit `0` pass (warnings alone pass unless `--fail-on-warning`), `4` any error finding, `3` unreadable or unpinned inputs, `2` invalid invocation.

## Rules

| Rule | Severity | Meaning |
|---|---|---|
| `icon-unknown` | error | A `data-forma-icon` value or `.../icons/<name>.svg` image path is not in the pinned registry (names are case-sensitive; an empty name is unknown). |
| `icon-deprecated` | error | The name is listed in the consumer's deprecation policy; the message names the replacement. |
| `icon-control-name` | error | A native `<button>` or `<a>` whose only content is an icon has no accessible name: no visible text, no non-empty `aria-label`, no `aria-labelledby` resolving to non-empty text, no image `alt`. `aria-hidden`/`hidden` content and comments do not count. |
| `icon-link-target` | error | An icon `<a>` has no `href`, so it is not a native link. |
| `icon-size` | error | `--forma-icon-size` in a `px` value outside 16, 20, 24, 32, 48, or `width`/`height` on an icon `<img>` outside those sizes or not square. |
| `icon-control-title-only` | warning | The control is named only by `title`. |
| `icon-dynamic` | warning | The icon name contains template syntax (`{}`, `$`, `<%`, `@`) and cannot be checked. |
| `icon-size-review` | warning | A size that cannot be proven (`calc()`, `%`, `vw`, `rem`/`em` not resolving to a reviewed size at 16px, etc.). `rem`/`em` values that resolve to a reviewed size, and a lone `var(--x)`, pass. |

The deprecation policy is a consumer file, never invented by Dokimos: `{ "deprecated": { "old-name": "current-name" } }`. Each replacement must exist in the pinned registry. Forma 1.0.1's registry carries no deprecation data, so without a policy this rule reports nothing.

`icons/<name>.svg` image references are all treated as Forma references, so application-owned icons should not live under an `icons/` path when auditing.

## Limits

This is static text analysis. Comments and `<script>` bodies are ignored. It cannot see:

- dynamic JSX/TSX/Vue expressions, templates or markup built at runtime (these are `icon-dynamic` warnings at best);
- custom-element runtime state, CSS-generated or cascaded sizes, or `role="button"` style non-native controls;
- the browser's computed accessibility tree.

Use Playwright (with native role and accessible-name locators, and axe) for those. Do not clear a finding by adding an arbitrary label; use an accurate name.

## CI (opt-in)

`.github/workflows/icon-audit.yml` runs only when the repository variable `DOKIMOS_ICON_AUDIT` is `true` (or on manual dispatch). It builds the site, installs the pinned Forma package and audits `dist/`.

## Superseded prototype

An earlier dependency-free Node prototype (`tools/icon-usage-audit.mjs`, `site/test/icon-usage.test.mjs`, `npm run icons:audit`) remains in the repository and is superseded by this F# command; removing it needs a maintainer decision.
