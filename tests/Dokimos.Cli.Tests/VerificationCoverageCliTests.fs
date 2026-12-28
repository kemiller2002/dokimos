module Dokimos.Cli.Tests.VerificationCoverageCliTests

open System.IO
open System.Text.Json
open Xunit
open Dokimos.Cli.Tests.Support

// Completion-gate negative control: results recorded at one commit must not
// verify a tree checked out at another, even when the caller omits
// --candidate and the results manifest names its own candidate.

let private git (repo: string) (args: string list) =
    let info = System.Diagnostics.ProcessStartInfo("git", RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false)
    "-C" :: repo :: args |> List.iter info.ArgumentList.Add
    use proc =
        match System.Diagnostics.Process.Start info with
        | null -> failwith "git did not start"
        | p -> p
    let out = proc.StandardOutput.ReadToEnd()
    proc.WaitForExit()
    if proc.ExitCode <> 0 then failwithf "git %A failed: %s" args (proc.StandardError.ReadToEnd())
    out.Trim()

let private tests (expected: int) =
    String.concat "\n"
        [ "module Tests"
          "open Xunit"
          "let add a b = a + b"
          "[<Fact>]"
          $"let ``adds`` () = Assert.Equal({expected}, add 2 2)"
          "" ]

let private obligations =
    """{ "schema": "dokimos.verification-obligations/1", "planId": "negative-control",
  "obligations": [ { "id": "O1", "requirement": "REQ-1", "criterion": "adds" } ],
  "tests": [ { "id": "dotnet:Tests.adds", "suite": "unit", "obligations": [ "O1" ] } ],
  "suites": [ { "id": "unit", "runner": "dotnet-test", "command": "dotnet test", "paths": [ "t" ] } ] }"""

let private passingTrx =
    """<?xml version="1.0" encoding="utf-8"?>
<TestRun id="00000000-0000-0000-0000-000000000000" name="run" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>
    <UnitTestResult executionId="e1" testId="t1" testName="adds" outcome="Passed" />
  </Results>
  <TestDefinitions>
    <UnitTest name="adds" id="t1"><TestMethod className="Tests" name="adds" /></UnitTest>
  </TestDefinitions>
</TestRun>"""

/// A repository whose first commit passes the bound test; the TRX and the
/// results manifest name that commit.
let private repository () =
    let repo = tempDirectory ()
    git repo [ "init"; "-q"; "-b"; "main" ] |> ignore
    git repo [ "config"; "user.email"; "verifier@example.invalid" ] |> ignore
    git repo [ "config"; "user.name"; "verifier" ] |> ignore
    write repo "t/Sample.fsproj" """<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><Compile Include="Tests.fs" /></ItemGroup></Project>""" |> ignore
    write repo "t/Tests.fs" (tests 4) |> ignore
    git repo [ "add"; "." ] |> ignore
    git repo [ "commit"; "-q"; "-m"; "passing" ] |> ignore
    let first = git repo [ "rev-parse"; "HEAD" ]
    let evidence = tempDirectory ()
    let trx = write evidence "passing.trx" passingTrx
    let manifest =
        write evidence "results.json" (
            JsonSerializer.Serialize
                {| schema = "dokimos.verification-results/1"
                   candidate = first
                   runs = [ {| suite = "unit"; format = "trx"; path = trx; sourceSha = first |} ] |})
    let plan = write evidence "obligations.json" obligations
    repo, first, plan, manifest

let private coverage repo plan manifest =
    execute [ "verification"; "coverage"; "--obligations"; plan; "--root"; repo; "--results"; manifest; "--require-verified"; "true" ]

[<Fact>]
let ``coverage without --candidate verifies results recorded at the tree's own commit`` () =
    let repo, first, plan, manifest = repository ()
    let result = coverage repo plan manifest
    Assert.Equal(0, result.ExitCode)
    use document = JsonDocument.Parse result.Stdout
    Assert.Equal(first, document.RootElement.GetProperty("candidate").Text)
    Assert.True(document.RootElement.GetProperty("verified").GetBoolean())

[<Fact>]
let ``coverage without --candidate does not verify a tree at another commit with the manifest's own candidate`` () =
    let repo, first, plan, manifest = repository ()
    // The code changes after the results were recorded; the bound test now fails.
    write repo "t/Tests.fs" (tests 5) |> ignore
    git repo [ "commit"; "-q"; "-am"; "regression" ] |> ignore
    let head = git repo [ "rev-parse"; "HEAD" ]
    let result = coverage repo plan manifest
    Assert.Equal(4, result.ExitCode)
    use document = JsonDocument.Parse result.Stdout
    Assert.Equal(head, document.RootElement.GetProperty("candidate").Text)
    Assert.False(document.RootElement.GetProperty("verified").GetBoolean())
    let rejected = document.RootElement.GetProperty("rejectedRuns")
    Assert.Equal(1, rejected.GetArrayLength())
    Assert.Equal(first, rejected[0].GetProperty("sourceSha").Text)

// A tree with tracked changes is not the commit the results were recorded at.

let private json (text: string) = JsonDocument.Parse(text).RootElement

