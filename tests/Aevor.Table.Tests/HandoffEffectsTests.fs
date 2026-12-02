module Aevor.Table.Tests.HandoffEffectsTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Table.Tests.Harness

let private effects =
    { Handoff = HandoffId "h1"
      Policy = { Injuries = Carry; Resources = []; Consequences = Carry }
      Characters =
        [ { Character = EntityId "c1"
            Injuries =
              [ { Injury = { Id = "inj:c1:wounded"; Condition = "wounded" }; Action = Carry; Becomes = Some "wounded" }
                { Injury = { Id = "inj:c1:dazed"; Condition = "dazed" }; Action = Expire; Becomes = None } ]
            Resources = [] } ]
      Consequences = [] }

[<Fact>]
let ``recorded and applied handoff effects fold into the state; only injuries that carry keep their identity (AV-042)`` () =
    let events = startedOn itemful.Revision [ ada ]
    let recorded = appendEvents events gm [ GameMasters, HandoffEffectsRecorded effects ]
    Assert.Equal(effects, (state recorded).HandoffEffects[effects.Handoff])
    Assert.Equal(None, (state recorded).EffectsApplied)
    let applied = appendEvents recorded gm [ GameMasters, HandoffEffectsApplied effects ]
    Assert.Equal(Some effects.Handoff, (state applied).EffectsApplied)
    Assert.Equal<(string * (EntityId * string)) list>([ "inj:c1:wounded", (EntityId "c1", "wounded") ], (state applied).CarriedInjuries |> Map.toList)

[<Fact>]
let ``the host-only effects command is not decided yet by any seat until the feature PR (AV-042)`` () =
    let events = startedOn itemful.Revision [ ada ]
    Assert.True(run events gm (ApplyHandoffEffects effects) |> Result.isError)

// -- The package's policy applied to a real table (AV-042) -------------------

let private coin = CardDefinitionId "universal-4"

let private tableWith (revision: PackageRevision) =
    let events = startedOn revision [ ada; ben ]
    let events = step events gm (AddCharacter("Mara", Some ada))
    let events = step events gm (AddCharacter("Tomas", Some ben))
    let s = state events
    let by seat = s.Characters.Values |> Seq.find (fun c -> c.Owner = Some seat) |> _.Id
    events, by ada, by ben

/// Mara is wounded and has spent Resolve; an outcome is open for the table and an optional effect is open for Ben only.
let private played revision =
    let events, a, b = tableWith revision
    let events = step events gm (SetCondition(a, "wounded", true, Lasting))
    let events = step events gm (SetCondition(a, "winded", true, UntilEndOfExchange))
    let events = step events gm (AdjustResource(a, "resolve", -2))
    let events = step events gm (RaiseChoice(UnresolvedOutcome, "The ferryman remembers.", None, None))
    let events = step events gm (RaiseChoice(OptionalEffect, "Tomas may call in a favour.", None, Some ben))
    events, a, b

let private commit events entities =
    let after = step events gm (CommitHandoff entities)
    let s = state after
    after, (s.Handoffs.Values |> Seq.exactlyOne).Handoff.Id, s.HandoffEffects |> Map.toList |> List.tryHead |> Option.map snd

[<Fact>]
let ``a package without a policy records no effects, only possessions (AV-042)`` () =
    let events, a, _ = tableWith itemful.Revision
    let after = step events gm (CommitHandoff [ a ])
    Assert.Empty((state after).HandoffEffects)
    Assert.Equal(1, added events after |> List.length)

