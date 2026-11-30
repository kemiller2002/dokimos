namespace Dokimos.Core.Tests

open Xunit
open Dokimos.Core

/// DOK-OPS-030: conformance to Conditor's Claude Code defaults v1.
module ClaudeDefaultsTests =
    let private denyJson (denies: string list) =
        denies |> List.map (fun d -> $"\"{d}\"") |> String.concat ","

    let private settings model (denies: string list) =
        let modelPart = match model with Some m -> $"\"model\":\"{m}\"," | None -> ""
        $"{{{modelPart}\"permissions\":{{\"deny\":[{denyJson denies}]}}}}"

    let private conforming = settings (Some "sonnet") ClaudeDefaults.defaultDenies

    let private repo claudeMd settingsText =
        fun path ->
            match path with
            | ClaudeDefaults.ClaudeMdPath -> claudeMd
            | ClaudeDefaults.SettingsPath -> settingsText
            | _ -> None

    let private good = Some "Read and follow [`AGENTS.md`](AGENTS.md)."

    let private find name (checks: InstallationCheck list) = checks |> List.find (fun c -> c.Check = name)

    [<Fact>]
    let ``a repository carrying the v1 defaults conforms`` () =
        let checks = ClaudeDefaults.verify (repo good (Some conforming))
        Assert.All(checks, fun c -> Assert.True(c.Passed, c.Detail))
        Assert.Equal(5, checks.Length)

    [<Fact>]
    let ``local additions and a non-default model are accepted`` () =
        let denies = "Read(./secrets/**)" :: "Bash(rm -rf:*)" :: ClaudeDefaults.defaultDenies
        let checks = ClaudeDefaults.verify (repo good (Some(settings (Some "opus") denies)))
        Assert.All(checks, fun c -> Assert.True(c.Passed, c.Detail))
        Assert.Contains("informational", (find "claude-model" checks).Detail)

    [<Fact>]
    let ``missing CLAUDE.md is a finding`` () =
        let c = find "claude-md" (ClaudeDefaults.verify (repo None (Some conforming)))
        Assert.False c.Passed

    [<Fact>]
    let ``CLAUDE.md that does not reference AGENTS.md is a finding`` () =
        let c = find "claude-md" (ClaudeDefaults.verify (repo (Some "# Notes") (Some conforming)))
        Assert.False c.Passed

    [<Fact>]
    let ``missing settings file is a finding`` () =
        let checks = ClaudeDefaults.verify (repo good None)
        Assert.False (find "claude-settings" checks).Passed
        Assert.Equal(2, checks.Length)

    [<Theory>]
    [<InlineData("{ not json")>]
    [<InlineData("[]")>]
    [<InlineData("")>]
    let ``settings that do not parse as an object are a finding`` text =
        let checks = ClaudeDefaults.verify (repo good (Some text))
        Assert.False (find "claude-settings" checks).Passed
        Assert.Equal(2, checks.Length)

    [<Fact>]
    let ``each missing default deny is named and carries the boundary caveat`` () =
        for dropped in ClaudeDefaults.defaultDenies do
            let denies = ClaudeDefaults.defaultDenies |> List.filter ((<>) dropped)
            let c = find "claude-denies" (ClaudeDefaults.verify (repo good (Some(settings (Some "sonnet") denies))))
            Assert.False c.Passed
            Assert.Contains(dropped, c.Detail)
            Assert.Contains("not a security boundary", c.Detail)
            Assert.Contains("multi-repository cloud sessions", c.Detail)

    [<Fact>]
    let ``a settings file with no deny list fails the deny check`` () =
        let c = find "claude-denies" (ClaudeDefaults.verify (repo good (Some "{\"model\":\"sonnet\"}")))
        Assert.False c.Passed

    [<Fact>]
    let ``a malformed deny list fails the deny check`` () =
        let text = "{\"model\":\"sonnet\",\"permissions\":{\"deny\":\"Read(./.env)\"}}"
        let c = find "claude-denies" (ClaudeDefaults.verify (repo good (Some text)))
        Assert.False c.Passed

    [<Fact>]
    let ``missing model fails and a default model passes`` () =
        let none = ClaudeDefaults.verify (repo good (Some(settings None ClaudeDefaults.defaultDenies)))
        Assert.False (find "claude-model" none).Passed
        Assert.True (find "claude-model" (ClaudeDefaults.verify (repo good (Some conforming)))).Passed

    [<Theory>]
    [<InlineData("Read(./**/*.csv)")>]
    [<InlineData("Read(./**/*.jsonl)")>]
    [<InlineData("Read(./**/*.lock)")>]
    [<InlineData("Read(./package-lock.json)")>]
    [<InlineData("Read(./**/*.log)")>]
    [<InlineData("Read(./requirements/**)")>]
    [<InlineData("Read(./**/requirements*)")>]
    [<InlineData("Read(./**)")>]
    [<InlineData("Read")>]
    let ``a deny that blocks evidence paths is a finding`` rule =
        let denies = ClaudeDefaults.defaultDenies @ [ rule ]
        let checks = ClaudeDefaults.verify (repo good (Some(settings (Some "sonnet") denies)))
        let c = find "claude-evidence-readable" checks
        Assert.False c.Passed
        Assert.Contains(rule, c.Detail)
        Assert.Contains("not a security boundary", c.Detail)
        Assert.True (find "claude-denies" checks).Passed

    [<Fact>]
    let ``the default denies block no evidence path`` () =
        Assert.Empty(ClaudeDefaults.blockingDenies ClaudeDefaults.defaultDenies)

    [<Fact>]
    let ``denies for other tools are not read denies`` () =
        Assert.Empty(ClaudeDefaults.blockingDenies [ "Bash(cat *.csv)"; "Edit(./**/*.csv)" ])
