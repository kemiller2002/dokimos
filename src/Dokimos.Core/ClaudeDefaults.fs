namespace Dokimos.Core

open System
open System.Text
open System.Text.Json
open System.Text.RegularExpressions

/// Conformance of a governed repository to Conditor's versioned Claude Code
/// defaults (Praxis #316, DF-CON-2026-A009, "Claude defaults v1"). Pure: it
/// consumes file contents (None = absent) and returns `InstallationCheck`s,
/// the same shape `Installation.verify` reports.
module ClaudeDefaults =
    [<Literal>]
    let ClaudeMdPath = "CLAUDE.md"

    [<Literal>]
    let SettingsPath = ".claude/settings.json"

    [<Literal>]
    let DefaultModel = "sonnet"

    /// Conditor's v1 read denies (`ClaudeDefaults` in Conditor.Core).
    let defaultDenies =
        [ "Read(./.env)"; "Read(./.env.*)"; "Read(./**/.env)"; "Read(./**/.env.*)"
          "Read(./**/node_modules/**)"; "Read(./**/bin/**)"; "Read(./**/obj/**)"
          "Read(./**/*.min.js)"; "Read(./**/*.min.css)" ]

    /// Every finding that concerns deny lists carries this caveat.
    let boundaryCaveat =
        "Deny lists are not a security boundary: repository permission rules do not apply in multi-repository cloud sessions."

    /// Representative evidence paths that must stay readable: CSV, JSONL,
    /// lockfiles, logs and requirements.
    let evidenceSamples =
        [ "data.csv"; "results/run.csv"; "events.jsonl"; "telemetry/events.jsonl"
          "package-lock.json"; "packages.lock.json"; "yarn.lock"; "pnpm-lock.yaml"; "Cargo.lock"
          "app.log"; "logs/run.log"; "requirements.txt"; "requirements/REQUIREMENTS.md"
          "requirements/requirements.txt" ]

    type private Parsed =
        | Settings of JsonElement
        | Unparseable of string

    let private join (items: string list) = String.Join(", ", items)

    let private parse (text: string) =
        try
            use document = JsonDocument.Parse text
            if document.RootElement.ValueKind = JsonValueKind.Object then Settings(document.RootElement.Clone())
            else Unparseable "the root is not a JSON object"
        with :? JsonException as e -> Unparseable e.Message

    let private stringProperty (name: string) (root: JsonElement) =
        match root.TryGetProperty name with
        | true, v when v.ValueKind = JsonValueKind.String -> Some(v.GetString())
        | _ -> None

    /// Empty when `permissions.deny` is absent; Error when it is the wrong shape.
    let private denies (root: JsonElement) : Result<string list, string> =
        match root.TryGetProperty "permissions" with
        | false, _ -> Ok []
        | true, p when p.ValueKind <> JsonValueKind.Object -> Error "`permissions` is not an object"
        | true, p ->
            match p.TryGetProperty "deny" with
            | false, _ -> Ok []
            | true, d when d.ValueKind <> JsonValueKind.Array -> Error "`permissions.deny` is not an array"
            | true, d ->
                let items = [ for item in d.EnumerateArray() -> item ]
                if items |> List.forall (fun i -> i.ValueKind = JsonValueKind.String) then
                    Ok(items |> List.choose (fun i -> Option.ofObj (i.GetString())))
                else Error "`permissions.deny` contains a non-string entry"

    /// The path pattern of a Read deny; None when the rule is for another tool.
    /// A bare `Read` denies every path, which is the pattern `**`.
    let private readPattern (rule: string) =
        let t = rule.Trim()
        if t = "Read" then Some "**"
        elif t.StartsWith("Read(", StringComparison.Ordinal) && t.EndsWith(")", StringComparison.Ordinal) then
            let inner = t.Substring(5, t.Length - 6).Trim()
            Some(if inner = "" then "**" else inner)
        else None

    /// Glob to regex: `**/` any directories (or none), `**` anything, `*` within a segment.
    let private globRegex (pattern: string) =
        let p = (if pattern.StartsWith("./", StringComparison.Ordinal) then pattern.Substring 2 else pattern).TrimStart('/')
        let rec translate i (acc: string) =
            if i >= p.Length then acc
            elif String.CompareOrdinal(p, i, "**/", 0, 3) = 0 then translate (i + 3) (acc + "(?:.*/)?")
            elif String.CompareOrdinal(p, i, "**", 0, 2) = 0 then translate (i + 2) (acc + ".*")
            else
                match p.[i] with
                | '*' -> translate (i + 1) (acc + "[^/]*")
                | '?' -> translate (i + 1) (acc + "[^/]")
                | c -> translate (i + 1) (acc + Regex.Escape(string c))
        Regex("^" + translate 0 "" + "$", RegexOptions.CultureInvariant)

    /// Deny rules that block at least one sample evidence path, with the paths blocked.
    let blockingDenies (rules: string list) =
        [ for rule in rules do
            match readPattern rule with
            | None -> ()
            | Some pattern ->
                let regex = globRegex pattern
                let blocked = evidenceSamples |> List.filter regex.IsMatch
                if not blocked.IsEmpty then yield rule, blocked ]

    let private check name passed detail remediation =
        { Check = name; Passed = passed; Detail = detail; Remediation = if passed then None else Some remediation }

    let private claudeMdCheck (read: string -> string option) =
        match read ClaudeMdPath with
        | None ->
            check "claude-md" false $"{ClaudeMdPath} is missing"
                "Add a thin CLAUDE.md that points to AGENTS.md (conditor init writes one when the file is absent)."
        | Some text ->
            let ok = text.Contains("AGENTS.md", StringComparison.Ordinal)
            check "claude-md" ok
                (if ok then $"{ClaudeMdPath} is present and references AGENTS.md"
                 else $"{ClaudeMdPath} is present but does not reference AGENTS.md")
                "Make CLAUDE.md point to AGENTS.md, the canonical agent contract."

    let private modelCheck root =
        match stringProperty "model" root with
        | Some model when not (String.IsNullOrWhiteSpace model) ->
            let note =
                if model = DefaultModel then $"model is the default `{DefaultModel}`"
                else $"model is `{model}`; informational, Conditor keeps an existing model"
            check "claude-model" true note ""
        | _ -> check "claude-model" false $"{SettingsPath} sets no `model`" $"Set the model, by default `{DefaultModel}`."

    let private denyChecks root =
        match denies root with
        | Error reason ->
            [ check "claude-denies" false $"{reason}. {boundaryCaveat}" "Make `permissions.deny` an array of rule strings." ]
        | Ok present ->
            let missing = defaultDenies |> List.filter (fun d -> not (List.contains d present))
            let blocking = blockingDenies present
            let describe (rule, paths) = $"{rule} blocks {join paths}"
            [ check "claude-denies" missing.IsEmpty
                  (if missing.IsEmpty then $"every default deny is present. {boundaryCaveat}"
                   else $"missing default denies: {join missing}. {boundaryCaveat}")
                  "Add the missing entries to permissions.deny (conditor init merges them; local additions are kept)."
              check "claude-evidence-readable" blocking.IsEmpty
                  (if blocking.IsEmpty then $"no deny blocks CSV, JSONL, lockfiles, logs or requirements paths. {boundaryCaveat}"
                   else $"deny rules block evidence that must stay readable: {join (blocking |> List.map describe)}. {boundaryCaveat}")
                  "Narrow or remove the deny; CSV, JSONL, lockfiles, logs and requirements can be authoritative evidence." ]

    let private settingsChecks (read: string -> string option) =
        match read SettingsPath with
        | None -> [ check "claude-settings" false $"{SettingsPath} is missing" "Run `conditor init` to merge the Claude Code defaults." ]
        | Some text ->
            match parse text with
            | Unparseable reason ->
                [ check "claude-settings" false $"{SettingsPath} does not parse: {reason}"
                      "Fix the JSON; conditor refuses to merge into a file that is not a JSON object." ]
            | Settings root ->
                check "claude-settings" true $"{SettingsPath} parses as a JSON object" ""
                :: modelCheck root :: denyChecks root

    /// Checks a repository from file contents (None = file absent).
    let verify (read: string -> string option) : InstallationCheck list =
        claudeMdCheck read :: settingsChecks read
