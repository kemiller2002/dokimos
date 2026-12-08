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