[<Theory>]
[<InlineData(false)>]
[<InlineData(true)>]
let ``coverage does not verify a tree with tracked changes`` (explicitCandidate: bool) =
    let repo, first, plan, manifest = repository ()
    write repo "t/Tests.fs" (tests 5) |> ignore
    let matrix = Path.Combine(tempDirectory (), "matrix.json")
    let candidate = if explicitCandidate then [ "--candidate"; first ] else []
    let result =
        execute (
            [ "verification"; "coverage"; "--obligations"; plan; "--root"; repo; "--results"; manifest; "--require-verified"; "true"
              "--praxis-matrix"; matrix; "--work-item"; "W1" ] @ candidate)
    Assert.Equal(4, result.ExitCode)
    let report = json result.Stdout
    Assert.False(report.GetProperty("verified").GetBoolean())
    let reason = report.GetProperty("rejectedRuns").[0].GetProperty("reason").Text
    Assert.Contains("tracked changes", reason)
    Assert.Contains("t/Tests.fs", reason)
    Assert.Contains("tracked changes", report.GetProperty("obligations").[0].GetProperty("reasons").[0].Text)
    Assert.Equal("not-met", (json (File.ReadAllText matrix)).GetProperty("rows").[0].GetProperty("status").Text)

[<Fact>]
let ``coverage still verifies a tree with only untracked files`` () =
    let repo, _, plan, manifest = repository ()
    write repo "notes.txt" "not part of the commit" |> ignore
    Assert.Equal(0, (coverage repo plan manifest).ExitCode)

[<Fact>]
let ``coverage still verifies a root outside Git`` () =
    let repo, _, plan, manifest = repository ()
    let copy = tempDirectory ()
    for name in [ "t/Sample.fsproj"; "t/Tests.fs" ] do
        write copy name (File.ReadAllText(Path.Combine(repo, name))) |> ignore
    Assert.Equal(0, (coverage copy plan manifest).ExitCode)

[<Fact>]
let ``coverage does not take a repository Git cannot read for a root outside Git`` () =
    let repo, _, plan, manifest = repository ()
    let copy = tempDirectory ()
    for name in [ "t/Sample.fsproj"; "t/Tests.fs" ] do
        write copy name (File.ReadAllText(Path.Combine(repo, name))) |> ignore
    write copy ".git" "gitdir: /nonexistent/repository" |> ignore
    Assert.Equal(3, (coverage copy plan manifest).ExitCode)
    Assert.Equal(3, (coverage (Path.Combine(copy, "t")) plan manifest).ExitCode)

// The gate refuses arguments it cannot apply, before it writes anything.

/// Two requirements: REQ-1's test passed; REQ-2's test was never written.
let private twoRequirements =
    """{ "schema": "dokimos.verification-obligations/1", "planId": "two",
  "obligations": [ { "id": "O1", "requirement": "REQ-1", "criterion": "adds" }, { "id": "O2", "requirement": "REQ-2", "criterion": "subtracts" } ],
  "tests": [ { "id": "dotnet:Tests.adds", "suite": "unit", "obligations": [ "O1" ] }, { "id": "dotnet:Tests.subtracts", "suite": "unit", "obligations": [ "O2" ] } ],
  "suites": [ { "id": "unit", "runner": "dotnet-test", "command": "dotnet test", "paths": [ "t" ] } ] }"""

/// Runs the gate over `plan` with `extra`; returns the result and whether the report or the matrix was written.
let private gate plan (extra: string list) =
    let repo, _, _, manifest = repository ()
    let evidence = tempDirectory ()
    let out, matrix = Path.Combine(evidence, "coverage.json"), Path.Combine(evidence, "matrix.json")
    let result =
        execute (
            [ "verification"; "coverage"; "--obligations"; write evidence "plan.json" plan; "--root"; repo; "--results"; manifest
              "--out"; out; "--praxis-matrix"; matrix; "--work-item"; "W1" ] @ extra)
    result, (File.Exists out || File.Exists matrix)

[<Fact>]
let ``a scope name with a space after the comma is still gated`` () =
    let result, _ = gate twoRequirements [ "--require-verified"; "true"; "--scope"; "REQ-1, REQ-2" ]
    Assert.Equal(4, result.ExitCode)
    Assert.Equal(2, (json result.Stdout).GetProperty("obligations").GetArrayLength())

[<Theory>]
[<InlineData("--scope", "REQ-01", "REQ-01")>]
[<InlineData("--scope", "REQ-1,REQ-9", "REQ-9")>]
[<InlineData("--scope", "", "--scope")>]
[<InlineData("--scope", " , ", "--scope")>]
[<InlineData("--require-verified", "True", "--require-verified")>]
[<InlineData("--require-verified", "yes", "--require-verified")>]
let ``coverage refuses a scope or gate value it cannot apply`` (option: string, value: string, named: string) =
    let result, written = gate twoRequirements [ option; value ]
    Assert.Equal(2, result.ExitCode)
    Assert.Contains(named, result.Stderr)
    Assert.False(written, "nothing may be written for a refused invocation")

[<Fact>]
let ``the gate refuses a plan without obligations`` () =
    let empty = """{ "schema": "dokimos.verification-obligations/1", "planId": "empty", "obligations": [], "tests": [], "suites": [] }"""
    let result, written = gate empty [ "--require-verified"; "true" ]
    Assert.Equal(3, result.ExitCode)
    Assert.Contains("obligations-empty", result.Stderr)
    Assert.False(written, "nothing may be written for a refused invocation")
    Assert.Equal(0, (gate empty [ "--require-verified"; "false" ] |> fst).ExitCode)
