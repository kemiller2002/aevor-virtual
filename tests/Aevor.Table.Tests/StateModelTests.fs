/// The Ordo state model (.echelon/state-model.json, AV-153) against the
/// executable lifecycles in src/Aevor.Table/Lifecycles.fs, in the manner of
/// Chrona's StateModelTests: every state case against every command case. A
/// listed pair must be performed with the named result (accepted); every other
/// pair must be refused with one of the lifecycle's codes (rejected).
module Aevor.Table.Tests.StateModelTests

open System
open System.Text.Json
open Microsoft.FSharp.Reflection
open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Tests

type private Transition = { From: string; Command: string; To: string }

type private Lifecycle =
    { Id: string
      StatesUnion: string
      States: string list
      CommandsUnion: string
      Commands: string list
      Transitions: Transition list
      Refusals: string list }

let private strings (e: JsonElement) =
    e.EnumerateArray() |> Seq.map (fun x -> x.GetString()) |> List.ofSeq

let private lifecycles =
    lazy
        (let doc = JsonDocument.Parse(Repository.read ".echelon/state-model.json")

         doc.RootElement.GetProperty("lifecycles").EnumerateArray()
         |> Seq.map (fun l ->
             { Id = l.GetProperty("id").GetString()
               StatesUnion = l.GetProperty("states").GetProperty("union").GetString()
               States = strings (l.GetProperty("states").GetProperty "cases")
               CommandsUnion = l.GetProperty("commands").GetProperty("union").GetString()
               Commands = strings (l.GetProperty("commands").GetProperty "cases")
               Transitions =
                 l.GetProperty("variants").EnumerateArray()
                 |> Seq.collect (fun v -> v.GetProperty("transitions").EnumerateArray())
                 |> Seq.map (fun t ->
                     { From = t.GetProperty("from").GetString()
                       Command = t.GetProperty("command").GetString()
                       To = t.GetProperty("to").GetString() })
                 |> List.ofSeq
               Refusals = strings (l.GetProperty "refusals") })
         |> List.ofSeq)

let private caseOf (value: obj) =
    (fst (FSharpValue.GetUnionFields(value, value.GetType(), true))).Name

let private caseNames (t: Type) =
    FSharpType.GetUnionCases(t, true) |> Array.map (fun c -> c.Name) |> List.ofArray

let private pile = PileId "deck"
let private seat = SeatId "seat-1"

/// One sample value per state and command case, and the transition function,
/// for each lifecycle the model names.
let private fixtures: Map<string, obj list * obj list * (obj -> obj -> Result<obj, Refusal>)> =
    let wrap (f: 's -> 'c -> Result<'s, Refusal>) =
        fun (s: obj) (c: obj) -> f (s :?> 's) (c :?> 'c) |> Result.map box

    Map.ofList
        [ "room",
          ([ box Open; box Active; box Paused; box Ended ],
           [ box RoomLifecycle.Start; box RoomLifecycle.Pause; box RoomLifecycle.Break; box RoomLifecycle.Resume; box RoomLifecycle.End; box RoomLifecycle.Reopen ],
           wrap RoomLifecycle.transition)
          "seat",
          ([ box Invited; box Occupied; box Disconnected; box Removed ],
           [ box SeatLifecycle.Claim
             box SeatLifecycle.Disconnect
             box SeatLifecycle.Reconnect
             box SeatLifecycle.Recover
             box SeatLifecycle.Remove ],
           wrap SeatLifecycle.transition)
          "card-copy",
          ([ box (InPile pile); box (InHand seat); box InPlay; box (Offered(OfferId "o1")); box RemovedFromPlay ],
           [ box (CardLifecycle.Draw seat)
             box CardLifecycle.Play
             box (CardLifecycle.Discard(PileId "discard"))
             box CardLifecycle.Reveal
             box (CardLifecycle.Offer(OfferId "o1"))
             box (CardLifecycle.Keep seat)
             box (CardLifecycle.Return pile)
             box CardLifecycle.Remove
             box (CardLifecycle.Retrieve seat)
             box (CardLifecycle.Recycle pile) ],
           wrap CardLifecycle.transition)
          "reaction-window",
          ([ box ReactionLifecycle.Open; box ReactionLifecycle.Closed; box ReactionLifecycle.Resolved ],
           [ box ReactionLifecycle.Submit; box ReactionLifecycle.Close; box ReactionLifecycle.Reopen; box ReactionLifecycle.Resolve ],
           wrap ReactionLifecycle.transition) ]

let private unionType (name: string) =
    let assemblies = [ typeof<RoomState>.Assembly; typeof<Refusal>.Assembly ]

    assemblies
    |> List.tryPick (fun a -> a.GetTypes() |> Array.tryFind (fun t -> t.FullName = name))
    |> Option.defaultWith (fun () -> failwith $"union {name} not found")

let lifecycleIds () : obj array seq =
    [ "room"; "seat"; "card-copy"; "reaction-window" ] |> Seq.map (fun id -> [| box id |])

[<Fact>]
let ``the model names exactly the lifecycles the fixtures cover`` () =
    let named = lifecycles.Value |> List.map (fun l -> l.Id) |> List.sort
    Assert.Equal<string list>(fixtures |> Map.keys |> List.ofSeq |> List.sort, named)

[<Theory>]
[<MemberData(nameof lifecycleIds)>]
let ``the model's cases are exactly the unions' cases`` (id: string) =
    let l = lifecycles.Value |> List.find (fun l -> l.Id = id)
    Assert.Equal<string list>(caseNames (unionType l.StatesUnion), l.States)
    Assert.Equal<string list>(caseNames (unionType l.CommandsUnion), l.Commands)
    let states, commands, _ = fixtures[id]
    Assert.Equal<string list>(l.States, states |> List.map caseOf)
    Assert.Equal<string list>(l.Commands, commands |> List.map caseOf)

[<Theory>]
[<MemberData(nameof lifecycleIds)>]
let ``every state against every command is accepted as modelled or refused with a listed code`` (id: string) =
    let l = lifecycles.Value |> List.find (fun l -> l.Id = id)
    let states, commands, transition = fixtures[id]

    for state in states do
        for command in commands do
            let modelled =
                l.Transitions
                |> List.tryFind (fun t -> t.From = caseOf state && t.Command = caseOf command)

            match modelled, transition state command with
            | Some t, Ok next -> Assert.Equal(t.To, caseOf next)
            | Some t, Error refusal ->
                failwith $"{id}: {t.From} --{t.Command}--> {t.To} is modelled but was refused ({refusal.Code})"
            | None, Ok next ->
                failwith $"{id}: {caseOf state} --{caseOf command}--> {caseOf next} was accepted but is not modelled"
            | None, Error refusal -> Assert.Contains(refusal.Code, l.Refusals)
