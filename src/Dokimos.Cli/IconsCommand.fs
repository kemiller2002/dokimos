namespace Dokimos.Cli

open System
open System.IO
open Dokimos.Core

/// `dokimos icons audit`: opt-in, read-only audit of static HTML against a
/// pinned local Forma icon registry. File reads stay here; the audit itself is
/// `IconAudit` (pure). Nothing is fetched and no application state changes.
module IconsCommand =
    let private skipped = set [ ".git"; ".ros"; "node_modules"; "bin"; "obj"; ".conditor"; "coverage"; "test-results" ]

    let private isHtml (path: string) =
        path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase)

    let private isLink (info: FileSystemInfo) = not (isNull info.LinkTarget)

    /// HTML files under `root` (a directory or one file), without VCS and
    /// dependency directories or symbolic links, as root-relative '/' paths.
    let rec private walk (root: string) (directory: string) : string seq =
        seq {
            for file in Directory.EnumerateFiles directory do
                if isHtml file && not (isLink (FileInfo file)) then yield Path.GetRelativePath(root, file).Replace('\\', '/')
            for sub in Directory.EnumerateDirectories directory do
                let info = DirectoryInfo sub
                if not (skipped.Contains info.Name) && not (isLink info) then yield! walk root sub
        }

    let private htmlFiles (root: string) =
        if File.Exists root then [ Path.GetFileName(root.AsSpan()).ToString() ]
        else walk root root |> Seq.sortWith (fun a b -> String.CompareOrdinal(a, b)) |> List.ofSeq

    let private textReport (findings: IconFinding list) =
        if findings.IsEmpty then "PASS: no static Forma icon usage findings"
        else findings |> List.map (fun f -> $"{f.File}:{f.Line} [{f.Severity}] {f.Rule}: {f.Message}") |> String.concat "\n"

    let usage =
        "usage: dokimos icons audit --root DIR|FILE --registry icons/registry.json --forma-version X.Y.Z [--deprecated policy.json] [--fail-on-warning] [--text]"

    let audit (args: string list) =
        let text = List.contains "--text" args
        let strict = List.contains "--fail-on-warning" args
        let rest = args |> List.filter (fun a -> a <> "--text" && a <> "--fail-on-warning")
        match Arguments.parse rest |> Result.bind (Arguments.allowOnly [ "root"; "registry"; "forma-version"; "deprecated" ]) with
        | Error message -> Output.invalid "invalid-arguments" (message + "; " + usage)
        | Ok parsed ->
            match Arguments.required "root" parsed, Arguments.required "registry" parsed, Arguments.required "forma-version" parsed with
            | Error e, _, _
            | _, Error e, _
            | _, _, Error e -> Output.invalid "invalid-arguments" (e + "; " + usage)
            | Ok root, Ok registryPath, Ok version ->
                let deprecatedPath = Arguments.tryOne "deprecated" parsed
                let missing =
                    [ if not (File.Exists registryPath) then yield registryPath
                      if not (File.Exists root || Directory.Exists root) then yield root
                      match deprecatedPath with
                      | Some p when not (File.Exists p) -> yield p
                      | _ -> () ]
                if not missing.IsEmpty then Output.unavailable "icon-audit-input-not-found" (String.concat ", " missing)
                else
                    let registryText = File.ReadAllText registryPath
                    match IconAudit.loadRegistry version registryText (deprecatedPath |> Option.map File.ReadAllText) with
                    | Error problems -> Output.unavailable "icon-registry-invalid" (String.concat "; " problems)
                    | Ok registry ->
                        let directory =
                            if File.Exists root then
                                (match Path.GetDirectoryName((Path.GetFullPath root).AsSpan()).ToString() with
                                 | "" -> "."
                                 | name -> name)
                            else
                                root
                        let files =
                            htmlFiles root
                            |> List.map (fun relative -> relative, File.ReadAllText(Path.Combine(directory, relative)))
                        let findings = IconAudit.auditFiles registry files
                        let errors = IconAudit.errors findings
                        let warnings = IconAudit.warnings findings
                        let exitCode =
                            if not errors.IsEmpty || (strict && not warnings.IsEmpty) then ExitCodes.PolicyFailure else ExitCodes.Continue
                        let report =
                            {| Contract = IconAudit.Contract
                               FormaVersion = registry.FormaVersion
                               RegistrySha256 = "sha256:" + Contracts.sha256 registryText
                               IconCount = registry.Names.Count
                               FilesScanned = files |> List.map fst
                               Errors = errors.Length
                               Warnings = warnings.Length
                               Verdict = (if exitCode = ExitCodes.Continue then "pass" else "fail")
                               Findings = findings
                               Limitations = IconAudit.limitations |}
                        Output.dataWithCode exitCode (if text then textReport findings else Contracts.serialize report)

    let dispatch (args: string list) =
        match args with
        | "audit" :: rest -> audit rest
        | _ -> Output.invalid "invalid-arguments" usage
