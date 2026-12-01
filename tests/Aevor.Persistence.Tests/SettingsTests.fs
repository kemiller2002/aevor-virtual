/// Required deployment configuration (AV-079, WI-0062): the host refuses to
/// start without a database or, when research export is on, a usable salt;
/// each refusal names the setting and never its value.
module Aevor.Persistence.Tests.SettingsTests

open System
open System.IO
open Xunit
open Aevor.Server

let private from (pairs: (string * string) list) (key: string) =
    pairs |> List.tryFind (fun (k, _) -> k = key) |> Option.map snd |> Option.defaultValue ""

let private database = "Aevor:Database", "Host=db;Password=do-not-print-me"

let private reviewer =
    [ "Aevor:Research:Reviewer", "Test Reviewer"; "Aevor:Research:ReviewerToken", "test-only-reviewer-token-0123456789abcdef" ]

[<Fact>]
let ``a database and nothing else is a complete configuration (AV-079)`` () =
    Assert.Empty(Settings.problems (from [ database ]))

[<Fact>]
let ``no database is named by key and environment variable (AV-079)`` () =
    let problems = Settings.problems (from [])
    Assert.Single problems |> ignore
    Assert.Contains("Aevor:Database", problems.Head)
    Assert.Contains("AEVOR__DATABASE", problems.Head)

[<Fact>]
let ``practice memory mode needs no database (AV-138)`` () =
    Assert.Empty(Settings.problems (from [ "Aevor:Store", "memory" ]))

[<Theory>]
[<InlineData("")>]
[<InlineData("short-salt")>]
[<InlineData("15-characters-xx")>]
let ``research export on needs a salt of 16 characters, named but never printed (AV-079)`` (salt: string) =
    let configured = from [ database; "Aevor:Research:Export", "on"; "Aevor:Research:ExportSalt", salt; yield! reviewer ]
    let problems = Settings.problems configured |> String.concat "\n"

    if salt.Trim().Length >= 16 then
        Assert.Empty problems
    else
        Assert.Contains("AEVOR__RESEARCH__EXPORTSALT", problems)
        Assert.DoesNotContain("do-not-print-me", problems)

        if salt <> "" then
            Assert.DoesNotContain(salt, problems)

[<Fact>]
let ``a configured salt turns export on, so a short one is refused rather than ignored (AV-079)`` () =
    let problems = Settings.problems (from ([ database; "Aevor:Research:ExportSalt", "tooshort" ] @ reviewer))
    Assert.Single problems |> ignore

[<Fact>]
let ``research export off needs no salt, and a long salt is accepted (AV-079)`` () =
    Assert.Empty(Settings.problems (from [ database ]))
    Assert.Empty(Settings.problems (from [ database; "Aevor:Research:ExportSalt", "a-salt-of-sufficient-length"; yield! reviewer ]))

[<Fact>]
let ``a host needs no reviewer, and a half-set one is named but never printed (DF-AEVOR-2026-0019 item 3)`` () =
    let salt = "a-salt-of-sufficient-length"
    // No reviewer at all is a valid host, with export on or off: exports are then structured data only.
    Assert.Empty(Settings.problems (from [ database; "Aevor:Research:ExportSalt", salt ]))
    Assert.Empty(Settings.problems (from [ database ]))
    let noName = Settings.problems (from [ database; "Aevor:Research:ReviewerToken", "test-only-reviewer-token-0123456789abcdef" ]) |> String.concat "\n"
    Assert.Contains("AEVOR__RESEARCH__REVIEWER", noName)
    let shortToken = Settings.problems (from [ database; "Aevor:Research:Reviewer", "Reviewer"; "Aevor:Research:ReviewerToken", "short-token-value" ]) |> String.concat "\n"
    Assert.Contains("AEVOR__RESEARCH__REVIEWERTOKEN", shortToken)
    Assert.DoesNotContain("short-token-value", shortToken)
    Assert.Empty(Settings.problems (from ([ database; "Aevor:Research:ExportSalt", salt ] @ reviewer)))

[<Fact>]
let ``limits must be positive whole numbers, each named by its key (AV-079, AV-082)`` () =
    let problems =
        Settings.problems (from [ database; "Aevor:Limits:PageSize", "abc"; "Aevor:Limits:SeatsPerRoom", "0"; "Aevor:Limits:RoomName", "80" ])

    Assert.Equal(2, problems.Length)
    Assert.Contains(problems, fun p -> p.Contains "Aevor:Limits:PageSize")
    Assert.Contains(problems, fun p -> p.Contains "Aevor:Limits:SeatsPerRoom")
    Assert.DoesNotContain(problems, fun p -> p.Contains "abc")

[<Fact>]
let ``a site root must exist (AV-079, WI-0062)`` () =
    let missing = Path.Combine(Path.GetTempPath(), $"aevor-no-such-{Guid.NewGuid():N}")
    let problems = Settings.problems (from [ database; "Aevor:Site:Root", missing ])
    Assert.Single problems |> ignore
    Assert.Contains("AEVOR__SITE__ROOT", problems.Head)
    Assert.DoesNotContain(missing, problems.Head)
    Assert.Empty(Settings.problems (from [ database; "Aevor:Site:Root", Path.GetTempPath() ]))

[<Fact>]
let ``several missing settings are all reported at once (AV-079)`` () =
    let problems = Settings.problems (from [ "Aevor:Research:Export", "on" ])
    Assert.Equal(2, problems.Length)
