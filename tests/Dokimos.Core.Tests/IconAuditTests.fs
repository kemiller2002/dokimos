/// The Forma icon audit reads markup as text against a pinned registry. Each
/// rule below has a passing case, a failing case and an adversarial case that
/// a wrong-but-plausible implementation would get wrong.
module Dokimos.Core.Tests.IconAuditTests

open System
open Xunit
open Dokimos.Core

/// Structural list equality that does not depend on xUnit overload resolution.
let private expectEqual (expected: 'a list, actual: 'a list) =
    Assert.True((expected = actual), sprintf "expected %A but got %A" expected actual)

let private registryJson =
    """{"schemaVersion":1,"formaVersion":"1.0.1","grid":24,"icons":[{"name":"add"},{"name":"close"},{"name":"email"},{"name":"search"},{"name":"arrow-left"}]}"""

let private policyJson = """{"deprecated":{"old-mail":"email","plus":"add"}}"""

let private load version registry policy =
    IconAudit.loadRegistry version registry policy

let private registry =
    match load "1.0.1" registryJson (Some policyJson) with
    | Ok r -> r
    | Error e -> failwithf "%A" e

let private audit html = IconAudit.auditHtml registry "page.html" html

let private rules html = audit html |> List.map (fun f -> f.Rule)

let private errorRules html = audit html |> IconAudit.errors |> List.map (fun f -> f.Rule)

let private icon = """<span data-forma-icon="add"><svg aria-hidden="true"></svg></span>"""

// --- registry pinning --------------------------------------------------------

[<Fact>]
let ``a registry that is not the pinned version is refused`` () =
    match load "1.0.0" registryJson None with
    | Error [ message ] -> Assert.Contains("not the pinned version '1.0.0'", message)
    | other -> failwithf "expected one refusal, got %A" other

[<Fact>]
let ``a registry with no formaVersion cannot be a pinned release`` () =
    let unpinned = """{"schemaVersion":1,"icons":[{"name":"add"}]}"""
    match load "1.0.1" unpinned None with
    | Error problems -> Assert.Contains(problems, fun p -> p.Contains "no formaVersion")
    | Ok _ -> failwith "an unversioned registry must be refused"

[<Theory>]
[<InlineData("""{"schemaVersion":2,"formaVersion":"1.0.1","icons":[{"name":"add"}]}""")>]
[<InlineData("""{"schemaVersion":1,"formaVersion":"1.0.1","icons":[]}""")>]
[<InlineData("""{"schemaVersion":1,"formaVersion":"1.0.1","icons":[{"name":"add"},{"name":"add"}]}""")>]
[<InlineData("""{"schemaVersion":1,"formaVersion":"1.0.1","icons":[{"name":"Add"}]}""")>]
[<InlineData("""{"schemaVersion":1,"formaVersion":"1.0.1","icons":[{"label":"no name"}]}""")>]
[<InlineData("""{"schemaVersion":1,"formaVersion":"1.0.1"}""")>]
[<InlineData("""[1,2]""")>]
[<InlineData("not json")>]
let ``malformed registries are refused, never treated as empty or permissive`` (json: string) =
    Assert.True(Result.isError (load "1.0.1" json None))

[<Theory>]
[<InlineData("""{"deprecated":{"old":"missing"}}""")>]
[<InlineData("""{"deprecated":{"add":"add"}}""")>]
[<InlineData("""{"deprecated":{"Old":"add"}}""")>]
[<InlineData("""{"deprecated":{"old":7}}""")>]
[<InlineData("""{"deprecated":["old"]}""")>]
[<InlineData("{")>]
let ``an invalid deprecation policy is refused`` (policy: string) =
    Assert.True(Result.isError (load "1.0.1" registryJson (Some policy)))

[<Fact>]
let ``a deprecation policy may name a retired icon that the registry no longer lists`` () =
    Assert.Equal(Some "email", registry.Deprecated.TryFind "old-mail")
    Assert.False(registry.Names.Contains "old-mail")

// --- icon identity -------------------------------------------------------------

[<Fact>]
let ``registered icons produce no finding`` () =
    Assert.Empty(audit """<span data-forma-icon="search"></span><img src="/assets/forma/icons/arrow-left.svg?v=2#x" alt="">""")

