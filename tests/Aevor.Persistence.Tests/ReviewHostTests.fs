/// The designated reviewer's endpoints and the default export over HTTP
/// (DF-AEVOR-2026-0019 item 3): only the reviewer's token reviews, only text
/// the author agreed to share is readable, and the export carries a passage
/// only after approval of its exact version.
module Aevor.Persistence.Tests.ReviewHostTests

open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Server
open Aevor.Research
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let private get (device: Device) path = device.Send(HttpMethod.Get, device.RoomPath path)
let private review (device: Device) = device.Send(HttpMethod.Get, device.RoomPath "/research-review", bearer = TestReviewerToken)

let private decide (device: Device) (item: ReviewEndpoints.Item) outcome =
    device.Send(
        HttpMethod.Post,
        device.RoomPath "/research-review",
        Codec.encode ({ Text = item.Text; Version = item.Version; Outcome = outcome }: ReviewEndpoints.Decision),
        bearer = TestReviewerToken
    )

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``free text leaves only after the reviewer approves its exact version; an edit removes it (item 3)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada"; "Bo" ]
    let ada, bo = players[0], players[1]
    ada.Command(RecordConsent { Scopes = [ ShareFlags; ShareInExport ]; Experience = None }) |> accepted |> ignore
    ada.Command(FlagFriction Confusion) |> accepted |> ignore

    let flag =
        (decode<CatchUpResponse> (ada.Events Sequence.zero)).Events
        |> List.pick (fun e -> match e.Event with Some(FrictionFlagged(id, _, _, _, _)) -> Some id | _ -> None)

    let words = "Bo held the lantern card face down."
    ada.Command(ExplainFlag(flag, words)) |> accepted |> ignore

    // Default: structured data, no free text.
    Assert.DoesNotContain(words, (get gm "/research-export").Body)

    // Only the reviewer's token reads or decides: no token, a seat credential, a wrong token.
    for bearer in [ ""; gm.Credential; ada.Credential; TestReviewerToken + "x" ] do
        let reply = gm.Send(HttpMethod.Get, gm.RoomPath "/research-review", bearer = bearer)
        Assert.Contains(reply.Status, [ 401 ])

    let listed = review gm
    Assert.Equal(200, listed.Status)
    let items = decode<ReviewEndpoints.Item list> listed
    let item = Assert.Single items
    Assert.Equal(words, item.Content)
    Assert.Equal(Export.pseudonym Server.TestResearchSalt gm.Room ada.Seat, item.Participant)
    Assert.DoesNotContain("Ada", listed.Body)

    Assert.Equal(200, (decide gm item Approved).Status)
    Assert.Contains(words, (get gm "/research-export").Body)

    // The author edits: the old approval no longer applies, and the old version cannot be approved.
    ada.Command(ReviseText(item.Text, "I was unsure whose turn it was.")) |> accepted |> ignore
    let after = (get gm "/research-export").Body
    Assert.DoesNotContain(words, after)
    Assert.DoesNotContain("I was unsure", after)
    let stale = decide gm item Approved
    Assert.Equal(422, stale.Status)
    Assert.Contains(RejectionCode.textVersionStale, stale.Body)
    let fresh = decode<ReviewEndpoints.Item list> (review gm) |> List.exactlyOne
    Assert.Equal(200, (decide gm fresh Approved).Status)
    Assert.Contains("I was unsure whose turn it was.", (get gm "/research-export").Body)

    // Bo declined everything: nothing of Bo's is readable, and no seat can send a review.
    let sneaky =
        bo.Command(ReviewText { Text = item.Text; Version = fresh.Version; Reviewer = "Bo"; Scope = ResearchExportText ShareFlags; Outcome = Approved; At = System.DateTimeOffset.UtcNow })

    match sneaky with
    | Rejected r -> Assert.Equal(RejectionCode.notAuthorized, r.Code)
    | Accepted _ -> failwith "a seat issued a review"

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a host with no reviewer still exports structured data, refuses review with a stated reason, and says so in the statement (item 3)`` (backend: Backend) =
    use s = stores backend
    let words = "Bo held the lantern card face down."
    let room, seat, credential =
        use server = new Server(s)
        let gm, players, _ = table server [ "Ada" ]
        let ada = players[0]
        ada.Command(RecordConsent { Scopes = [ ShareFlags; ShareInExport ]; Experience = None }) |> accepted |> ignore
        ada.Command(FlagFriction Confusion) |> accepted |> ignore

        let flag =
            (decode<CatchUpResponse> (ada.Events Sequence.zero)).Events
            |> List.pick (fun e -> match e.Event with Some(FrictionFlagged(id, _, _, _, _)) -> Some id | _ -> None)

        ada.Command(ExplainFlag(flag, words)) |> accepted |> ignore
        let item = decode<ReviewEndpoints.Item list> (review gm) |> List.exactlyOne
        Assert.Equal(200, (decide gm item Approved).Status)
        Assert.Contains(words, (get gm "/research-export").Body)
        gm.Room, gm.Seat, gm.Credential

    // The same room, now on a host that designates no reviewer (a restart without the setting).
    use bare = new Server(s, reviewer = None)
    use gm = new Device(bare)
    gm.Room <- room
    gm.Seat <- seat
    gm.Credential <- credential
    let exported = get gm "/research-export"
    Assert.Equal(200, exported.Status)
    Assert.DoesNotContain(words, exported.Body)
    Assert.Contains("excluded: no reviewer is designated", exported.Body)
    let refused = review gm
    Assert.Equal(503, refused.Status)
    Assert.Contains("AEVOR.RESEARCH.REVIEWER_UNCONFIGURED", refused.Body)
    Assert.Equal(503, (decide gm { Text = DebriefText gm.Seat; Version = "x"; Participant = ""; Scope = ShareDebrief; Content = ""; Decided = None } Approved).Status)
    let statement = decode<Privacy.Statement> (gm.Send(HttpMethod.Get, "/api/privacy"))
    let research = statement.Sections |> List.find (fun x -> x.Id = "research")
    Assert.Contains("No reviewer is designated on this host", List.last research.Points)
