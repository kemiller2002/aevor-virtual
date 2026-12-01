module App.Engine.Tests.CreatureTests

// Creatures and groups (AV-038): the compact reference lists only active
// capabilities, by the creature's own and its group's conditions, and a
// group's pooled balance comes from the group's ResourceAdjusted.

open Xunit
open Aevor.Contracts
open Aevor.Engine
open Aevor.Engine.Protocol

let private page = { Origin = "https://example.org"; Path = "/app/"; Query = "?practice"; Hash = "" }
let private start hash = fst (Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard" ], { page with Hash = hash }, None)))
let private send (model: Model) name value = fst (Update.step (Some model) (Event(name, None, Some value, None)))
let private click model name = send model name ""
let private keyed (model: Model) name key = fst (Update.step (Some model) (Event(name, Some key, None, None)))
let private value (model: Model) name = Project.view model |> List.find (fun (k, _) -> k = name) |> snd
let private rows model name = match value model name with | View.Items r -> r | _ -> failwith name
let private field (row: (string * View.Scalar) list) name = match List.find (fst >> (=) name) row |> snd with | View.Text t -> t | other -> failwithf "%A" other

/// The capabilities a reference row shows.
let private shown (row: (string * View.Scalar) list) =
    [ for n in 1..8 do
          if (List.find (fst >> (=) $"skip{n}") row |> snd) = View.Flag false then yield field row $"capability{n}" ]

let private line n event : ProjectedEvent =
    { Sequence = Sequence n; CausedBy = CommandId System.Guid.Empty; Issuer = Some(SeatId "gm"); Audience = Some Table; Event = Some event }

[<Fact>]
let ``AV-038 the reference lists only capabilities that neither the creature's nor its group's conditions suppress`` () =
    let wolf = EntityId "wolf"
    let pack = EntityId "pack"
    let caps = Scripted.capabilities
    let facts conditions =
        Facts.ofEvents (SeatId "gm") ([ line 1L (CreatureAdded(wolf, "Grey wolf", caps)); line 2L (GroupFormed(pack, "Pack", [ wolf ], [ "resolve" ])) ] @ conditions)
    let reference events =
        let m = Model.initial (match Routes.define () with Ok r -> r | Error e -> failwithf "%A" e) page
        rows { m with Facts = facts events } "creatures" |> List.exactlyOne |> shown
    Assert.Equal<string list>([ "Bite: Harms someone within reach."; "Pounce: Closes the distance and knocks a target down."; "Howl: Calls the rest of the pack." ], reference [])
    // The group's condition reaches its member; the creature's own does too.
    Assert.Equal<string list>([ "Bite: Harms someone within reach."; "Howl: Calls the rest of the pack." ], reference [ line 3L (ConditionChanged(pack, "prone", true, Lasting)) ])
    Assert.Equal<string list>([ "Bite: Harms someone within reach." ], reference [ line 3L (ConditionChanged(pack, "prone", true, Lasting)); line 4L (ConditionChanged(wolf, "silenced", true, Lasting)) ])
    Assert.Equal<string list>(reference [], reference [ line 3L (ConditionChanged(pack, "prone", true, Lasting)); line 4L (ConditionChanged(pack, "prone", false, Lasting)) ])

[<Fact>]
let ``AV-038 a game master adds a creature, forms a group with a shared pool, and its balance follows the group's ResourceAdjusted`` () =
    let gm = click (send (send (start "#/create") "sessionName" "Night") "gmName" "Ann") "createRoom"
    let gm = send gm "creatureName" "Grey wolf"
    let gm = click (keyed (keyed gm "pickCapability" "bite") "pickCapability" "pounce") "addCreature"
    let wolf = gm.Facts.Creatures |> List.exactlyOne
    Assert.Equal("Grey wolf", wolf.Name)
    Assert.Equal<string list>([ "bite"; "pounce" ], wolf.Capabilities |> List.map _.Id)
    let (EntityId key) = wolf.Id
    let gm = click (keyed (keyed (send gm "groupName" "Pack") "pickMember" key) "pickPooled" "resolve") "formGroup"
    let group = rows gm "groups" |> List.exactlyOne
    Assert.Equal("Members: Grey wolf.", field group "members")
    Assert.Equal("Shared pool: Resolve, at its starting value.", field group "pool")
    Assert.Equal("In the group Pack.", field (rows gm "creatures" |> List.exactlyOne) "group")
    let gm = click (click gm "rehearseGmKnocksGroupProne") "rehearseGmSpendsPool"
    Assert.Equal<string list>([ "Bite: Harms someone within reach." ], rows gm "creatures" |> List.exactlyOne |> shown)
    Assert.Equal("Shared pool: Resolve 2.", field (rows gm "groups" |> List.exactlyOne) "pool")
    Assert.Contains(gm.Facts.History, fun l -> l.Text = "Pack is now prone.")

[<Fact>]
let ``AV-038 a creature with no name is declined in words, and nothing is sent`` () =
    let gm = click (send (send (start "#/create") "sessionName" "Night") "gmName" "Ann") "createRoom"
    let after = click gm "addCreature"
    Assert.Equal(Declined "Name the creature before adding it.", after.Standing)
    Assert.Empty after.Facts.Creatures

[<Fact>]
let ``AV-042 the history names a possession gained or lost, and a seat it was withheld from sees nothing`` () =
    let card: CardDefinition = { Id = CardDefinitionId "lantern"; Name = "Brass lantern"; CardType = "item"; Effect = ""; Timing = None; Cost = None; Flavor = None; Art = None; TextOnly = false }
    let facts (events: ProjectedEvent list) = Facts.ofEventsWith (fun id -> if id = card.Id then Some card else None) (SeatId "ada") events
    let setup = [ line 1L (CharacterAdded(EntityId "c1", "Mara", Some(SeatId "ada"))) ]
    let given = facts (setup @ [ line 2L (PossessionChanged(EntityId "c1", card.Id, true)) ])
    Assert.Contains($"has {card.Name}", (given.History |> List.head).Text)
    let taken = facts (setup @ [ line 2L (PossessionChanged(EntityId "c1", card.Id, true)); line 3L (PossessionChanged(EntityId "c1", card.Id, false)) ])
    Assert.Contains($"no longer has {card.Name}", (taken.History |> List.head).Text)
    let withheld = facts [ { line 2L (PossessionChanged(EntityId "c1", card.Id, true)) with Event = None; Audience = None; Issuer = None } ]
    Assert.Empty(withheld.History |> List.filter (fun l -> l.Text.Contains "has"))
