namespace Dokimos.Cli

open System
open System.Diagnostics
open System.IO

/// The commit a directory is checked out at, and whether its files are still
/// that commit's. Used where a command scans a working tree and must judge
/// evidence against that tree's own commit.
module GitHead =
    /// Exit code and stdout; `None` when Git is unavailable.
    let private git (root: string) (args: string list) =
        try
            let info = ProcessStartInfo("git", RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false)
            "-C" :: root :: args |> List.iter info.ArgumentList.Add
            use proc =
                match Process.Start info with
                | null -> raise (InvalidOperationException "git did not start")
                | started -> started
            let stderr = proc.StandardError.ReadToEndAsync()
            let stdout = proc.StandardOutput.ReadToEnd()
            proc.WaitForExit()
            stderr.Wait()
            Some(proc.ExitCode, stdout)
        with
        | :? ComponentModel.Win32Exception
        | :? InvalidOperationException -> None

    /// `HEAD` of the Git work tree containing `root`; `None` outside Git or
    /// when Git is unavailable.
    let ofRoot (root: string) : string option =
        match git root [ "rev-parse"; "--verify"; "--quiet"; "HEAD^{commit}" ] with
        | Some(0, head) when head.Trim().Length >= 7 -> Some(head.Trim())
        | _ -> None

    /// Whether `.git` exists in `root` or a folder above it.
    let private insideRepository (root: string) =
        Some(DirectoryInfo(Path.GetFullPath root))
        |> List.unfold (Option.map (fun folder -> folder, Option.ofObj folder.Parent))
        |> List.exists (fun folder -> Path.Exists(Path.Combine(folder.FullName, ".git")))

    /// Tracked files of the work tree containing `root` that differ from
    /// `HEAD`; none outside Git. A repository Git cannot read (missing Git,
    /// another owner, a damaged repository) is an error, not "outside Git".
    let trackedChanges (root: string) : Result<string list, string> =
        match ofRoot root with
        | None when insideRepository root -> Error $"Git could not read the repository containing {root}"
        | None -> Ok []
        | Some _ ->
            match git root [ "diff"; "--name-only"; "-z"; "HEAD" ] with
            | Some(0, names) -> Ok(names.Split('\000', StringSplitOptions.RemoveEmptyEntries) |> List.ofArray)
            | _ -> Error $"the tracked changes of {root} could not be read"
