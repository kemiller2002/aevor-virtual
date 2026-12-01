/// The portable, encrypted recovery file (AV-130).
module Aevor.Persistence.Tests.RecoveryFileTests

open System.Net.Http
open System.Text.Json.Nodes
open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Persistence
open Aevor.Server
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let private run a = Async.RunSynchronously a
let private passphrase = "correct horse battery staple"

let private sample () =
    JsonNode.Parse(
        """{"room":[{"room_id":"r","rules_package":"aevor-starter","rules_revision":1,"last_sequence":1}],
            "room_event":[{"room_id":"r","sequence":1,"payload":"Ace of Knives"}],"command_receipt":[],"room_checkpoint":[]}"""
    )
    :?> JsonObject

[<Fact>]
let ``a sealed file hides its contents and opens only with the passphrase, unaltered`` () =
    let file = RecoveryFile.seal passphrase (RoomId "r") (sample ()) |> Result.defaultWith failwith
    Assert.DoesNotContain("Ace of Knives", file)

    match RecoveryFile.unseal passphrase file with
    | Ok(room, rules, rows) ->
        Assert.Equal("r", room)
        Assert.Equal({ Package = PackageId "aevor-starter"; Revision = 1 }, rules)
        Assert.Equal(Ok(), RecoveryFile.complete room rows)
    | Error e -> failwith e

    Assert.True((RecoveryFile.unseal "wrong passphrase!!" file).IsError)
    let tampered = file.Replace("\"ciphertext\":\"", "\"ciphertext\":\"AAAA")
    Assert.True((RecoveryFile.unseal passphrase tampered).IsError)
    Assert.True((RecoveryFile.seal "short" (RoomId "r") (sample ())).IsError)

[<Fact>]
let ``an incomplete history is refused`` () =
    let rows = sample ()
    let room = rows["room"].AsArray()[0] :?> JsonObject
    room["last_sequence"] <- JsonValue.Create 2L
    Assert.True((RecoveryFile.complete "r" rows).IsError)

[<Fact>]
let ``a GM exports a room, and a new server recreates it with fresh access (AV-130)`` () =
    match Postgres.connection with
    | None -> Assert.False(Postgres.required, "AEVOR_REQUIRE_POSTGRES is set but AEVOR_TEST_DATABASE is not")
    | Some _ ->
        use original = stores Postgres
        let file, before, oldCredentials =
            use server = new Server(original)
            let gm, players, created = table server [ "Ada" ]
            let ada = players[0]
            ada.Command TestRules.personalDraw |> accepted |> ignore
            gm.Command PauseSession |> accepted |> ignore
            let body = Codec.encode ({ Passphrase = passphrase }: Wire.RecoveryFileRequest)
            Assert.Equal(403, ada.Send(HttpMethod.Post, ada.RoomPath "/recovery-file", body).Status)
            let reply = gm.Send(HttpMethod.Post, gm.RoomPath "/recovery-file", body)
            let file = (decode<Wire.RecoveryFile> reply).File

            for secret in [ gm.Credential; ada.Credential; created.Invite; "personal:"; "universal-" ] do
                Assert.DoesNotContain(secret, file)

            file, Checkpoints.load Checkpoints.none original.Events created.Room |> run, [ gm.Credential; ada.Credential ]

        // Disaster: a new database and server.
        use fresh = stores Postgres
        use server = new Server(fresh)
        use importer = new Device(server)
        let wrong = importer.Send(HttpMethod.Post, "/api/recovery-files", Codec.encode ({ File = file; Passphrase = "not the passphrase" }: Wire.ImportRecoveryFile))
        Assert.Equal(422, wrong.Status)
        let recovered = decode<Wire.RoomRecovered> (importer.Send(HttpMethod.Post, "/api/recovery-files", Codec.encode ({ File = file; Passphrase = passphrase }: Wire.ImportRecoveryFile)))
        let after = Checkpoints.load Checkpoints.none fresh.Events recovered.Room |> run
        Assert.Equal({ before with Room = Some recovered.Room }, after)

        use gm = new Device(server)
        gm.Room <- recovered.Room
        gm.Credential <- recovered.Credential
        gm.Command ResumeSession |> accepted |> ignore

        // No old credential works; players return through fresh recovery codes.
        for old in oldCredentials do
            use device = new Device(server)
            device.Room <- recovered.Room
            device.Credential <- old
            Assert.Equal(401, (device.Events Sequence.zero).Status)

        use late = new Device(server)
        join late recovered.Room recovered.Invite "Late"
        Assert.Equal(200, (late.Events Sequence.zero).Status)
