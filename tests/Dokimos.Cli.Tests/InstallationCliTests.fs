namespace Dokimos.Cli.Tests

open System.IO
open Xunit

/// DOK-OPS-011: Conditor lifecycle operations (init, verify, doctor).
module InstallationCliTests =
    let pinned root =
        [ "init"; "--root"; root; "--version"; "0.1.0"; "--action-ref"; String.replicate 40 "a"; "--source"; "src" ]

    [<Fact>]
    let ``init is idempotent and never overwrites existing files`` () =
        let root = Support.tempDirectory ()
        let first = Support.run (pinned root)
        Assert.Equal(0, first.ExitCode)
        Assert.Contains("\"created\"", first.Stdout.Value)
        let second = Support.run (pinned root)
        Assert.DoesNotContain("\"created\"", second.Stdout.Value)
        File.WriteAllText(Path.Combine(root, ".dokimos/policy.json"), """{"schemaVersion":"1.1.0","baseline":"custom"}""")
        let third = Support.run (pinned root)
        Assert.Contains("preserved-existing", third.Stdout.Value)
        Assert.Contains("custom", File.ReadAllText(Path.Combine(root, ".dokimos/policy.json")))

    [<Fact>]
    let ``verify passes on a fresh installation and the default policy is valid`` () =
        let root = Support.tempDirectory ()
        Support.run (pinned root) |> ignore
        let verify = Support.run [ "verify"; "--root"; root ]
        Assert.Equal(0, verify.ExitCode)
        Support.assertSchemaValid "dokimos-policy.schema.json" (File.ReadAllText(Path.Combine(root, ".dokimos/policy.json")))

    [<Fact>]
    let ``doctor reports an unpinned workflow with remediation and exit 3`` () =
        let root = Support.tempDirectory ()
        Support.run (pinned root) |> ignore
        let workflow = Path.Combine(root, ".github/workflows/dokimos.yml")
        File.WriteAllText(workflow, File.ReadAllText(workflow).Replace(String.replicate 40 "a", "main"))
        let doctor = Support.run [ "doctor"; "--root"; root ]
        Assert.Equal(3, doctor.ExitCode)
        Assert.Contains("Pin `uses:` to a full commit SHA", doctor.Stdout.Value)

    [<Fact>]
    let ``init refuses floating versions and branch refs`` () =
        let root = Support.tempDirectory ()
        let floating = Support.run [ "init"; "--root"; root; "--version"; "latest"; "--action-ref"; "main" ]
        Assert.Equal(2, floating.ExitCode)
        Assert.Contains("exact release version", floating.Stderr.Value)
        Assert.False(File.Exists(Path.Combine(root, ".dokimos/policy.json")))


    [<Fact>]
    let ``status is read-only and reports a healthy installation`` () =
        let root = Support.tempDirectory ()
        Support.run (pinned root) |> ignore
        let status = Support.run [ "status"; "--root"; root ]
        Assert.Equal(0, status.ExitCode)
        Assert.Contains("\"Command\": \"status\"", status.Stdout.Value)
        Assert.Contains("\"Healthy\": true", status.Stdout.Value)

    [<Fact>]
    let ``upgrade changes only Dokimos-owned files and preserves policy`` () =
        let root = Support.tempDirectory ()
        Support.run (pinned root) |> ignore
        let policy = Path.Combine(root, ".dokimos/policy.json")
        let custom = """{"schemaVersion":"1.1.0","baseline":"custom","requiredEvidence":[],"ratchets":[],"thresholds":[],"observedNotRatcheted":[],"unavailableBehavior":"not-evaluated","suppressions":[]}"""
        File.WriteAllText(policy, custom)

        let nextRef = String.replicate 40 "b"
        let first = Support.run [ "upgrade"; "--root"; root; "--version"; "0.2.0"; "--action-ref"; nextRef; "--source"; "src" ]
        Assert.Equal(0, first.ExitCode)
        Assert.Equal(custom, File.ReadAllText(policy))
        let workflow = File.ReadAllText(Path.Combine(root, ".github/workflows/dokimos.yml"))
        Assert.Contains("version: 0.2.0", workflow)
        Assert.Contains(nextRef, workflow)
        let record = File.ReadAllText(Path.Combine(root, ".dokimos/installation.json"))
        Assert.Contains("\"ConfigurationVersion\": 2", record)
        Assert.Contains("\"SchemaVersion\": \"1.1.0\"", record)

        let second = Support.run [ "upgrade"; "--root"; root; "--version"; "0.2.0"; "--action-ref"; nextRef; "--source"; "src" ]
        Assert.Equal(0, second.ExitCode)
        Assert.Contains("\"unchanged\"", second.Stdout.Value)
        Assert.Contains("\"preserved-user-owned\"", second.Stdout.Value)

    [<Fact>]
    let ``upgrade refuses a workflow outside Dokimos ownership`` () =
        let root = Support.tempDirectory ()
        Support.run (pinned root) |> ignore
        File.WriteAllText(Path.Combine(root, ".github/workflows/dokimos.yml"), "name: user-owned\n")
        let result = Support.run [ "upgrade"; "--root"; root; "--version"; "0.2.0"; "--action-ref"; String.replicate 40 "b" ]
        Assert.Equal(3, result.ExitCode)
        Assert.Contains("installation-ownership-conflict", result.Stderr.Value)

