namespace Dokimos.Core

open System
open System.Net
open System.Text.RegularExpressions

/// Tolerant, dependency-free HTML reader for the icon audit: comments and
/// script bodies are masked (never moved, so line numbers stay exact) and the
/// remaining markup becomes a tree. It is not a conforming HTML parser.
module internal IconHtml =
    /// HtmlDecode is nullable-annotated differently across SDK 8 feature bands.
    let internal decode (text: string) : string =
        let decoded = WebUtility.HtmlDecode text
        if isNull (box decoded) then "" else decoded

    type internal Element =
        { Tag: string
          Attrs: Map<string, string>
          Index: int
          Children: Node list }

    and internal Node =
        | Text of string
        | Elem of Element

    type internal Token =
        | Open of tag: string * attrs: Map<string, string> * index: int * selfClosing: bool
        | Close of string
        | Chars of string

    let internal voidTags =
        set [ "area"; "base"; "br"; "col"; "embed"; "hr"; "img"; "input"; "link"; "meta"; "source"; "track"; "wbr" ]

    let internal maxDepth = 256

    let internal blank (m: Match) = String(m.Value |> Seq.map (fun c -> if c = '\n' then '\n' else ' ') |> Array.ofSeq)

    /// Hides comments and script bodies (never markup) without moving any
    /// character, so line numbers stay exact.
    let internal mask (html: string) =
        let comments = Regex.Replace(html, "<!--.*?(?:-->|$)", MatchEvaluator blank, RegexOptions.Singleline)
        Regex.Replace(comments, "(?<=<script\\b[^>]*>).*?(?=</script\\s*>|$)", MatchEvaluator blank, RegexOptions.Singleline ||| RegexOptions.IgnoreCase)

    let internal tagRx =
        Regex("<(/?)([a-zA-Z][\\w:.-]*)((?:\"[^\"]*\"|'[^']*'|[^>\"'])*)>", RegexOptions.CultureInvariant)

    let internal attrRx =
        Regex("([^\\s=/\"'<>]+)(?:\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)'|([^\\s\"'=<>`]+)))?", RegexOptions.CultureInvariant)

    let internal attributes (raw: string) =
        attrRx.Matches raw
        |> Seq.map (fun m ->
            let value = [ m.Groups[2]; m.Groups[3]; m.Groups[4] ] |> List.tryFind (fun g -> g.Success) |> Option.map (fun g -> string (WebUtility.HtmlDecode g.Value))
            m.Groups[1].Value.ToLowerInvariant(), Option.defaultValue "" value)
        |> Seq.fold (fun acc (name, value) -> if Map.containsKey name acc then acc else Map.add name value acc) Map.empty

    let internal tokens (masked: string) =
        let matches = tagRx.Matches masked |> Seq.toList
        let spans =
            matches
            |> List.fold
                (fun (position, acc) m ->
                    let between = if m.Index > position then [ Chars(masked.Substring(position, m.Index - position)) ] else []
                    let tag = m.Groups[2].Value.ToLowerInvariant()
                    let token =
                        if m.Groups[1].Value = "/" then Close tag
                        else Open(tag, attributes m.Groups[3].Value, m.Index, m.Groups[3].Value.TrimEnd().EndsWith "/")
                    m.Index + m.Length, token :: (List.rev between @ acc))
                (0, [])
        let position, acc = spans
        let tail = if position < masked.Length then [ Chars(masked.Substring position) ] else []
        List.rev (List.rev tail @ acc)

    /// Tolerant tree builder: a stray closing tag is ignored, a closing tag
    /// for an ancestor closes the elements in between, void elements are leaves
    /// and nesting beyond `maxDepth` is flattened rather than overflowing.
    let internal tree (all: Token list) =
        let rec children depth (ancestors: string list) (input: Token list) (acc: Node list) =
            match input with
            | [] -> List.rev acc, []
            | Chars text :: rest -> children depth ancestors rest (Text(string (WebUtility.HtmlDecode text)) :: acc)
            | Close tag :: rest when not (List.contains tag ancestors) -> children depth ancestors rest acc
            | Close _ :: _ -> List.rev acc, input
            | Open(tag, attrs, index, selfClosing) :: rest when selfClosing || voidTags.Contains tag || depth >= maxDepth ->
                children depth ancestors rest (Elem { Tag = tag; Attrs = attrs; Index = index; Children = [] } :: acc)
            | Open(tag, attrs, index, _) :: rest ->
                let kids, remaining = children (depth + 1) (tag :: ancestors) rest []
                let after =
                    match remaining with
                    | Close closing :: tail when closing = tag -> tail
                    | other -> other
                children depth ancestors after (Elem { Tag = tag; Attrs = attrs; Index = index; Children = kids } :: acc)
        children 0 [] all [] |> fst

    let rec internal descendants (nodes: Node list) : Element list =
        nodes
        |> List.collect (function
            | Elem e -> e :: descendants e.Children
            | Text _ -> [])

    let internal attr name (e: Element) = Map.tryFind name e.Attrs

    let internal nonBlank (s: string) = not (String.IsNullOrWhiteSpace s)

