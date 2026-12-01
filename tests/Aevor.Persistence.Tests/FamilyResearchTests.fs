/// Research reads across a fork family over HTTP and PostgreSQL
/// (DF-AEVOR-2026-0019 items 5, 6 and 9): consent is read from every member when
/// a report is produced, and the export names its lineage with opaque codes.
module Aevor.Persistence.Tests.FamilyResearchTests

open System
open System.Net.Http
open System.Text.Json
open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Server
open Aevor.Research
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let private run a = Async.RunSynchronously a

let private postgres (test: unit -> unit) =
    match Postgres.connection with
    | None -> Assert.False(Postgres.required, "AEVOR_REQUIRE_POSTGRES is set but AEVOR_TEST_DATABASE is not")
    | Some _ -> test ()

let private export (device: Device) = device.Send(HttpMethod.Get, device.RoomPath "/research-export")

/// The export's own JSON document (the response wraps it with the CSVs and the dictionary).
let private document (reply: Reply) = JsonDocument.Parse((decode<ResearchExport> reply).Json).RootElement

/// What a seat inherited from the parent does in a fork: a consent event recorded
/// in the fork under the inherited seat id (the host has no path yet for a person to
/// act as an inherited seat, so the test records the event the way the store would).
let private recordInFork (s: Stores) (room: RoomId) (seat: SeatId) (consent: ResearchConsent) =
    let current = (s.Events.ReadAfter room Sequence.zero |> run |> List.last).Sequence

    let envelope: CommandEnvelope =
        { CommandId = CommandId(Guid.NewGuid()); Room = room; Issuer = seat; CredentialGeneration = 1; BasedOn = current; Command = RecordConsent consent }

    match s.Events.Append room current envelope [ SeatsAndGameMasters(set [ seat ]), ConsentRecorded(seat, consent) ] |> run with
    | Committed _ -> ()
    | other -> failwith $"{other}"

[<Fact>]
let ``a withdrawal recorded in a fork removes the participant from the parent's export, and each export names its lineage with opaque codes (items 5, 9)`` () =
    postgres (fun () ->
        use s = stores Postgres
        use server = new Server(s)
        let gm, players, created = table server [ "Ada" ]
        let ada = players[0]
        ada.Command(RecordConsent { Scopes = [ ShareFlags; ShareInExport ]; Experience = None }) |> accepted |> ignore
        ada.Command(FlagFriction Confusion) |> accepted |> ignore
        let boundary = (gm.Command(roll GameMasters) |> accepted).Last
        let forked = decode<Wire.RoomForked> (gm.Send(HttpMethod.Post, gm.RoomPath "/forks", Codec.encode ({ At = boundary; Change = "one fewer card"; Rules = None }: Wire.Fork)))
        let adaCode = Export.pseudonym Server.TestResearchSalt created.Room ada.Seat

        let before = export gm
        Assert.Equal(200, before.Status)
        Assert.Contains(adaCode, before.Body)
        let lineage = (document before).GetProperty("lineage")
        Assert.Equal(JsonValueKind.Null, lineage.GetProperty("parent").ValueKind)

        // The fork's own export (its GM), made first, shows the family and its parent, and no room id.
        use forkGm = new Device(server)
        forkGm.Room <- forked.Room
        forkGm.Credential <- forked.Credential
        forkGm.Seat <- forked.Seat
        let fork = export forkGm
        Assert.Equal(200, fork.Status)
        let child = (document fork).GetProperty("lineage")
        Assert.Equal(lineage.GetProperty("family").GetString(), child.GetProperty("family").GetString())
        Assert.Equal(lineage.GetProperty("branch").GetString(), child.GetProperty("parent").GetString())
        Assert.Equal(Sequence.value boundary, child.GetProperty("boundary").GetInt64())
        let (RoomId parentId), (RoomId forkId) = created.Room, forked.Room
        Assert.DoesNotContain(parentId, child.GetRawText())
        Assert.DoesNotContain(forkId, child.GetRawText())

        // Ada withdraws in the fork. The parent's export, produced afterwards, no longer carries her.
        recordInFork s forked.Room ada.Seat { Scopes = []; Experience = None }
        let after = export gm
        Assert.Equal(200, after.Status)
        Assert.DoesNotContain(adaCode, after.Body)
        // Her flag is hidden from the parent's summary too: every report reads the family's consent.
        let summary = gm.Send(HttpMethod.Get, gm.RoomPath "/summary")
        Assert.Equal(0, JsonDocument.Parse(summary.Body).RootElement.GetProperty("Flags").GetArrayLength()))
