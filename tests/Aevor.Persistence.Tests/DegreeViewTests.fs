/// Degrees of success reach a seat only with the roll they belong to (AV-024,
/// AV-021): a GM-only roll's degree is not in any body another seat reads
/// until the roll is revealed, and the rules a player reads carry the degrees.
module Aevor.Persistence.Tests.DegreeViewTests

open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Server
open Aevor.Tests
open Aevor.Persistence.Tests.Harness

let private twoD6 faces audience =
    RollDice { Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }; Audience = audience; ManualFaces = Some faces; Preset = Some "2d6-check" }

let private table (server: Server) =
    let gm = new Device(server)
    let body = $"""{{"Name":"Degrees","Rules":{Codec.encode Presets.starterR2.Revision}}}"""
    let room = decode<Wire.RoomCreated> (gm.Send(HttpMethod.Post, "/api/rooms", body))
    gm.Room <- room.Room
    gm.Seat <- room.Seat
    gm.Credential <- room.Credential
    let ada = new Device(server)
    join ada room.Room room.Invite "Ada"
    gm.Command StartSession |> accepted |> ignore
    gm, ada

let private degrees (device: Device) =
    (decode<CatchUpResponse> (device.Events Sequence.zero)).Events
    |> List.choose (fun e -> match e.Event with Some(DiceRolled r) -> Some(r.Roll, r.Degree) | _ -> None)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``AV-024 a table roll's degree reaches every seat; a GM-only roll's degree reaches no player until revealed`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, ada = table server
    use gm = gm
    use ada = ada
    gm.Command(twoD6 [ 3; 3 ] Table) |> accepted |> ignore
    gm.Command(twoD6 [ 6; 6 ] GameMasters) |> accepted |> ignore

    let seen (d: Device) = degrees d |> List.choose snd |> List.map _.Id
    Assert.Equal<string list>([ "setback"; "full" ], seen gm)
    Assert.Equal<string list>([ "setback" ], seen ada)
    Assert.DoesNotContain("Full success", String.concat "" ada.Traffic)
    Assert.DoesNotContain("\"full\"", String.concat "" ada.Traffic)

    let hidden = degrees gm |> List.find (fun (_, d) -> d |> Option.exists (fun x -> x.Id = "full")) |> fst
    gm.Command(RevealRoll(hidden, Table)) |> accepted |> ignore
    Assert.Equal<string list>([ "setback"; "full" ], seen ada)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``AV-024 a player reads the package's degrees with its rules`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, ada = table server
    use gm = gm
    use ada = ada
    let served = decode<Wire.RoomRules> (ada.Send(HttpMethod.Get, ada.RoomPath "/rules"))
    Assert.False(served.Complete)
    Assert.Equal<DegreeTable list>(Presets.starterR2.DegreeTables, served.Package.DegreeTables)

let private rollEvents (device: Device) =
    (decode<CatchUpResponse> (device.Events Sequence.zero)).Events
    |> List.choose (fun e -> match e.Event with Some(DiceRolled r) -> Some r | _ -> None)

let private opposedEvents (device: Device) =
    (decode<CatchUpResponse> (device.Events Sequence.zero)).Events
    |> List.choose (fun e -> match e.Event with Some(OpposedResolved r) -> Some r | _ -> None)

let private rollWith preset faces audience =
    RollDice { Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }; Audience = audience; ManualFaces = Some faces; Preset = preset }

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``AV-024 a plain roll and a degree preset with the same faces differ only by the degree, over the wire`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, ada = table server
    use gm = gm
    use ada = ada
    gm.Command(rollWith None [ 4; 5 ] Table) |> accepted |> ignore
    gm.Command(rollWith (Some "2d6-check") [ 4; 5 ] Table) |> accepted |> ignore

    for device in [ gm; ada ] do
        match rollEvents device with
        | [ plain; preset ] ->
            Assert.Equal(plain.Total, preset.Total)
            Assert.Equal<DieFace list>(plain.Faces, preset.Faces)
            Assert.Equal(None, plain.Degree)
            Assert.Equal(None, plain.Preset)
            Assert.Equal(Some "partial", preset.Degree |> Option.map _.Id)
        | other -> failwith $"{other}"

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``AV-024 an opposed outcome carries its degree, and reaches only the seats that can read both rolls`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, ada = table server
    use gm = gm
    use ada = ada
    gm.Command(rollWith (Some "2d6-contest") [ 6; 6 ] Table) |> accepted |> ignore
    ada.Command(rollWith None [ 3; 3 ] Table) |> accepted |> ignore
    gm.Command(rollWith None [ 1; 1 ] GameMasters) |> accepted |> ignore
    let first, second, secret =
        match rollEvents gm with
        | [ a; b; c ] -> a.Roll, b.Roll, c.Roll
        | other -> failwith $"{other}"

    Assert.Equal(None, (rollEvents gm).Head.Degree)
    gm.Command(ResolveOpposed(first, second)) |> accepted |> ignore

    for device in [ gm; ada ] do
        let outcome = opposedEvents device |> List.exactlyOne
        Assert.Equal(6, outcome.Margin)
        Assert.Equal(Some "clear", outcome.Degree |> Option.map _.Id)

    // Against the GM's secret roll the margin is the GM's alone: ada receives nothing, and cannot ask for it.
    let before = ada.Traffic.Length
    gm.Command(ResolveOpposed(second, secret)) |> accepted |> ignore
    Assert.Equal(2, (opposedEvents gm).Length)
    Assert.Equal(1, (opposedEvents ada).Length)
    Assert.DoesNotContain("\"Margin\":4", String.concat "" (ada.Traffic |> List.skip before))
    Assert.True(ada.Command(ResolveOpposed(second, secret)) |> function Rejected r -> r.Code = RejectionCode.invalidInput | _ -> false)