[<Fact>]
let ``unknown icon ids are reported with their line`` () =
    let found = audit "<p>ok</p>\n\n<span data-forma-icon=\"sparkle\"></span>"
    expectEqual([ 3, "icon-unknown" ], found |> List.map (fun f -> f.Line, f.Rule))
    Assert.Contains("sparkle", found.Head.Message)

[<Theory>]
[<InlineData("""<span data-forma-icon="Add"></span>""")>]
[<InlineData("""<span data-forma-icon="add "></span>""")>]
[<InlineData("""<span data-forma-icon=""></span>""")>]
[<InlineData("""<span data-forma-icon></span>""")>]
[<InlineData("""<span DATA-FORMA-ICON='ad d'></span>""")>]
[<InlineData("""<img src="/icons/Add.svg" alt="">""")>]
[<InlineData("""<img src="/x/icons/sparkle.svg?x=1" alt="">""")>]
let ``near-miss icon names are unknown, not silently accepted`` (html: string) =
    Assert.Equal<string list>([ "icon-unknown" ], rules html)

[<Fact>]
let ``unquoted single-quoted and uppercase-tag usages are all recognised`` () =
    Assert.Equal<string list>([ "icon-unknown"; "icon-unknown" ], rules "<SPAN DATA-FORMA-ICON=zzz></SPAN>\n<i data-forma-icon='yyy'></i>")

[<Fact>]
let ``a greater-than sign inside an attribute value does not hide the icon`` () =
    Assert.Equal<string list>([ "icon-unknown" ], rules """<a title="a>b" data-forma-icon="nope" href="/"></a>""")

[<Fact>]
let ``deprecated names report their replacement and take precedence over unknown`` () =
    let found = audit """<span data-forma-icon="old-mail"></span><span data-forma-icon="plus"></span>"""
    Assert.Equal<string list>([ "icon-deprecated"; "icon-deprecated" ], found |> List.map _.Rule)
    Assert.Contains("use 'email'", found[0].Message)
    Assert.Contains("use 'add'", found[1].Message)

[<Fact>]
let ``a deprecated name that is still registered is still deprecated`` () =
    Assert.Equal<string list>([ "icon-deprecated" ], rules """<span data-forma-icon="plus"></span>""")

[<Theory>]
[<InlineData("{selectedIcon}")>]
[<InlineData("${name}")>]
[<InlineData("{{ icon }}")>]
[<InlineData("<%= icon %>")>]
let ``dynamic names are warnings that never pass as known or fail as unknown`` (name: string) =
    let found = audit ($"<span data-forma-icon=\"{name}\"></span>")
    expectEqual([ "icon-dynamic", "warning" ], found |> List.map (fun f -> f.Rule, f.Severity))

[<Fact>]
let ``comments and script bodies are not markup`` () =
    let html = "<!--\n<span data-forma-icon=\"ghost\"></span>\n-->\n<script>\nconst t = '<span data-forma-icon=\"ghost2\"></span>'\n</script>\n<span data-forma-icon=\"real-ghost\"></span>"
    let found = audit html
    expectEqual([ 7, "icon-unknown" ], found |> List.map (fun f -> f.Line, f.Rule))

[<Fact>]
let ``an unterminated comment masks to the end without throwing`` () =
    Assert.Empty(audit "<span data-forma-icon=\"add\"></span><!-- never closed <span data-forma-icon=\"x\">")

// --- icon-only controls --------------------------------------------------------

[<Fact>]
let ``native icon-only controls with a name are accepted`` () =
    let labelled = $"<button aria-label=\"Add item\">{icon}</button>"
    let text = $"<button>{icon} Add</button>"
    let hidden = $"<button>{icon}<span class=\"forma-visually-hidden\">Add item</span></button>"
    let referenced = $"<h2 id=\"h\">Add item</h2><button aria-labelledby=\"h\">{icon}</button>"
    let twoRefs = $"<i id=\"a\">Add</i><i id=\"b\">item</i><button aria-labelledby=\"missing b\">{icon}</button>"
    let childLabel = $"<button><span data-forma-icon=\"add\" aria-label=\"Add\"></span></button>"
    let imageAlt = "<button><img src=\"/icons/add.svg\" alt=\"Add\"></button>"
    for html in [ labelled; text; hidden; referenced; twoRefs; childLabel; imageAlt ] do
        Assert.Empty(errorRules html)

