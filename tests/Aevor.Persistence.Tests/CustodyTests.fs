/// Export custody over HTTP (DF-AEVOR-2026-0019 item 8): real export stays off
/// until the custodian records the destination and backup lifecycle; each export
/// is registered with its expiry; a withdrawal reaches the register. All values
/// are synthetic.
module Aevor.Persistence.Tests.CustodyTests

open System
open System.IO
open System.Net.Http
open System.Text.Json
open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Server
open Aevor.Research
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let private get (device: Device) path = device.Send(HttpMethod.Get, device.RoomPath path)
let private register (device: Device) bearer = device.Send(HttpMethod.Get, "/api/research/register", bearer = bearer)
let private act (device: Device) id (action: RegisterAction) =
    device.Send(HttpMethod.Post, $"/api/research/register/{id}", Codec.encode action, bearer = TestCustodianToken)

let private share = { Scopes = [ ShareFlags; ShareInExport ]; Experience = None }

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``real export is refused with a clear code until the custodian records the destination, the backup lifecycle and the register (item 8)`` (backend: Backend) =
    use s = stores backend
    let cases =
        [ None, [ "ExportDestination"; "BackupLifecycle"; "RegisterPath" ]
          Composition.custodyFrom "synthetic store" "" "" "", [ "BackupLifecycle"; "RegisterPath" ]
          Composition.custodyFrom "synthetic store" "synthetic backups, 35 days" "" "", [ "RegisterPath" ] ]

    for custody, missing in cases do
        use server = new Server(s, custody = custody)
        let gm, players, _ = table server [ "Ada" ]
        players[0].Command(RecordConsent share) |> accepted |> ignore
        let refused = get gm "/research-export"
        Assert.Equal(503, refused.Status)
        Assert.Contains("AEVOR.RESEARCH.EXPORT_DESTINATION_UNRECORDED", refused.Body)
        for name in missing do Assert.Contains(name, refused.Body)
        // Nothing of the participant leaves with the refusal.
        Assert.DoesNotContain(Export.pseudonym Server.TestResearchSalt gm.Room players[0].Seat, refused.Body)
        // Review and summary are not exports and are unaffected.
        Assert.Equal(200, (get gm "/summary").Status)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``an export is registered with its custodian and an expiry 90 days after creation, and the register is the custodian's only (item 8)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, created = table server [ "Ada" ]
    let ada = players[0]
    ada.Command(RecordConsent share) |> accepted |> ignore
    let exported = get gm "/research-export"
    Assert.Equal(200, exported.Status)
    let built = decode<ResearchExport> exported
    Assert.NotEmpty built.ExportId
    // Only the custodian's token reads the register.
    for bearer in [ ""; gm.Credential; ada.Credential; TestCustodianToken + "x" ] do
        Assert.Equal(401, (register gm bearer).Status)
    let listed = register gm TestCustodianToken
    Assert.Equal(200, listed.Status)
    let entries = decode<Custody.Listed list> listed
    let entry = (entries |> List.find (fun l -> l.Entry.ExportId = built.ExportId)).Entry
    Assert.Equal("Kevin Miller", entry.Custodian)
    Assert.Equal(entry.CreatedAt.AddDays 90.0, entry.ExpiresAt)
    Assert.Equal(entry.ExpiresAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ"), built.ExpiresAt)
    Assert.True entry.Location.IsNone
    // The register holds no room id, seat id or participant code.
    let (RoomId room), (SeatId seat) = created.Room, ada.Seat
    Assert.DoesNotContain(room, listed.Body)
    Assert.DoesNotContain(seat, listed.Body)
    Assert.DoesNotContain(Export.pseudonym Server.TestResearchSalt created.Room ada.Seat, listed.Body)
    // The custodian records where it is kept and who else holds it, with a purpose.
    Assert.Equal(200, (act gm built.ExportId (SetLocation "synthetic encrypted project store")).Status)
    Assert.Equal(200, (act gm built.ExportId (AddHolder("Analyst One", "check the coding of flags"))).Status)
    Assert.Equal(422, (act gm built.ExportId (AddHolder("Analyst Two", ""))).Status)
    Assert.Equal(404, (act gm "no-such-export" ConfirmDeletion).Status)
    let after = decode<Custody.Listed list> (register gm TestCustodianToken) |> List.find (fun l -> l.Entry.ExportId = built.ExportId)
    Assert.Equal(Some "synthetic encrypted project store", after.Entry.Location)
    Assert.Equal(1, after.Entry.Holders.Length)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a withdrawal marks the exports that hold the participant and the outcome is recorded (item 8)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada"; "Bo" ]
    let ada, bo = players[0], players[1]
    ada.Command(RecordConsent share) |> accepted |> ignore
    bo.Command(RecordConsent share) |> accepted |> ignore
    let first = (decode<ResearchExport> (get gm "/research-export")).ExportId
    // Ada withdraws, then a second export is made without her.
    ada.Command(RecordConsent { Scopes = []; Experience = None }) |> accepted |> ignore
    let second = (decode<ResearchExport> (get gm "/research-export")).ExportId
    let entries = decode<Custody.Listed list> (register gm TestCustodianToken) |> List.map _.Entry
    let reached = entries |> List.filter (fun e -> not e.Withdrawals.IsEmpty) |> List.map _.ExportId
    Assert.Equal<string list>([ first ], reached)
    Assert.DoesNotContain(second, reached)
    let pending = (entries |> List.find (fun e -> e.ExportId = first)).Withdrawals |> List.exactlyOne
    Assert.True pending.Outcome.IsNone
    // The custodian deletes or regenerates the copy and records the outcome.
    Assert.Equal(200, (act gm first (RecordWithdrawalOutcome(pending.Key, Regenerated))).Status)
    let resolved = decode<Custody.Listed list> (register gm TestCustodianToken) |> List.map _.Entry |> List.find (fun e -> e.ExportId = first)
    Assert.True((List.exactlyOne resolved.Withdrawals).Outcome.IsSome)

[<Fact>]
let ``a host with no custodian token has no register endpoint (item 8)`` () =
    use s = stores Memory
    let custody = Composition.custodyFrom "synthetic store" "synthetic backups" (Path.Combine(Path.GetTempPath(), $"aevor-register-{Guid.NewGuid():N}.json")) ""
    use server = new Server(s, custody = custody)
    let gm, _, _ = table server [ "Ada" ]
    Assert.Equal(404, (register gm TestCustodianToken).Status)
