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
    { Sequence = Sequence n; CausedBy = CommandId System.Guid.Empty; Issuer = Some(SeatId "gm"); Audience = Some Table; Event = Some event; EventId = None }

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
    // The game master's reference marks what the table has not been shown yet.
    Assert.Equal<string list>([ "Bite: Harms someone within reach. (not yet shown to the table)" ], rows gm "creatures" |> List.exactlyOne |> shown)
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
[<Fact>]
let ``AV-148 the history says a deck list was kept, with its session and rules revision, and only for a seat that received the event`` () =
    let rev = { Package = PackageId "aevor-starter"; Revision = 2 }
    let deck = [ { Card = CardDefinitionId "a"; Copies = 2 }; { Card = CardDefinitionId "b"; Copies = 1 } ]
    let facts events = Facts.ofEvents (SeatId "ada") events
    let own = facts [ line 1L (CharacterAdded(EntityId "c1", "Mara", Some(SeatId "ada"))); line 2L (DeckListSnapshotted(EntityId "c1", "keen-eye", 1, deck, deck, rev)) ]
    Assert.Contains("2 cards, 3 copies (session 1, rules aevor-starter revision 2)", (own.History |> List.head).Text)
    // A seat the host withheld it from receives a bare sequence: no event, no line.
    let withheld = facts [ { line 2L (DeckListSnapshotted(EntityId "c1", "keen-eye", 1, deck, deck, rev)) with Event = None; Audience = None; Issuer = None } ]
    Assert.DoesNotContain(withheld.History, fun l -> l.Text.Contains "deck list")

[<Fact>]
let ``AV-024 a roll row shows the package's degree label only when the roll has one`` () =
    let result degree preset : DiceResult =
        { Roll = RollId "r1"; Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }
          Faces = [ { Sides = 6; Face = 4 }; { Sides = 6; Face = 5 } ]; Modifier = 0; Total = 9; Interpretation = None
          Degree = degree; Preset = preset; Source = ServerSampled; Replaces = None }
    let row degree preset =
        let m = Model.initial (match Routes.define () with Ok r -> r | Error e -> failwithf "%A" e) page
        let facts = Facts.ofEvents (SeatId "gm") [ line 1L (DiceRolled(result degree preset)) ]
        rows { m with Facts = facts } "rolls" |> List.exactlyOne
    let flag (r: (string * View.Scalar) list) name = List.find (fst >> (=) name) r |> snd
    let partial = Some { Id = "partial"; Label = "Success at a cost" }
    let preset = Some { Id = "check"; Rules = { Package = PackageId "p"; Revision = 2 }; DegreeTable = Some "t" }
    Assert.Equal(View.Flag true, flag (row partial preset) "hasDegree")
    Assert.Equal("Degree: Success at a cost", field (row partial preset) "degree")
    Assert.Equal(View.Flag false, flag (row None preset) "hasDegree")
    // A plain roll shows no degree, whatever a stored value says.
    Assert.Equal(View.Flag false, flag (row partial None) "hasDegree")
    Assert.Equal(View.Flag false, flag (row None None) "hasDegree")

let private empty () =
    let m = Model.initial (match Routes.define () with Ok r -> r | Error e -> failwithf "%A" e) page
    m

[<Fact>]
let ``AV-038 a player holds only the capabilities the table was shown; the game master holds all (DF-AEVOR-2026-0020)`` () =
    let wolf = EntityId "wolf"
    let caps = Scripted.capabilities
    let bite = caps |> List.find (fun c -> c.Id = "bite")
    let announced = [ line 1L (CreatureIntroduced(wolf, "Grey wolf")) ]
    let forGm = announced @ [ line 2L (CreatureCapabilitiesSet(wolf, caps)) ]
    let names (viewer: string) events =
        let m = empty ()
        rows { m with Facts = Facts.ofEvents (SeatId viewer) events } "creatures" |> List.exactlyOne |> shown |> List.length
    // A player's projection never carries the GM-only event, so the reference starts empty.
    Assert.Equal(0, names "ada" announced)
    Assert.Equal(caps.Length, names "gm" forGm)
    Assert.Equal(1, names "ada" (announced @ [ line 3L (CapabilityRevealed(wolf, bite)) ]))
    // A reveal after the GM-only event does not list the capability twice.
    Assert.Equal(caps.Length, names "gm" (forGm @ [ line 3L (CapabilityRevealed(wolf, bite)) ]))

[<Fact>]
let ``AV-038 an ended group leaves the reference and its members stay (DF-AEVOR-2026-0020)`` () =
    let wolf, pack = EntityId "wolf", EntityId "pack"
    let events = [ line 1L (CreatureIntroduced(wolf, "Grey wolf")); line 2L (GroupFormed(pack, "Pack", [ wolf ], [ "resolve" ])); line 3L (GroupDisbanded pack) ]
    let m = { empty () with Facts = Facts.ofEvents (SeatId "gm") events }
    Assert.Empty(rows m "groups")
    Assert.Equal(1, (rows m "creatures").Length)
