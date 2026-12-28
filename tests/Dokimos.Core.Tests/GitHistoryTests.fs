namespace Dokimos.Core.Tests

open Xunit
open Dokimos.Core

module GitHistoryTests =
    [<Fact>]
    let ``git numstat parser produces temporal evidence`` () =
        let text = "commit abc 2026-09-01T10:00:00+00:00\n10\t2\tsrc/A.fs\ncommit def 2026-09-02T10:00:00+00:00\n3\t1\tsrc/A.fs\n"
        let entries = GitHistory.parse text
        let history = GitHistory.summarize entries
        Assert.Equal(2, history["src/A.fs"].CommitCount)
        Assert.Equal(16, history["src/A.fs"].Churn)

    [<Fact>]
    let ``binary numstat remains unavailable to this parser rather than zero`` () =
        let entries = GitHistory.parse "commit abc 2026-09-01T10:00:00+00:00\n-\t-\tasset.bin\n"
        Assert.Empty(entries)

    /// The bytes `git log -z --numstat --find-renames --format='commit %H %aI'` writes.
    let private nulSeparated =
        String.concat "\000"
            [ "commit ccc 2026-09-03T10:00:00+00:00"; "\n1\t2\t"; "src/old/Moved.fs"; "src/new/Moved.fs"; "-\t-\t"; "a.bin"; "b.bin"; "4\t0\tsrc/Prüfung.fs"
              "commit empty 2026-09-02T12:00:00+00:00"
              "commit bbb 2026-09-02T10:00:00+00:00"; "\n3\t0\tsrc/new/Moved.fs"; "5\t0\tsrc/with\ttab.fs"; "" ]

    [<Fact>]
    let ``NUL-separated history counts a rename under the new name`` () =
        let history = GitHistory.parse nulSeparated |> GitHistory.summarize
        Assert.Equal(2, history["src/new/Moved.fs"].CommitCount)
        Assert.Equal(6, history["src/new/Moved.fs"].Churn)
        Assert.False(history.ContainsKey "src/old/Moved.fs")

    [<Fact>]
    let ``NUL-separated history reads every path as Git stores it`` () =
        let entries = GitHistory.parse nulSeparated
        Assert.Equal<(string * string) list>(
            [ "ccc", "src/new/Moved.fs"; "ccc", "src/Prüfung.fs"; "bbb", "src/new/Moved.fs"; "bbb", "src/with\ttab.fs" ],
            entries |> List.map (fun e -> e.Commit, e.Path))