[<Fact>]
let ``the package's policy decides each type: a lasting injury keeps its identity and condition, Resolve takes the package value, consequences keep their scope (AV-042)`` () =
    let events, a, b = played carrying.Revision
    let after, id, effects = commit events [ a; b ]
    let effects = Option.get effects
    Assert.Equal(id, effects.Handoff)
    let mara = effects.Characters |> List.find (fun c -> c.Character = a)
    // Only the lasting condition travels; the one that lapses with the exchange does not.
    Assert.Equal<InjuryEffect list>([ { Injury = { Id = $"inj:{let (EntityId e) = a in e}:wounded"; Condition = "wounded" }; Action = Carry; Becomes = Some "wounded" } ], mara.Injuries)
    let resolve = mara.Resources |> List.find (fun r -> r.Resource = "resolve")
    Assert.Equal(1, resolve.Before)
    Assert.Equal(3, resolve.After) // the starter's starting value
    Assert.Equal(Reset, resolve.Action)
    let open' = effects.Consequences |> List.find (fun k -> k.Text.StartsWith "The ferryman")
    Assert.Equal(ScopeTable, open'.Scope)
    let private' = effects.Consequences |> List.find (fun k -> k.Text.StartsWith "Tomas")
    Assert.Equal(ScopeOwnersOf [ b ], private'.Scope)
    Assert.Equal(GameMasters, (added events after |> List.find (fun e -> match e.Event with HandoffEffectsRecorded _ -> true | _ -> false)).Audience)

[<Fact>]
let ``a private consequence is left behind when its character is not handed on (AV-042)`` () =
    let events, a, _ = played carrying.Revision
    let _, _, effects = commit events [ a ]
    Assert.Equal<string list>([ "The ferryman remembers." ], (Option.get effects).Consequences |> List.map _.Text)

[<Fact>]
let ``transform, reset and expire policies change what is carried (AV-042)`` () =
    let events, a, _ = played carrying.Revision
    let s = state events
    let under action = { carrying with Handoff = Some { Injuries = action; Resources = [ { Resource = "resolve"; Action = Carry } ]; Consequences = action } }
    let effects action = HandoffEffectsRules.compute (under action) s (HandoffId "h") [ s.Characters[a] ] |> Option.get
    let transformed = effects (Transform "scar")
    Assert.Equal(Some "scar", transformed.Characters.Head.Injuries.Head.Becomes)
    Assert.Equal(Some "scar: The ferryman remembers.", transformed.Consequences.Head.Becomes)
    for action in [ Reset; Expire ] do
        let e = effects action
        Assert.Equal(None, e.Characters.Head.Injuries.Head.Becomes)
        Assert.Equal(None, e.Consequences.Head.Becomes)
    // Carry keeps the value as it is, within the package's bounds.
    Assert.Equal(1, (transformed.Characters.Head.Resources |> List.find (fun r -> r.Resource = "resolve")).After)

[<Fact>]
let ``the preview is the very effects the commit records (AV-042)`` () =
    let events, a, b = played carrying.Revision
    let s = state events
    let shown = HandoffDecisions.preview (fun r -> if r = carrying.Revision then Some carrying else None) s gm room [ a; b ] |> ok
    let _, _, recorded = commit events [ a; b ]
    Assert.Equal(recorded |> Option.map (fun e -> { e with Handoff = HandoffId "preview" }), shown.Effects)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (HandoffDecisions.preview (fun _ -> Some carrying) s ada room [ a ] |> Result.map ignore))

let private roomN1 (events: EventEnvelope list) (handoff: Handoff) (effects: HandoffEffects option) =
    let created = step [] gm (CreateRoom("Night two", carrying.Revision, None))
    let init = step created gm (InitializeFromHandoff handoff)
    match effects with
    | Some e -> init, step init gm (ApplyHandoffEffects e)
    | None -> init, init

[<Fact>]
let ``the next room applies the effects once: the injury under its identity, Resolve at the package value, consequences under their scope (AV-042)`` () =
    let events, a, b = played carrying.Revision
    let after, id, effects = commit events [ a; b ]
    let handoff = (state after).Handoffs[id].Handoff
    let init, applied = roomN1 events handoff effects
    let s = state applied
    Assert.Equal(Some id, s.EffectsApplied)
    Assert.Contains("wounded", s.Characters[a].Conditions.Keys)
    Assert.Equal(Lasting, s.Characters[a].Conditions["wounded"])
    Assert.Equal(3, s.Characters[a].Resources["resolve"])
    Assert.Equal<(string * (EntityId * string)) list>([ $"inj:{let (EntityId e) = a in e}:wounded", (a, "wounded") ], s.CarriedInjuries |> Map.toList)
    // The open outcome is the table's again; nothing private was raised for a seat that is not carried.
    let raised = added init applied |> List.choose (fun e -> match e.Event with ChoiceRaised(_, _, text, _, _, _) -> Some(text, e.Audience) | _ -> None)
    Assert.Equal<(string * Audience) list>([ "The ferryman remembers.", Table; "Tomas may call in a favour.", GameMasters ], raised |> List.sortBy fst |> List.rev |> List.rev)
    // A retry, or a second application, grants nothing twice.
    Assert.Equal(RejectionCode.handoffUnavailable, refusalCode (run applied gm (ApplyHandoffEffects (Option.get effects))))
    Assert.Equal(3, (state applied).Characters[a].Resources["resolve"])

[<Fact>]
let ``effects are applied only to the room started from that handoff (AV-042)`` () =
    let events, a, _ = played carrying.Revision
    let _, _, effects = commit events [ a ]
    let fresh = step [] gm (CreateRoom("Elsewhere", carrying.Revision, None))
    Assert.Equal(RejectionCode.handoffUnavailable, refusalCode (run fresh gm (ApplyHandoffEffects (Option.get effects))))
    let events2, a2, _ = played carrying.Revision
    let after2, id2, effects2 = commit events2 [ a2 ]
    let handoff = (state after2).Handoffs[id2].Handoff
    let init = step (step [] gm (CreateRoom("Night two", carrying.Revision, None))) gm (InitializeFromHandoff handoff)
    Assert.Equal(RejectionCode.handoffUnavailable, refusalCode (run init gm (ApplyHandoffEffects { Option.get effects with Handoff = HandoffId "another" })))
