namespace Dokimos.Core

open System

type GitNumstatEntry =
    { Commit: string
      ChangedAt: DateTimeOffset
      Path: string
      Additions: int
      Deletions: int }

module GitHistory =
    let private header (line: string) =
        match line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries) with
        | [| "commit"; commit; date |] ->
            match DateTimeOffset.TryParse date with
            | true, changedAt -> Some(commit, changedAt)
            | _ -> Some(commit, DateTimeOffset.MinValue)
        | _ -> None

    /// A binary file's "-" counts are not numbers, so it has no entry.
    let private entry (commit, changedAt) (added: string) (deleted: string) path =
        match Int32.TryParse added, Int32.TryParse deleted with
        | (true, additions), (true, deletions) ->
            Some { Commit = commit; ChangedAt = changedAt; Path = path; Additions = additions; Deletions = deletions }
        | _ -> None

    let private parseLines (text: string) =
        let step (current, entries) (raw: string) =
            let line = raw.TrimEnd()
            match line.StartsWith "commit ", line.Split '\t' with
            | true, _ -> header line |> Option.defaultValue current, entries
            | false, parts when parts.Length >= 3 ->
                current, (entry current parts[0] parts[1] parts[2] |> Option.toList) @ entries
            | _ -> current, entries
        text.Replace("\r\n", "\n").Split '\n' |> Array.fold step (("", DateTimeOffset.MinValue), []) |> snd |> List.rev

    /// With `-z` paths are never quoted, and a rename is "added TAB deleted TAB"
    /// followed by the old and the new path; it counts under the new path.
    let private parseNulSeparated (text: string) =
        let rec go current entries tokens =
            match tokens with
            | [] -> List.rev entries
            | (token: string) :: rest ->
                match token.TrimStart('\n').Split('\t', 3), rest with
                | [| added; deleted; "" |], _ :: path :: rest ->
                    go current ((entry current added deleted path |> Option.toList) @ entries) rest
                | [| added; deleted; path |], _ ->
                    go current ((entry current added deleted path |> Option.toList) @ entries) rest
                | [| line |], _ -> go (header line |> Option.defaultValue current) entries rest
                | _ -> go current entries rest
        go ("", DateTimeOffset.MinValue) [] (text.Split '\000' |> List.ofArray)

    /// Reads `git log [-z] --numstat --find-renames --format='commit %H %aI'`.
    let parse (text: string) =
        if text.Contains '\000' then parseNulSeparated text else parseLines text

    let summarize entries =
        entries
        |> List.groupBy _.Path
        |> List.choose (fun (path,items) ->
            let changes =
                items |> List.map (fun x ->
                    { Path=x.Path; Commit=x.Commit; ChangedAt=x.ChangedAt
                      Additions=x.Additions; Deletions=x.Deletions; PreviousPath=None })
            Temporal.summarize path changes |> Option.map (fun x -> path,x))
        |> Map.ofList