[<Theory>]
[<InlineData("""<button>@@</button>""")>]
[<InlineData("""<button aria-label="">@@</button>""")>]
[<InlineData("""<button aria-label="   ">@@</button>""")>]
[<InlineData("""<button aria-labelledby="nowhere">@@</button>""")>]
[<InlineData("""<p id="empty"></p><button aria-labelledby="empty">@@</button>""")>]
[<InlineData("""<button><span aria-hidden="true">Add</span>@@</button>""")>]
[<InlineData("""<button><span hidden>Add</span>@@</button>""")>]
[<InlineData("""<button><!-- Add -->@@</button>""")>]
[<InlineData("""<button>&nbsp; @@</button>""")>]
[<InlineData("""<button><img src="/icons/add.svg" alt="">@@</button>""")>]
let ``icon-only controls without a real name are errors`` (template: string) =
    let html = template.Replace("@@", icon)
    Assert.Equal<string list>([ "icon-control-name" ], errorRules html |> List.filter ((=) "icon-control-name") |> List.distinct)

[<Fact>]
let ``entity-only whitespace does not count as text`` () =
    Assert.Contains("icon-control-name", errorRules $"<button>&#160;{icon}&#32;</button>")

[<Fact>]
let ``a title-only control is a warning, not a pass and not an error`` () =
    let found = audit $"<button title=\"Add\">{icon}</button>"
    expectEqual([ "icon-control-title-only", "warning" ], found |> List.map (fun f -> f.Rule, f.Severity))

[<Fact>]
let ``controls without icons and icons outside controls are not control findings`` () =
    Assert.Empty(audit "<button></button><a href=\"/\"></a>")
    Assert.Empty(audit $"<p>{icon}</p>")

[<Fact>]
let ``an icon link needs an href as well as a name`` () =
    Assert.Equal<string list>([ "icon-link-target" ], rules $"<a aria-label=\"Add\">{icon}</a>")
    Assert.Equal<string list>([ "icon-link-target" ], rules $"<a href=\" \" aria-label=\"Add\">{icon}</a>")
    Assert.Equal<string list>([ "icon-control-name"; "icon-link-target" ], rules $"<a>{icon}</a>")
    Assert.Empty(audit $"<a href=\"/x\" aria-label=\"Add\">{icon}</a>")

[<Fact>]
let ``a nested labelled control does not lend its name to its unlabelled parent link`` () =
    let html = $"<a href=\"/\"><button aria-label=\"Add\">{icon}</button></a>"
    Assert.Empty(audit html)
    let unnamedInner = $"<a href=\"/\" aria-label=\"Home\"><button>{icon}</button></a>"
    Assert.Equal<string list>([ "icon-control-name" ], rules unnamedInner)

[<Fact>]
let ``an unclosed button is tolerated and reported at its own line`` () =
    let found = audit $"<div>\n<button>{icon}\n</div>\n<p>two</p>"
    expectEqual([ 2, "icon-control-name" ], found |> List.map (fun f -> f.Line, f.Rule))

// --- explicit sizes ------------------------------------------------------------

[<Theory>]
[<InlineData("16px")>]
[<InlineData("20px")>]
[<InlineData("24px")>]
[<InlineData("24.0px")>]
[<InlineData("32PX")>]
[<InlineData("48px !important")>]
[<InlineData("1rem")>]
[<InlineData("1.25rem")>]
[<InlineData("2rem")>]
[<InlineData("3rem")>]
[<InlineData("var(--my-icon-size)")>]
let ``reviewed sizes and unresolved variables are accepted`` (size: string) =
    Assert.Empty(audit $"<span style=\"--forma-icon-size: {size}\" data-forma-icon=\"add\"></span>")

