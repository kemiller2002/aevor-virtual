/// The participant statement (AV-064): served before a seat exists, mirrored
/// word for word in docs/privacy/participant-statement.md, and its checkable
/// claims hold against the host on both stores.
module Aevor.Persistence.Tests.PrivacyStatementTests

open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Server
open Aevor.Tests
open Aevor.Persistence.Tests.Harness

let private statement (device: Device) = decode<Privacy.Statement> (device.Send(HttpMethod.Get, "/api/privacy"))

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``the statement says what is saved, who sees it, how long and how deletion works, before joining (AV-064)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    use stranger = new Device(server)
    let served = statement stranger
    // The host adds one line to the research section: the designated reviewer it is configured with.
    let research = served.Sections |> List.find (fun x -> x.Id = "research")
    Assert.Equal($"The designated reviewer on this host is {TestReviewerName}.", List.last research.Points)

    Assert.Equal(
        Privacy.statement,
        { served with
            Sections = served.Sections |> List.map (fun x -> if x.Id = "research" then { x with Points = List.take (x.Points.Length - 1) x.Points } else x) }
    )

    Assert.Equal<string list>([ "saved"; "who-sees"; "retention"; "deletion"; "research" ], served.Sections |> List.map _.Id)
    Assert.All(served.Sections, fun section -> Assert.NotEmpty(section.Points))