/// Conditor portfolio CI policy (CIP-001, CIP-002, CIP-005) for the managed
/// workflow that every Dokimos adopter inherits from `dokimos init`.
module ManagedWorkflowCiPolicyTests =
    let private workflowPath root = Path.Combine(root, ".github/workflows/dokimos.yml")

    let private lines (text: string) = text.Replace("\r\n", "\n").Split('\n') |> List.ofArray

    let private indentOf (line: string) = line.Length - line.TrimStart(' ').Length

    let private isContent (line: string) =
        let trimmed = line.Trim()
        trimmed <> "" && not (trimmed.StartsWith "#")

    /// The lines nested under a top-level key, e.g. "concurrency:" or "jobs:".
    let private topLevelBlock key text =
        lines text
        |> List.skipWhile (fun line -> line <> key + ":")
        |> function
            | [] -> None
            | _ :: body -> Some(body |> List.takeWhile (fun line -> not (isContent line) || indentOf line > 0))

    /// Each job under `jobs:` with the lines of its body.
    let private jobs text =
        let body = topLevelBlock "jobs" text |> Option.defaultValue [] |> List.filter isContent
        let jobIndent = body |> List.map indentOf |> List.fold min System.Int32.MaxValue
        body
        |> List.fold
            (fun acc line ->
                match acc with
                | _ when indentOf line = jobIndent -> (line.Trim().TrimEnd(':'), []) :: acc
                | (name, current) :: rest -> (name, line :: current) :: rest
                | [] -> acc)
            []
        |> List.rev
        |> List.map (fun (name, body) -> name, List.rev body)

    let private generated (args: string list) =
        let root = Support.tempDirectory ()
        let result = Support.run (InstallationCliTests.pinned root @ args)
        Assert.Equal(0, result.ExitCode)
        File.ReadAllText(workflowPath root)

    [<Fact>]
    let ``generated workflow has a workflow-level concurrency group per ref and never per commit`` () =
        let workflow = generated []
        let concurrency = topLevelBlock "concurrency" workflow
        Assert.True(concurrency.IsSome, "the workflow must declare a top-level concurrency block (CIP-002)")
        let group =
            concurrency.Value |> List.map _.Trim() |> List.tryFind (fun line -> line.StartsWith "group:")
        Assert.Equal(Some "group: ${{ github.workflow }}-${{ github.event_name }}-${{ github.ref }}", group)
        Assert.DoesNotContain("github.sha", String.concat "\n" concurrency.Value)
        Assert.DoesNotContain("github.run_id", String.concat "\n" concurrency.Value)

    [<Fact>]
    let ``generated workflow cancels superseded runs except on the default branch`` () =
        let cancel workflow =
            topLevelBlock "concurrency" workflow
            |> Option.defaultValue []
            |> List.map _.Trim()
            |> List.tryFind (fun line -> line.StartsWith "cancel-in-progress:")
        Assert.Equal(Some "cancel-in-progress: ${{ github.ref != 'refs/heads/main' }}", cancel (generated []))
        Assert.Equal(
            Some "cancel-in-progress: ${{ github.ref != 'refs/heads/trunk' }}",
            cancel (generated [ "--default-branch"; "trunk" ]))

    [<Fact>]
    let ``generated workflow sets a timeout on every job`` () =
        let all = jobs (generated [])
        Assert.NotEmpty all
        Assert.Contains("quality", all |> List.map fst)
        for name, body in all do
            let timeout =
                body
                |> List.map _.Trim()
                |> List.tryPick (fun line ->
                    match line.Split(':', 2) with
                    | [| "timeout-minutes"; value |] ->
                        match System.Int32.TryParse(value.Trim()) with
                        | true, minutes -> Some minutes
                        | _ -> None
                    | _ -> None)
            Assert.True(timeout.IsSome, $"job `{name}` has no numeric timeout-minutes (CIP-005)")
            Assert.InRange(timeout.Value, 1, 360)

    [<Fact>]
    let ``baseline acceptance by workflow_dispatch on the default branch is preserved`` () =
        let workflow = generated []
        Assert.Contains("  workflow_dispatch:", workflow)
        Assert.Contains("      accept-baseline:", workflow)
        Assert.Contains("persist: ${{ (github.event_name == 'workflow_dispatch' && github.ref == 'refs/heads/main') && 'true' || 'auto' }}", workflow)
        Assert.Contains("accept-baseline: ${{ inputs.accept-baseline == true && 'true' || 'false' }}", workflow)

    [<Fact>]
    let ``upgrade replaces a managed workflow from an earlier template with the CI-policy template`` () =
        let root = Support.tempDirectory ()
        Support.run (InstallationCliTests.pinned root) |> ignore
        let current = File.ReadAllText(workflowPath root)
        // The pre-0.13.0 template: no workflow-level concurrency and no job timeout.
        let earlier =
            lines current
            |> List.filter (fun line ->
                not (line.StartsWith "concurrency:" || line.StartsWith "  group:" || line.StartsWith "  cancel-in-progress:"
                     || line.Trim().StartsWith "timeout-minutes:"))
            |> String.concat "\n"
        File.WriteAllText(workflowPath root, earlier)
        Assert.True((topLevelBlock "concurrency" earlier).IsNone)

        let upgrade = Support.run [ "upgrade"; "--root"; root; "--version"; "0.1.0"; "--action-ref"; String.replicate 40 "a"; "--source"; "src" ]
        Assert.Equal(0, upgrade.ExitCode)
        Assert.Contains("\"updated\"", upgrade.Stdout.Value)
        Assert.Equal(current, File.ReadAllText(workflowPath root))

    [<Fact>]
    let ``generated workflow tells the gate how the test step ended`` () =
        let body = lines (generated []) |> List.map _.Trim()
        Assert.Contains("id: test", body)
        Assert.Contains("test-outcome: ${{ steps.test.outcome }}", body)

    [<Fact>]
    let ``the default policy does not pass a crashed test run`` () =
        let root = Support.tempDirectory ()
        Support.run (InstallationCliTests.pinned root) |> ignore
        let source = Support.write root "src/A.fs" "module A\n"
        let crashed = Support.write root "crashed.trx" ((Support.trx 0 0 0).Replace("Completed", "Failed"))
        let log = Support.write root "build.log" (Support.buildLog 0 0)
        let snapshot =
            Support.run [ "snapshot"; Path.Combine(root, "src"); "--repository"; "o/r"; "--revision"; "r"; "--build-log"; log; "--test-results"; crashed ]
        let current = Support.write root "current.json" snapshot.Stdout.Value
        let result = Support.run [ "evaluate"; "--baseline"; current; "--current"; current; "--policy"; Path.Combine(root, ".dokimos/policy.json") ]
        Assert.True(File.Exists source)
        Assert.Equal(3, result.ExitCode)
