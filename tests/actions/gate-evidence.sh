#!/usr/bin/env bash
# Regression test for how actions/quality-gate/gate.sh treats evidence it cannot
# use. A run is compared with itself only when no baseline was ever accepted or
# the evidence branch does not exist; a damaged or unreachable store, and a
# failed test step that no result explains, exit 3.
set -euo pipefail

gate="$(cd "$(dirname "$0")/../.." && pwd)/actions/quality-gate/gate.sh"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
export GIT_CONFIG_GLOBAL=/dev/null GIT_AUTHOR_NAME=test GIT_AUTHOR_EMAIL=test@example.invalid \
  GIT_COMMITTER_NAME=test GIT_COMMITTER_EMAIL=test@example.invalid

git init -q --bare "$work/origin.git"
git init -q "$work/repo"
git -C "$work/repo" remote add origin "$work/origin.git"
git -C "$work/repo" commit -q --allow-empty -m init

# A stand-in for the CLI. BASELINE is the diagnostic code `store baseline`
# fails with (empty: it succeeds); FAILED_TESTS is the snapshot's tests.failed.
cat > "$work/fake-dokimos" <<'FAKE'
#!/usr/bin/env bash
case "$1 ${2:-}" in
  "version "*) echo '{"DokimosVersion": "0.0.0-test"}' ;;
  "capabilities "*) echo "{\"RequiredInputs\": [\"$HISTORY_INPUT\"]}" ;;
  "snapshot "*)
    printf '{\n  "SnapshotId": "current",\n  "Metrics": [\n    {\n      "MetricId": "tests.failed",\n      "MetricVersion": 1,\n      "Scope": "repository",\n      "State": "available",\n      "Value": %s\n    }\n  ]\n}\n' "$FAILED_TESTS" ;;
  "store baseline")
    [ -z "$BASELINE" ] || { printf '{\n  "Code": "%s"\n}\n' "$BASELINE" >&2; exit 3; }
    echo '{ "SnapshotId": "accepted" }' ;;
  "store put") mkdir -p "$4/snapshots"; echo '{}' > "$4/snapshots/a.json"; echo '{' > "$4/snapshots/b.json.0.tmp" ;;
  "evaluate "*) printf '{\n  "Disposition": "passed",\n  "Policy": {}\n}\n' ;;
esac
FAKE
chmod +x "$work/fake-dokimos"

# run [NAME=VALUE]...: one gate run in the repository.
run() {
  rm -rf "$work/artifacts" "$work/output"
  (cd "$work/repo" && env -i PATH="$PATH" HOME="$work" DOKIMOS="$work/fake-dokimos" BASELINE= FAILED_TESTS=0 HISTORY_INPUT= \
    GITHUB_OUTPUT="$work/output" GITHUB_REPOSITORY=owner/repo GITHUB_SHA="$(git rev-parse HEAD)" \
    DOKIMOS_POLICY=policy.json DOKIMOS_OUT="$work/artifacts" DOKIMOS_PERSIST=false RUNNER_TEMP="$work" \
    GIT_CONFIG_GLOBAL=/dev/null "$@" bash "$gate" > "$work/log" 2>&1) || true
}

fail() { echo "FAIL $1" >&2; cat "$work/output" "$work/log" >&2; exit 1; }

# expect EXIT_CODE BASELINE_SOURCE_PREFIX MESSAGE (prefix "-": no comparison was made)
expect() {
  grep -qx "exit-code=$1" "$work/output" || fail "$3"
  local source; source="$(cat "$work/artifacts/baseline-source.txt" 2>/dev/null || echo -)"
  [[ "$source" == "$2"* ]] || fail "$3 (baseline source: $source)"
  echo "PASS $3"
}

run BASELINE=baseline-not-accepted
expect 0 self "the first run, with no evidence branch, is compared with itself"

git -C "$work/repo" push -q origin HEAD:refs/heads/dokimos-evidence
run BASELINE=baseline-not-accepted
expect 0 self "a store that never accepted a baseline is compared with itself"

run
expect 0 evidence-store "an accepted baseline is used"

git -C "$work/repo" push -q origin "$(git -C "$work/repo" commit-tree 'HEAD^{tree}' -p HEAD -m later):refs/heads/dokimos-evidence"
run
git -C "$work/origin.git" update-ref refs/heads/dokimos-evidence "$(git -C "$work/repo" rev-parse HEAD)"
run
expect 0 evidence-store "an evidence branch restored to an earlier commit is used"

for code in store-invalid-evidence snapshot-not-found store-identity-mismatch; do
  run BASELINE="$code"
  expect 3 - "a store that reports $code is not compared with itself"
done

echo '{ "SnapshotId": "initial" }' > "$work/initial.json"
run BASELINE=store-invalid-evidence DOKIMOS_INITIAL_BASELINE="$work/initial.json"
expect 3 - "an initial baseline does not stand in for a damaged store"
run BASELINE=baseline-not-accepted DOKIMOS_INITIAL_BASELINE="$work/initial.json"
expect 0 initial-baseline "an initial baseline is used when none was accepted"

git -C "$work/repo" remote set-url origin "$work/unreachable.git"
run BASELINE=baseline-not-accepted
expect 3 - "an unreachable evidence branch is not taken for an absent one"
git -C "$work/repo" remote set-url origin "$work/origin.git"

run DOKIMOS_TEST_OUTCOME=failure
expect 3 - "a failed test step with no failed test reported is a failed collection"
run DOKIMOS_TEST_OUTCOME=failure FAILED_TESTS=2
expect 0 evidence-store "a failed test step with failed tests is judged by the policy"
run DOKIMOS_TEST_OUTCOME=success
expect 0 evidence-store "a passed test step is judged by the policy"

echo 'let a = 1' > "$work/repo/a.fs"
git -C "$work/repo" add . && git -C "$work/repo" commit -q -m source
run DOKIMOS_SOURCE=. HISTORY_INPUT="git log -z --numstat"
[ "$(tr -cd '\000' < "$work/artifacts/git-history.txt" | wc -c)" -gt 0 ] || fail "history is NUL-separated for a CLI that reads it"
echo "PASS history is NUL-separated for a CLI that reads it"
run DOKIMOS_SOURCE=. HISTORY_INPUT="git log --numstat"
[ "$(tr -cd '\000' < "$work/artifacts/git-history.txt" | wc -c)" -eq 0 ] || fail "history keeps its line format for an earlier CLI"
echo "PASS history keeps its line format for an earlier CLI"

run DOKIMOS_PERSIST=true
expect 0 evidence-store "evidence is persisted"
stored="$(git -C "$work/origin.git" ls-tree -r --name-only dokimos-evidence)"
grep -qx "snapshots/a.json" <<< "$stored" || fail "the snapshot is committed"
grep -q "tmp" <<< "$stored" && fail "temporary files are not committed"
echo "PASS temporary files are not committed"