[<Fact>]
let ``the documentation mirrors the served statement word for word (AV-064)`` () =
    let doc = System.IO.File.ReadAllText(System.IO.Path.Combine(Postgres.repository.Value, "docs", "privacy", "participant-statement.md"))
    Assert.Contains($"# {Privacy.statement.Title}", doc)

    for section in Privacy.statement.Sections do
        Assert.Contains($"## {section.Title}", doc)

        for point in section.Points do
            Assert.Contains($"- {point}", doc)

    // And the other way: the page promises nothing the host does not serve.
    // Every bullet and every section heading of the page is the statement's.
    let lines = doc.Split('\n') |> Array.map _.TrimEnd() |> List.ofArray
    let served = Privacy.statement.Sections |> List.collect _.Points
    Assert.Equal<string list>(served, lines |> List.filter _.StartsWith("- ") |> List.map _.Substring(2))
    Assert.Equal<string list>(Privacy.statement.Sections |> List.map _.Title, lines |> List.filter _.StartsWith("## ") |> List.map _.Substring(3))

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``the statement's visibility and deletion claims hold at the table (AV-064)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada"; "Bo" ]
    let ada, bo = players[0], players[1]
    // Private notes: only the author. Flags and debriefs: the author and GMs.
    ada.Command(AddNotebookEntry("ada private note", NoteEntry, [])) |> accepted |> ignore
    ada.Command(RecordConsent { Scopes = [ ShareFlags; ShareDebrief; ShareTiming; ShareInExport ]; Experience = None }) |> accepted |> ignore
    gm.Command EndSession |> accepted |> ignore
    ada.Command(SubmitDebrief "ada debrief text") |> accepted |> ignore
    let bodies (device: Device) = (device.Events Sequence.zero).Body
    Assert.Contains("ada private note", bodies ada)
    Assert.DoesNotContain("ada private note", bodies gm)
    Assert.DoesNotContain("ada private note", bodies bo)
    Assert.Contains("ada debrief text", bodies gm)
    Assert.DoesNotContain("ada debrief text", bodies bo)
    // Deletion belongs to a game master of the room.
    Assert.Equal(403, (bo.Send(HttpMethod.Get, bo.RoomPath "/deletion-scope")).Status)

    // The credential is stored only as a hash.
    match s.Database with
    | Some database ->
        use connection = database.Source.OpenConnection()
        use command = connection.CreateCommand()
        command.CommandText <- "SELECT count(*) FROM aevor.seat_credential WHERE token_hash = @t"
        command.Parameters.AddWithValue("t", ada.Credential) |> ignore
        Assert.Equal(0L, command.ExecuteScalar() :?> int64)
        command.CommandText <- "SELECT count(*) FROM aevor.seat_credential WHERE room_id = @r"
        command.Parameters.AddWithValue("r", (let (RoomId r) = ada.Room in r)) |> ignore
        Assert.True((command.ExecuteScalar() :?> int64) >= 3L)
    | None -> ()

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``the statement says what withdrawal and deletion do, and the host does exactly that (AV-064, AV-068)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada"; "Bo" ]
    let ada, bo = players[0], players[1]
    let research = String.concat " " (Aevor.Server.Privacy.statement.Sections |> List.find (fun x -> x.Id = "research")).Points
    Assert.Contains("does not erase it from the table's record", research)
    Assert.Contains("only deleting the room removes it", research)
    ada.Command(RecordConsent { Scopes = [ ShareDebrief; ShareInExport ]; Experience = None }) |> accepted |> ignore
    gm.Command EndSession |> accepted |> ignore
    ada.Command(SubmitDebrief "withdrawal debrief text") |> accepted |> ignore
    let get (device: Device) path = (device.Send(HttpMethod.Get, device.RoomPath path)).Body
    Assert.Contains("withdrawal debrief text", get gm "/summary")
    // Free text reaches an export only after the designated reviewer approved that version.
    Assert.DoesNotContain("withdrawal debrief text", get gm "/research-export")
    let item =
        decode<ReviewEndpoints.Item list> (gm.Send(HttpMethod.Get, gm.RoomPath "/research-review", bearer = TestReviewerToken)) |> List.exactlyOne

    gm.Send(HttpMethod.Post, gm.RoomPath "/research-review", Codec.encode ({ Text = item.Text; Version = item.Version; Outcome = Approved }: ReviewEndpoints.Decision), bearer = TestReviewerToken)
    |> fun reply -> Assert.Equal(200, reply.Status)

    Assert.Contains("withdrawal debrief text", get gm "/research-export")
    ada.Command(RecordConsent { Scopes = []; Experience = None }) |> accepted |> ignore
    // Reports and exports no longer carry it...
    Assert.DoesNotContain("withdrawal debrief text", get gm "/summary")
    Assert.DoesNotContain("withdrawal debrief text", get gm "/research-export")
    Assert.DoesNotContain("withdrawal debrief text", get gm "/timing")
    // ...the table's record still does, for its author and the game masters only.
    Assert.Contains("withdrawal debrief text", (gm.Events Sequence.zero).Body)
    Assert.Contains("withdrawal debrief text", (ada.Events Sequence.zero).Body)
    Assert.DoesNotContain("withdrawal debrief text", (bo.Events Sequence.zero).Body)

[<Fact>]
let ``the consent text and the recruitment procedure both say 18 or older, and collect no age (DF-AEVOR-2026-0019 item 4)`` () =
    let research = String.concat " " (Privacy.statement.Sections |> List.find (fun x -> x.Id = "research")).Points
    Assert.Contains("18 or older", research)
    Assert.Contains("separate choice", research)
    let root = Postgres.repository.Value
    let recruitment = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "docs", "research", "recruitment.md"))
    Assert.Contains("18 or older", recruitment)
    Assert.Contains("before the invitation", recruitment)
    Assert.Contains("No birth date, age, age range, ID image", recruitment)

[<Fact>]
let ``the statement names the custodian, the 90 days, where exports are kept and the limits of withdrawal (DF-AEVOR-2026-0019 items 7, 8, 5)`` () =
    let research = String.concat " " (Privacy.statement.Sections |> List.find (fun x -> x.Id = "research")).Points
    Assert.Contains("90 days", research)
    Assert.Contains("Kevin Miller is the initial export custodian", research)
    Assert.Contains("named individually", research)
    Assert.Contains("backups expire on their own schedule", research)
    Assert.Contains("cannot be recalled", research)
    Assert.Contains("can reveal that someone declined", research)
    Assert.Contains("every copy (fork)", research)
