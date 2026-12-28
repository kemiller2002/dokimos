namespace Dokimos.Core.Tests

open Xunit
open Dokimos.Domain
open Dokimos.Core

module CollectorsTests =
    let value id metrics = metrics |> List.find (fun (m: CanonicalMetric) -> m.MetricId = id) |> CanonicalMetric.value

    [<Fact>]
    let ``build diagnostics come from the final MSBuild summary`` () =
        let log = "Build succeeded.\n    3 Warning(s)\n    0 Error(s)\n\nTime Elapsed 00:00:01\n  restore\n    0 Warning(s)\n    1 Error(s)\n"
        match Collectors.buildDiagnostics log with
        | Ok metrics ->
            Assert.Equal(Some 1M, value "build.compiler-errors" metrics)
            Assert.Equal(Some 0M, value "build.compiler-warnings" metrics)
        | Error e -> failwith e.Code

    [<Fact>]
    let ``a build log without a summary is failed collection, not zero`` () =
        match Collectors.buildDiagnostics "restored" with
        | Error failure -> Assert.Equal("build-summary-missing", failure.Code)
        | Ok _ -> failwith "expected failure"

    let trx total executed passed failed =
        $"""<?xml version="1.0"?><TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><ResultSummary outcome="Completed"><Counters total="{total}" executed="{executed}" passed="{passed}" failed="{failed}" error="0" timeout="0" aborted="0" /></ResultSummary></TestRun>"""

    [<Fact>]
    let ``test results sum every TRX file`` () =
        match Collectors.testResults [ trx 4 4 3 1; trx 10 9 9 0 ] with
        | Ok metrics ->
            Assert.Equal(Some 14M, value "tests.total" metrics)
            Assert.Equal(Some 12M, value "tests.passed" metrics)
            Assert.Equal(Some 1M, value "tests.failed" metrics)
            Assert.Equal(Some 1M, value "tests.skipped" metrics)
        | Error e -> failwith e.Code

    [<Fact>]
    let ``malformed TRX is a failed collection`` () =
        match Collectors.testResults [ "<TestRun" ] with
        | Error failure -> Assert.Equal("trx-malformed", failure.Code)
        | Ok _ -> failwith "expected failure"

    [<Fact>]
    let ``coverage reads the Cobertura root line rate`` () =
        match Collectors.coverage """<coverage line-rate="0.8125" branch-rate="0.5"></coverage>""" with
        | Ok metrics -> Assert.Equal(Some 0.8125M, value "coverage.line-rate" metrics)
        | Error e -> failwith e.Code

    [<Fact>]
    let ``coverage without a line rate is failed, not zero`` () =
        match Collectors.coverage "<coverage/>" with
        | Error failure -> Assert.Equal("coverage-line-rate-missing", failure.Code)
        | Ok _ -> failwith "expected failure"

    let private run outcome counters =
        $"""<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><ResultSummary outcome="{outcome}"><Counters {counters}/></ResultSummary></TestRun>"""

    let private failureCode files =
        match Collectors.testResults files with
        | Error failure -> failure.Code
        | Ok metrics -> $"collected {metrics.Length} metrics"

    [<Theory>]
    [<InlineData("Failed")>]
    [<InlineData("Error")>]
    [<InlineData("Aborted")>]
    [<InlineData("Timeout")>]
    [<InlineData("PassedButRunAborted")>]
    [<InlineData("Disconnected")>]
    [<InlineData("InProgress")>]
    let ``a run that failed without a failed test is a failed collection, not zero failures`` outcome =
        let crashed = run outcome "total=\"0\" executed=\"0\" passed=\"0\" failed=\"0\" error=\"0\" timeout=\"0\" aborted=\"0\""
        Assert.Equal("trx-run-failed", failureCode [ crashed ])
        Assert.Equal("trx-run-failed", failureCode [ trx 4 4 4 0; crashed ])

    [<Fact>]
    let ``a failed run that names its failed tests is still collected`` () =
        match Collectors.testResults [ run "Failed" "total=\"3\" executed=\"3\" passed=\"2\" failed=\"1\"" ] with
        | Ok metrics -> Assert.Equal(Some 1M, value "tests.failed" metrics)
        | Error e -> failwith e.Code

    [<Theory>]
    [<InlineData("")>]
    [<InlineData("executed=\"3\" passed=\"3\" failed=\"0\"")>]
    [<InlineData("total=\"3\" passed=\"3\" failed=\"0\"")>]
    [<InlineData("total=\"3\" executed=\"3\" failed=\"0\"")>]
    [<InlineData("total=\"3\" executed=\"3\" passed=\"3\"")>]
    [<InlineData("total=\"3\" executed=\"3\" passed=\"3\" failed=\"none\"")>]
    let ``a run without its main counts is a failed collection, not zero`` counters =
        Assert.Equal("trx-counters-missing", failureCode [ run "Completed" counters ])
