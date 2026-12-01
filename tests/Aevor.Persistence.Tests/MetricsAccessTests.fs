/// /api/metrics is restricted in the host itself (OWNER-2026-12-01-01,
/// AV-078): off without a configured operator token, and with one it needs
/// that token, compared in constant time, and says nothing to anyone else.
module Aevor.Persistence.Tests.MetricsAccessTests

open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Server
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let private metrics (device: Device) (bearer: string option) =
    match bearer with
    | Some token -> device.Send(HttpMethod.Get, "/api/metrics", bearer = token)
    | None -> device.Send(HttpMethod.Get, "/api/metrics", bearer = "")

[<Fact>]
let ``with no token configured the endpoint is off: 404 for everyone, even a seat or the would-be token`` () =
    use s = stores Memory
    use server = new Server(s, metricsToken = None)
    let gm, _, _ = table server [ "Ada" ]

    for bearer in [ None; Some gm.Credential; Some TestMetricsToken ] do
        let reply = metrics gm bearer
        Assert.Equal(404, reply.Status)
        Assert.Equal("", reply.Body)

[<Fact>]
let ``with a token configured, no token or a wrong one is 401 with no detail, and the right one is 200`` () =
    use s = stores Memory
    use server = new Server(s)
    let gm, _, _ = table server [ "Ada" ]

    let wrong =
        [ None
          Some "wrong-token"
          Some(TestMetricsToken + "x")
          Some(TestMetricsToken.Substring(1))
          Some gm.Credential ]

    for bearer in wrong do
        let reply = metrics gm bearer
        Assert.Equal(401, reply.Status)
        Assert.Equal("", reply.Body)

    let ok = gm.Metrics()
    Assert.Equal(200, ok.Status)
    Assert.True((decode<Map<string, int64>> ok).ContainsKey "room created")
    // The token is never echoed or logged.
    Assert.DoesNotContain(TestMetricsToken, ok.Body)
    Assert.DoesNotContain(TestMetricsToken, String.concat "\n" server.Logs)

[<Fact>]
let ``health stays public while metrics are restricted`` () =
    use s = stores Memory
    use server = new Server(s)
    let gm, _, _ = table server [ "Ada" ]
    gm.Credential <- ""
    Assert.Equal(200, (gm.Send(HttpMethod.Get, "/health")).Status)

let private from (pairs: (string * string) list) (key: string) =
    pairs |> List.tryFind (fun (k, _) -> k = key) |> Option.map snd |> Option.defaultValue ""

let private database = "Aevor:Database", "Host=db;Password=do-not-print-me"

[<Theory>]
[<InlineData("")>]
[<InlineData("   ")>]
[<InlineData("0123456789abcdef0123456789abcdef")>]
[<InlineData("  0123456789abcdef0123456789abcdef  ")>]
let ``an unset or long enough token is accepted`` (token: string) =
    Assert.Empty(Settings.problems (from [ database; "Aevor:Operations:MetricsToken", token ]))

[<Theory>]
[<InlineData("tiny-token-9")>]
[<InlineData("0123456789abcdef0123456789abcde")>]
let ``a token shorter than 32 characters is refused, naming the key and never the value`` (token: string) =
    let problems = Settings.problems (from [ database; "Aevor:Operations:MetricsToken", token ])
    let text = String.concat "\n" problems
    Assert.Single problems |> ignore
    Assert.Contains("Aevor:Operations:MetricsToken", text)
    Assert.Contains("AEVOR__OPERATIONS__METRICSTOKEN", text)
    Assert.DoesNotContain(token, text)
    Assert.DoesNotContain("do-not-print-me", text)
