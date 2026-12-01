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
    Assert.Equal(Privacy.statement, served)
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
