namespace Dokimos.Cli

open System
open System.Diagnostics

/// The commit a directory is checked out at. Used where a command scans a
/// working tree and must judge evidence against that tree's own commit.
module GitHead =
    /// `HEAD` of the Git work tree containing `root`; `None` outside Git or
    /// when Git is unavailable.
    let ofRoot (root: string) : string option =
        try
            let info = ProcessStartInfo("git", RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false)
            [ "-C"; root; "rev-parse"; "--verify"; "--quiet"; "HEAD^{commit}" ] |> List.iter info.ArgumentList.Add
            use proc =
                match Process.Start info with
                | null -> raise (InvalidOperationException "git did not start")
                | started -> started
            let stderr = proc.StandardError.ReadToEndAsync()
            let head = proc.StandardOutput.ReadToEnd().Trim()
            proc.WaitForExit()
            stderr.Wait()
            if proc.ExitCode = 0 && head.Length >= 7 then Some head else None
        with
        | :? ComponentModel.Win32Exception
        | :? InvalidOperationException -> None