[<Theory>]
[<InlineData("21px")>]
[<InlineData("0px")>]
[<InlineData("0")>]
[<InlineData("24.5px")>]
[<InlineData("64px")>]
[<InlineData("15px")>]
let ``unsupported pixel sizes are errors`` (size: string) =
    let found = audit $"<span style=\"--forma-icon-size:{size};color:red\" data-forma-icon=\"add\"></span>"
    let expected = if size = "0" then [ "icon-size-review" ] else [ "icon-size" ]
    Assert.Equal<string list>(expected, found |> List.map _.Rule)

[<Theory>]
[<InlineData("1.3rem")>]
[<InlineData("5em")>]
[<InlineData("calc(1rem + 4px)")>]
[<InlineData("50%")>]
[<InlineData("2vw")>]
let ``sizes that cannot be proven are warnings`` (size: string) =
    let found = audit $"<span style=\"--forma-icon-size:{size}\" data-forma-icon=\"add\"></span>"
    expectEqual([ "icon-size-review", "warning" ], found |> List.map (fun f -> f.Rule, f.Severity))

[<Fact>]
let ``sizes in stylesheets are read with their own line`` () =
    let html = "<style>\n.big {\n  --forma-icon-size: 40px;\n}\n.ok { --forma-icon-size: 24px }\n</style>"
    expectEqual([ 3, "icon-size" ], audit html |> List.map (fun f -> f.Line, f.Rule))

[<Fact>]
let ``a size inside a script string or comment is not a declaration`` () =
    Assert.Empty(audit "<script>el.style.cssText = '--forma-icon-size: 40px'</script><!-- --forma-icon-size: 41px -->")

[<Fact>]
let ``icon images must carry a reviewed square size`` () =
    Assert.Empty(audit """<img src="/icons/add.svg" width="24" height="24" alt="">""")
    Assert.Equal<string list>([ "icon-size" ], rules """<img src="/icons/add.svg" width="25" height="25" alt="">""")
    Assert.Equal<string list>([ "icon-size" ], rules """<img src="/icons/add.svg" width="24" height="20" alt="">""")
    Assert.Equal<string list>([ "icon-size" ], rules """<img src="/icons/add.svg" width="18" alt="">""")
    Assert.Empty(audit """<img src="/photos/cat.png" width="25" height="25" alt="cat">""")

// --- ordering and robustness -------------------------------------------------

[<Fact>]
let ``findings are ordered by file then line then rule regardless of input order`` () =
    let a = "<span data-forma-icon=\"zz\"></span>\n<button><span data-forma-icon=\"add\"></span></button>"
    let b = "<span data-forma-icon=\"yy\"></span>"
    let one = IconAudit.auditFiles registry [ "b.html", b; "a.html", a ]
    let two = IconAudit.auditFiles registry [ "a.html", a; "b.html", b ]
    Assert.Equal<IconFinding list>(one, two)
    expectEqual(
        [ "a.html", 1, "icon-unknown"; "a.html", 2, "icon-control-name"; "b.html", 1, "icon-unknown" ],
        one |> List.map (fun f -> f.File, f.Line, f.Rule)
    )

[<Fact>]
let ``repeated runs are identical`` () =
    let html = $"<button>{icon}</button><span data-forma-icon=\"x\" style=\"--forma-icon-size:7px\"></span>"
    Assert.Equal<IconFinding list>(audit html, audit html)

[<Fact>]
let ``very deep nesting neither overflows the stack nor loses later findings`` () =
    let html = String.replicate 20000 "<div>" + "<span data-forma-icon=\"nope\"></span>"
    Assert.Equal<string list>([ "icon-unknown" ], rules html)

[<Fact>]
let ``stray closing tags and malformed markup never throw`` () =
    let seeds = [ "</div></button><"; "<button"; "<a href=\""; "<<>>"; "</>"; "<span data-forma-icon=\"add"; "\u0000<button>\u0000"; "<img src=icons/.svg>" ]
    for s in seeds do
        audit s |> ignore
    let random = Random 25
    let alphabet = "<>/\"'= abdinotuv-\n"
    for _ in 1..300 do
        let text = String(Array.init 80 (fun _ -> alphabet[random.Next alphabet.Length]))
        audit text |> ignore

[<Fact>]
let ``an empty document is clean`` () =
    Assert.Empty(audit "")
