namespace Dokimos.Core

open System
open System.Net
open System.Text
open System.Text.Json
open System.Text.RegularExpressions

/// One diagnosed icon-usage problem. `Severity` is "error" or "warning".
type IconFinding =
    { File: string
      Line: int
      Rule: string
      Severity: string
      Message: string }

/// A pinned Forma icon registry plus the consumer's optional deprecation map.
type IconRegistry =
    { FormaVersion: string
      Names: Set<string>
      Deprecated: Map<string, string> }

/// Static, deterministic audit of HTML against an explicitly pinned Forma
/// icon registry (dokimos issue #25). Pure: no file system, no network, no
/// clock. It reads markup as text; it never runs a page, so anything decided
/// at runtime (dynamic JSX, custom-element state, the browser accessibility
/// tree) is outside its evidence and needs a real-browser check.
[<RequireQualifiedAccess>]
module IconAudit =
    open IconHtml
    [<Literal>]
    let Contract = "dokimos.icon-audit/1"

    /// The optical sizes Forma reviews its icons at (docs/ICONS.md, 16-48px).
    let approvedSizes = [ 16.0; 20.0; 24.0; 32.0; 48.0 ]

    /// Rules the audit can report; the documentation and tests name each.
    let rules =
        [ "icon-unknown", "error"
          "icon-deprecated", "error"
          "icon-control-name", "error"
          "icon-link-target", "error"
          "icon-size", "error"
          "icon-control-title-only", "warning"
          "icon-dynamic", "warning"
          "icon-size-review", "warning" ]

    let private namePattern = Regex("^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)

    // --- registry ----------------------------------------------------------

    let private property (name: string) (element: JsonElement) =
        match element.ValueKind with
        | JsonValueKind.Object ->
            match element.TryGetProperty name with
            | true, value -> Some value
            | _ -> None
        | _ -> None

    let private stringOf (element: JsonElement) =
        match element.ValueKind with
        | JsonValueKind.String -> (match element.GetString() with null -> None | text -> Some text)
        | _ -> None

    let private parse (what: string) (text: string) =
        try
            Ok(JsonDocument.Parse(text, JsonDocumentOptions(MaxDepth = 32)))
        with :? JsonException as e ->
            Error [ what + " is not valid JSON: " + e.Message ]

    let private duplicates names =
        names |> List.countBy id |> List.filter (fun (_, count) -> count > 1) |> List.map fst

    let private registryNames (root: JsonElement) =
        match property "icons" root with
        | Some icons when icons.ValueKind = JsonValueKind.Array && icons.GetArrayLength() > 0 ->
            let names = icons.EnumerateArray() |> Seq.map (fun icon -> property "name" icon |> Option.bind stringOf) |> List.ofSeq
            let invalid = names |> List.filter (fun n -> match n with Some v -> not (namePattern.IsMatch v) | None -> true)
            let dupes = names |> List.choose id |> duplicates
            match invalid, dupes with
            | [], [] -> Ok(names |> List.choose id |> Set.ofList)
            | _ ->
                Error(
                    [ if not invalid.IsEmpty then yield "registry contains an icon without a valid kebab-case name"
                      for d in dupes do yield "registry contains duplicate icon name '" + d + "'" ]
                )
        | _ -> Error [ "registry has no icons" ]

    let private deprecations (names: Set<string>) (policy: JsonElement) =
        match property "deprecated" policy with
        | None -> Ok Map.empty
        | Some map when map.ValueKind = JsonValueKind.Object ->
            let entries = map.EnumerateObject() |> Seq.map (fun p -> p.Name, stringOf p.Value) |> List.ofSeq
            let problems =
                entries
                |> List.collect (fun (old, replacement) ->
                    match replacement with
                    | None -> [ "deprecation '" + old + "' needs a string replacement" ]
                    | Some r when not (namePattern.IsMatch old) -> [ "deprecated name '" + old + "' is not a kebab-case icon name" ]
                    | Some r when old = r -> [ "deprecated name '" + old + "' cannot replace itself" ]
                    | Some r when not (names.Contains r) -> [ "replacement '" + r + "' for '" + old + "' is not in the pinned registry" ]
                    | Some _ -> [])
            if problems.IsEmpty then Ok(entries |> List.choose (fun (k, v) -> v |> Option.map (fun r -> k, r)) |> Map.ofList)
            else Error problems
        | Some _ -> Error [ "'deprecated' must be an object mapping an obsolete icon name to its replacement" ]

    /// Reads the pinned registry (`icons/registry.json`, schemaVersion 1) and
    /// the optional deprecation policy. The registry must declare exactly the
    /// Forma version the caller pinned: a registry from another release is a
    /// refusal, never a silent pass.
    let loadRegistry (expectedVersion: string) (registryJson: string) (policyJson: string option) : Result<IconRegistry, string list> =
        match parse "registry" registryJson, (match policyJson with None -> Ok None | Some p -> parse "deprecation policy" p |> Result.map Some) with
        | Error e, _
        | _, Error e -> Error e
        | Ok registryDoc, Ok policyDoc ->
            use _registry = registryDoc
            use _policy = Option.toObj policyDoc
            let root = registryDoc.RootElement
            let version = property "formaVersion" root |> Option.bind stringOf
            let schemaOk =
                match property "schemaVersion" root with
                | Some v when v.ValueKind = JsonValueKind.Number && v.TryGetInt32() = (true, 1) -> true
                | _ -> false
            let header =
                [ if not schemaOk then yield "registry schemaVersion must be 1"
                  match version with
                  | None -> yield "registry declares no formaVersion, so it is not a pinned release"
                  | Some v when v <> expectedVersion -> yield "registry formaVersion '" + v + "' is not the pinned version '" + expectedVersion + "'"
                  | Some _ -> () ]
            match header, registryNames root with
            | [], Ok names ->
                let policy =
                    match policyDoc with
                    | None -> Ok Map.empty
                    | Some doc -> deprecations names doc.RootElement
                policy |> Result.map (fun deprecated -> { FormaVersion = expectedVersion; Names = names; Deprecated = deprecated })
            | problems, Ok _ -> Error problems
            | problems, Error more -> Error(problems @ more)

    // --- accessible name ---------------------------------------------------

    let private hidden (e: Element) =
        attr "hidden" e |> Option.isSome
        || (attr "aria-hidden" e |> Option.exists (fun v -> v.Trim().ToLowerInvariant() = "true"))

    let rec private contentText (nodes: Node list) : string =
        nodes
        |> List.map (function
            | Text t -> t
            | Elem e when hidden e || e.Tag = "style" || e.Tag = "script" -> ""
            | Elem e when attr "aria-label" e |> Option.exists nonBlank -> attr "aria-label" e |> Option.get
            | Elem e when e.Tag = "img" -> attr "alt" e |> Option.defaultValue ""
            | Elem e -> contentText e.Children)
        |> String.concat " "

    let rec private rawText (nodes: Node list) : string =
        nodes
        |> List.map (function
            | Text t -> t
            | Elem e -> rawText e.Children)
        |> String.concat " "

    let private isControl (e: Element) = e.Tag = "button" || e.Tag = "a"

    /// Elements inside `e` that belong to `e` and not to a nested control.
    let rec private owned (nodes: Node list) : Element list =
        nodes
        |> List.collect (function
            | Elem e when isControl e -> []
            | Elem e -> e :: owned e.Children
            | Text _ -> [])

    // --- icon references ---------------------------------------------------

    let private svgPath = Regex("(?:^|/)icons/([^/?#]+)\\.svg(?:[?#].*)?$", RegexOptions.CultureInvariant ||| RegexOptions.IgnoreCase)

    let private isIconImage (e: Element) =
        e.Tag = "img" && (attr "src" e |> Option.exists svgPath.IsMatch)

    let private isIcon (e: Element) =
        e.Tag = "forma-icon" || attr "data-forma-icon" e |> Option.isSome || isIconImage e

    /// The icon name an element refers to, as written in its attribute or path.
    let private iconName (e: Element) =
        match attr "data-forma-icon" e with
        | Some name -> Some name
        | None when e.Tag = "img" -> attr "src" e |> Option.map (fun src -> svgPath.Match(src).Groups[1].Value) |> Option.filter nonBlank
        | None -> None

    let private dynamicValue (name: string) =
        name.Contains "{" || name.Contains "}" || name.Contains "$" || name.Contains "<%" || name.Contains "@"

    // --- explicit sizes ----------------------------------------------------

    let private declarationRx =
        Regex("--forma-icon-size\\s*:\\s*([^;}\"'\\r\\n]*)", RegexOptions.CultureInvariant ||| RegexOptions.IgnoreCase)

    let private lengthRx = Regex("^(\\d+(?:\\.\\d+)?|\\.\\d+)(px|rem|em)$", RegexOptions.CultureInvariant ||| RegexOptions.IgnoreCase)

    let private isApproved (px: float) = approvedSizes |> List.exists (fun s -> abs (s - px) < 1e-9)

    let private sizeFinding (raw: string) =
        let value = Regex.Replace(raw, "!important\\s*$", "", RegexOptions.IgnoreCase).Trim()
        let m = lengthRx.Match value
        if m.Success then
            let number = Double.Parse(m.Groups[1].Value, Globalization.CultureInfo.InvariantCulture)
            match m.Groups[2].Value.ToLowerInvariant() with
            | "px" when isApproved number -> None
            | "px" -> Some("icon-size", "error", value + " is not a reviewed Forma icon size (16, 20, 24, 32, 48px)")
            | unit when isApproved (number * 16.0) -> None
            | unit -> Some("icon-size-review", "warning", value + " does not resolve to a reviewed size at a 16px " + unit + "; check it visually")
        elif Regex.IsMatch(value, "^var\\(\\s*--[\\w-]+\\s*\\)$") || value = "" then None
        else Some("icon-size-review", "warning", "Size '" + value + "' cannot be proven statically; check it visually")

    /// Width/height written on an icon image: both must be a reviewed size and
    /// equal, since an icon is square.
    let private imageSizeFindings (e: Element) =
        let dimension name =
            attr name e |> Option.bind (fun v -> match Double.TryParse(v.Trim(), Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture) with | true, n -> Some(name, n) | _ -> None)
        let sizes = [ dimension "width"; dimension "height" ] |> List.choose id
        let unsupported = sizes |> List.filter (fun (_, n) -> not (isApproved n))
        [ if not unsupported.IsEmpty then
              let written = unsupported |> List.map (fun (name, n) -> name + "=\"" + string n + "\"") |> String.concat ", "
              yield "icon-size", "error", written + " on an icon image is not a reviewed Forma icon size (16, 20, 24, 32, 48)"
          match sizes with
          | [ (_, w); (_, h) ] when unsupported.IsEmpty && abs (w - h) > 1e-9 ->
              yield "icon-size", "error", "icon image is not square (width " + string w + ", height " + string h + ")"
          | _ -> () ]

    // --- the audit ---------------------------------------------------------

    let private lineStarts (text: string) =
        text |> Seq.indexed |> Seq.filter (fun (_, c) -> c = '\n') |> Seq.map (fun (i, _) -> i) |> Array.ofSeq

    let private lineOf (newlines: int[]) (index: int) =
        let position = Array.BinarySearch(newlines, index)
        1 + (if position >= 0 then position else ~~~position)

    /// Audits one HTML document. `file` is reported verbatim.
    let auditHtml (registry: IconRegistry) (file: string) (html: string) : IconFinding list =
        let masked = mask html
        let newlines = lineStarts masked
        let elements = tree (tokens masked)
        let all = descendants elements
        let finding index (rule, severity, message) =
            { File = file; Line = lineOf newlines index; Rule = rule; Severity = severity; Message = message }
        let ids = all |> List.choose (fun e -> attr "id" e |> Option.map (fun id -> id, e)) |> List.fold (fun m (id, e) -> if Map.containsKey id m then m else Map.add id e m) Map.empty

        let identity =
            all
            |> List.choose (fun e ->
                iconName e
                |> Option.bind (fun name ->
                    if not (nonBlank name) then Some("icon-unknown", "error", "Empty Forma icon name")
                    elif dynamicValue name then
                        Some("icon-dynamic", "warning", "Dynamic icon name '" + name + "' cannot be checked statically; test it in a browser")
                    elif registry.Deprecated.ContainsKey name then
                        Some("icon-deprecated", "error", "Icon '" + name + "' is deprecated; use '" + registry.Deprecated[name] + "'")
                    elif not (registry.Names.Contains name) then
                        Some("icon-unknown", "error", "Unknown icon '" + name + "' in Forma " + registry.FormaVersion)
                    else None)
                |> Option.map (finding e.Index))

        let controls =
            all
            |> List.filter isControl
            |> List.collect (fun control ->
                let inside = owned control.Children
                if not (List.exists isIcon inside) then []
                else
                    let referenced =
                        (attr "aria-labelledby" control |> Option.defaultValue "").Split([| ' '; '\t'; '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
                        |> Array.choose (fun id -> Map.tryFind id ids)
                        |> Array.map (fun e -> rawText e.Children)
                        |> String.concat " "
                    let named =
                        nonBlank referenced
                        || (attr "aria-label" control |> Option.exists nonBlank)
                        || nonBlank (contentText control.Children)
                    let titled = attr "title" control |> Option.exists nonBlank
                    [ if not named && not titled then
                          yield finding control.Index ("icon-control-name", "error", "<" + control.Tag + "> contains only an icon and has no accessible name (text, aria-label or resolvable aria-labelledby)")
                      if not named && titled then
                          yield finding control.Index ("icon-control-title-only", "warning", "<" + control.Tag + "> is named only by its title attribute; prefer visible text or aria-label")
                      if control.Tag = "a" && not (attr "href" control |> Option.exists nonBlank) then
                          yield finding control.Index ("icon-link-target", "error", "Icon link has no href, so it is not a native link") ])

        let sizes =
            [ for m in declarationRx.Matches masked do
                  match sizeFinding m.Groups[1].Value with
                  | Some f -> yield finding m.Index f
                  | None -> ()
              for e in all |> List.filter isIconImage do
                  for f in imageSizeFindings e do
                      yield finding e.Index f ]

        identity @ controls @ sizes
        |> List.distinct
        |> List.sortWith (fun a b ->
            match compare a.Line b.Line with
            | 0 ->
                match String.CompareOrdinal(a.Rule, b.Rule) with
                | 0 -> String.CompareOrdinal(a.Message, b.Message)
                | order -> order
            | order -> order)

    /// Audits several documents; output order is by file (ordinal), then line.
    let auditFiles (registry: IconRegistry) (files: (string * string) list) : IconFinding list =
        files
        |> List.sortWith (fun (a, _) (b, _) -> String.CompareOrdinal(a, b))
        |> List.collect (fun (file, html) -> auditHtml registry file html)

    let errors (findings: IconFinding list) = findings |> List.filter (fun f -> f.Severity = "error")

    let warnings (findings: IconFinding list) = findings |> List.filter (fun f -> f.Severity = "warning")

    let limitations =
        "static markup only: dynamic JSX/templates, custom-element runtime state, CSS-generated sizes and the browser accessibility tree need a real-browser (Playwright) check"
