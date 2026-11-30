namespace Dokimos.Cli.Tests

open System.IO
open System.Text.Json
open Xunit

/// Contract tests for `dokimos icons audit` (dokimos issue #25): opt-in,
/// local-only, machine-readable, with an exit code that carries the verdict.
module IconsCliTests =
    let expectEqual (expected: 'a list, actual: 'a list) =
        Assert.True((expected = actual), sprintf "expected %A but got %A" expected actual)

    let registry =
        """{"schemaVersion":1,"formaVersion":"1.0.1","grid":24,"icons":[{"name":"add"},{"name":"close"},{"name":"search"}]}"""

    let site (pages: (string * string) list) =
        let root = Support.tempDirectory ()
        Support.write root "registry.json" registry |> ignore
        pages |> List.iter (fun (name, html) -> Support.write root (Path.Combine("site", name)) html |> ignore)
        root

    let audit root extra =
        Support.run (
            [ "icons"; "audit"; "--root"; Path.Combine(root, "site"); "--registry"; Path.Combine(root, "registry.json"); "--forma-version"; "1.0.1" ]
            @ extra
        )

    let report (output: Dokimos.Cli.Output) = JsonDocument.Parse(output.Stdout.Value).RootElement

    [<Fact>]
    let ``a clean site passes with exit 0 and a schema-valid report`` () =
        let root = site [ "index.html", """<button aria-label="Close"><span data-forma-icon="close"></span></button>""" ]
        let output = audit root []
        Assert.Equal(0, output.ExitCode)
        Support.assertSchemaValid "dokimos-icon-audit.schema.json" output.Stdout.Value
        Assert.Equal("pass", (report output).GetProperty("Verdict").Text)
        Assert.Equal("1.0.1", (report output).GetProperty("FormaVersion").Text)

    [<Fact>]
    let ``findings carry file line and rule and fail with exit 4`` () =
        let root =
            site
                [ "a/page.html", "<p></p>\n<span data-forma-icon=\"nope\"></span>"
                  "b.html", "<button><span data-forma-icon=\"add\"></span></button>"
                  "notes.txt", "<span data-forma-icon=\"ignored\"></span>" ]
        let output = audit root []
        Assert.Equal(4, output.ExitCode)
        Support.assertSchemaValid "dokimos-icon-audit.schema.json" output.Stdout.Value
        let findings = (report output).GetProperty("Findings").EnumerateArray() |> Seq.map (fun f -> f.GetProperty("File").Text, f.GetProperty("Line").GetInt32(), f.GetProperty("Rule").Text) |> List.ofSeq
        expectEqual([ "a/page.html", 2, "icon-unknown"; "b.html", 1, "icon-control-name" ], findings)
        Assert.Equal<string list>([ "a/page.html"; "b.html" ], (report output).GetProperty("FilesScanned").EnumerateArray() |> Seq.map _.Text |> List.ofSeq)

    [<Fact>]
    let ``warnings pass unless fail-on-warning is requested`` () =
        let root = site [ "index.html", """<span data-forma-icon="{dynamic}"></span>""" ]
        Assert.Equal(0, (audit root []).ExitCode)
        Assert.Equal(4, (audit root [ "--fail-on-warning" ]).ExitCode)

    [<Fact>]
    let ``a registry from another release is refused as unavailable evidence`` () =
        let root = site [ "index.html", "<p></p>" ]
        let output = Support.run [ "icons"; "audit"; "--root"; Path.Combine(root, "site"); "--registry"; Path.Combine(root, "registry.json"); "--forma-version"; "0.6.0" ]
        Assert.Equal(3, output.ExitCode)
        Assert.Contains("icon-registry-invalid", output.Stderr.Value)

    [<Fact>]
    let ``missing inputs are unavailable and missing options are invalid`` () =
        let root = site [ "index.html", "<p></p>" ]
        Assert.Equal(3, (Support.run [ "icons"; "audit"; "--root"; Path.Combine(root, "nope"); "--registry"; Path.Combine(root, "registry.json"); "--forma-version"; "1.0.1" ]).ExitCode)
        Assert.Equal(2, (Support.run [ "icons"; "audit"; "--root"; root ]).ExitCode)
        Assert.Equal(2, (Support.run [ "icons"; "audit"; "--bogus"; "x" ]).ExitCode)
        Assert.Equal(2, (Support.run [ "icons"; "unknown" ]).ExitCode)
        Assert.Equal(3, (audit root [ "--deprecated"; Path.Combine(root, "absent.json") ]).ExitCode)

    [<Fact>]
    let ``a deprecation policy is applied`` () =
        let root = site [ "index.html", """<span data-forma-icon="plus"></span>""" ]
        let policy = Support.write root "policy.json" """{"deprecated":{"plus":"add"}}"""
        let output = audit root [ "--deprecated"; policy ]
        Assert.Equal(4, output.ExitCode)
        Assert.Contains("icon-deprecated", output.Stdout.Value)
        Assert.Contains("use 'add'", output.Stdout.Value)

    [<Fact>]
    let ``dependency and VCS directories and symbolic links are skipped, and one file may be audited`` () =
        let root = site [ "index.html", "<p></p>"; "node_modules/x.html", """<i data-forma-icon="bad"></i>""" ]
        Support.write root "site/.git/y.html" """<i data-forma-icon="bad"></i>""" |> ignore
        Assert.Equal(0, (audit root []).ExitCode)
        let single = Support.write root "single.html" """<i data-forma-icon="bad"></i>"""
        let output = Support.run [ "icons"; "audit"; "--root"; single; "--registry"; Path.Combine(root, "registry.json"); "--forma-version"; "1.0.1"; "--text" ]
        Assert.Equal(4, output.ExitCode)
        Assert.StartsWith("single.html:1 [error] icon-unknown", output.Stdout.Value)

    [<Fact>]
    let ``the audit reads only and never modifies the audited tree`` () =
        let root = site [ "index.html", """<i data-forma-icon="bad"></i>""" ]
        let snapshot () = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories) |> Seq.sort |> Seq.map (fun f -> f, File.ReadAllText f, File.GetLastWriteTimeUtc f) |> List.ofSeq
        let before = snapshot ()
        audit root [] |> ignore
        expectEqual(before, snapshot ())

    [<Fact>]
    let ``the process exit code is the verdict`` () =
        let root = site [ "index.html", """<i data-forma-icon="bad"></i>""" ]
        let result =
            Support.execute [ "icons"; "audit"; "--root"; Path.Combine(root, "site"); "--registry"; Path.Combine(root, "registry.json"); "--forma-version"; "1.0.1" ]
        Assert.Equal(4, result.ExitCode)
        Assert.Contains("\"Rule\": \"icon-unknown\"", result.Stdout)

    [<Fact>]
    let ``symbolic links are never followed`` () =
        let root = site [ "index.html", "<p></p>" ]
        let outside = Support.tempDirectory ()
        Support.write outside "evil.html" """<i data-forma-icon="bad"></i>""" |> ignore
        try
            Directory.CreateSymbolicLink(Path.Combine(root, "site", "linked"), outside) |> ignore
            File.CreateSymbolicLink(Path.Combine(root, "site", "evil-link.html"), Path.Combine(outside, "evil.html")) |> ignore
            Assert.Equal(0, (audit root []).ExitCode)
        with :? System.IO.IOException | :? System.UnauthorizedAccessException -> ()
