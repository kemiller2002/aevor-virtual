module Aevor.Session.Tests.CodecTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Session
open Aevor.Session.Tests.Fixture
open Aevor.Tests

let private roundTrip<'T when 'T: equality> (value: 'T) =
    match Codec.decode<'T> (Codec.encode value) with
    | Ok back -> Assert.Equal<'T>(value, back)
    | Error problem -> failwith problem

[<Fact>]
let ``events, outcomes and authoritative state survive the codec exactly (AV-080, AV-121)`` () =
    let h = started ()
    submit h (envelope ada (roll (Seats(set [ ada ])))) |> ignore
    submit h (envelope ada TestRules.personalDraw) |> ignore
    let stored = events h
    roundTrip stored
    roundTrip (Decider.fold stored)
    roundTrip (submit h (envelope ada PauseSession))
    roundTrip (DrawCards(Some "refill", PileId "deck", 2))

[<Fact>]
let ``the wire shape is adjacently tagged with named fields`` () =
    Assert.Equal("""{"kind":"DrawCards","fields":{"rule":null,"source":"p","count":2}}""", Codec.encode (DrawCards(None, PileId "p", 2)))
    Assert.Equal("\"StartSession\"", Codec.encode StartSession)
    Assert.Equal("\"room-1\"", Codec.encode room)

[<Fact>]
let ``an undecodable document is an error that names no content`` () =
    match Codec.decode<RoomEvent> """{"kind":"CardMoved","fields":{"secret":"Ace of Knives"}}""" with
    | Ok _ -> failwith "decoded"
    | Error problem -> Assert.DoesNotContain("Ace of Knives", problem)

[<Fact>]
let ``the GM's display name travels on CreateRoom and GameMasterNamed (AV-001, WI-0061)`` () =
    let rules = { Package = PackageId "p"; Revision = 1 }
    Assert.Equal(
        """{"kind":"CreateRoom","fields":{"name":"Night one","rules":{"Package":"p","Revision":1},"gameMaster":"Mara"}}""",
        Codec.encode (CreateRoom("Night one", rules, Some "Mara"))
    )
    roundTrip (CreateRoom("Night one", rules, None))
    Assert.Equal("""{"kind":"GameMasterNamed","fields":{"seat":"gm","displayName":"Mara"}}""", Codec.encode (GameMasterNamed(SeatId "gm", "Mara")))
    roundTrip (GameMasterNamed(SeatId "gm", "Mara"))

[<Fact>]
let ``turn, creature and group commands and events have a stable wire shape (AV-037, AV-038)`` () =
    let encounter = EncounterId "e1"
    let mara, wolf = EntityId "mara", EntityId "wolf"
    let bite = { Id = "bite"; Label = "Bite"; Summary = "2 harm"; SuppressedBy = [ "muzzled" ] }
    Assert.Equal("""{"kind":"SetTurnOrder","fields":{"Item1":"e1","order":["wolf","mara"]}}""", Codec.encode (SetTurnOrder(encounter, [ wolf; mara ])))
    Assert.Equal("""{"kind":"EndTurn","fields":{"Item1":"e1","narration":"I bar the door."}}""", Codec.encode (EndTurn(encounter, Some "I bar the door.")))
    Assert.Equal("""{"kind":"AddCreature","fields":{"name":"Wolf","capabilities":["bite"]}}""", Codec.encode (AddCreature("Wolf", [ "bite" ])))
    Assert.Equal("""{"kind":"FormGroup","fields":{"name":"Pack","members":["wolf"],"pooled":["resolve"]}}""", Codec.encode (FormGroup("Pack", [ wolf ], [ "resolve" ])))

    for event in
        [ TurnOrderSet(encounter, [ wolf; mara ])
          TurnStarted(encounter, wolf, Some(System.DateTimeOffset(2026, 12, 1, 20, 0, 30, System.TimeSpan.Zero)), Some "What does it want?")
          TurnEnded(encounter, wolf, None, true)
          CreatureAdded(wolf, "Wolf", [ bite ])
          GroupFormed(EntityId "pack", "Pack", [ wolf ], [ "resolve" ]) ] do
        roundTrip event

    Assert.Equal(
        """{"kind":"CreatureAdded","fields":{"Item1":"wolf","name":"Wolf","capabilities":[{"Id":"bite","Label":"Bite","Summary":"2 harm","SuppressedBy":["muzzled"]}]}}""",
        Codec.encode (CreatureAdded(wolf, "Wolf", [ bite ]))
    )

[<Fact>]
let ``creature introduction, capability reveal and group ending have a stable wire shape (DF-AEVOR-2026-0020)`` () =
    let wolf, pack = EntityId "wolf", EntityId "pack"
    let bite = { Id = "bite"; Label = "Bite"; Summary = "2 harm"; SuppressedBy = [ "muzzled" ] }
    Assert.Equal("""{"kind":"RevealCapability","fields":{"entity":"wolf","capability":"bite"}}""", Codec.encode (RevealCapability(wolf, "bite")))
    Assert.Equal("""{"kind":"DisbandGroup","fields":{"group":"pack"}}""", Codec.encode (DisbandGroup pack))
    Assert.Equal("""{"kind":"RemoveFromGroup","fields":{"group":"pack","removed":"wolf"}}""", Codec.encode (RemoveFromGroup(pack, wolf)))
    Assert.Equal("""{"kind":"CreatureIntroduced","fields":{"Item1":"wolf","name":"Wolf"}}""", Codec.encode (CreatureIntroduced(wolf, "Wolf")))

    for event in
        [ CreatureIntroduced(wolf, "Wolf")
          CreatureCapabilitiesSet(wolf, [ bite ])
          CapabilityRevealed(wolf, bite)
          GroupDisbanded pack
          GroupMemberRemoved(pack, wolf) ] do
        roundTrip event

    for command in [ RevealCapability(wolf, "bite"); DisbandGroup pack; RemoveFromGroup(pack, wolf) ] do
        roundTrip command

[<Fact>]
let ``leaving a group and showing selected seats a capability have a stable wire shape (DF-AEVOR-2026-0020)`` () =
    let wolf, pack = EntityId "wolf", EntityId "pack"
    Assert.Equal("""{"kind":"LeaveGroup","fields":{"group":"pack","entity":"wolf"}}""", Codec.encode (LeaveGroup(pack, wolf)))
    roundTrip (LeaveGroup(pack, wolf))
    roundTrip (RevealCapabilityTo(wolf, "bite", set [ SeatId "ada" ]))
    Assert.Equal({ PlayersMayLeave = false }, GroupPolicy.established)

[<Fact>]
let ``a capability is active unless an active condition suppresses it; packages default to conversational order (AV-037, AV-038)`` () =
    let bite = { Id = "bite"; Label = "Bite"; Summary = "2 harm"; SuppressedBy = [ "muzzled" ] }
    Assert.True(Capability.isActive Set.empty bite)
    Assert.True(Capability.isActive (set [ "prone" ]) bite)
    Assert.False(Capability.isActive (set [ "muzzled" ]) bite)
    Assert.Equal(TurnPolicy.conversational, Aevor.Rules.Presets.starter.Settings.Turns)
    Assert.Equal(Conversational, TurnPolicy.conversational.Order)

[<Fact>]
let ``experiment commands and events survive the codec (AV-068, AV-071, AV-140, AV-141, AV-151)`` () =
    let rev = { Package = PackageId "starter"; Revision = 2 }
    let passage = { Kind = RulePassage; Reference = "rules/3.2"; Revision = rev; Text = "A reaction may be played once." }
    let consent = { Scopes = [ ShareFlags; ShareTiming ]; Experience = Some Newcomer }

    for command in
        [ RecordConsent consent
          RecordConsent { Scopes = []; Experience = None }
          FlagUncertainty(passage, "Once per roll.")
          DeclareBlindPlaytest "packet-1.0"
          RecordAuthorAssistance "Explained the Resolve rule."
          ObserveDecision("choose card", Some 40)
          ObserveDecision("choose card", None)
          FlagFriction RuleLookup
          FlagFriction AutomatedOperation
          FlagFriction CumbersomeOnPaper ] do
        roundTrip command

    for event in
        [ ConsentRecorded(ada, consent)
          FlagLinked(FlagId "f1", Sequence 7L)
          UncertaintyFlagged(FlagId "f2", gm, passage, RulingId "r1", { Encounter = None; Exchange = None })
          BlindPlaytestDeclared "packet-1.0"
          AuthorAssisted(gm, "Explained the Resolve rule.")
          DecisionObserved(ada, "choose card", Some 40)
          DecisionObserved(ada, "choose card", None) ] do
        roundTrip event

[<Fact>]
let ``degrees, deck-list snapshots and possessions survive the codec; a roll stored before degrees still decodes (AV-024, AV-042, AV-148)`` () =
    let rev = { Package = PackageId "starter"; Revision = 2 }
    let entity = EntityId "c1"
    let card = CardDefinitionId "lantern"

    let roll =
        { Roll = RollId "r1"
          Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }
          Faces = [ { Sides = 6; Face = 4 }; { Sides = 6; Face = 5 } ]
          Modifier = 0
          Total = 9
          Interpretation = None
          Degree = Some { Id = "partial"; Label = "Partial success" }
          Preset = Some { Id = "check"; Rules = rev; DegreeTable = Some "t" }
          Source = ServerSampled
          Replaces = None }

    roundTrip roll
    roundTrip (DiceRolled roll)
    roundTrip (OpposedResolved { First = RollId "r1"; Second = RollId "r2"; Margin = -3; Degree = Some { Id = "lost"; Label = "Lost" } })
    roundTrip (ResolveOpposed(RollId "r1", RollId "r2"))
    roundTrip (ChangePossession(entity, card, true))
    roundTrip (PossessionChanged(entity, card, false))
    roundTrip (DeckListSnapshotted(entity, "sharpen", 2, [ { Card = card; Copies = 1 } ], [ { Card = card; Copies = 2 } ], rev))

    // An event stored before `Degree` and `Preset` existed has neither property.
    let plain = { roll with Degree = None; Preset = None }
    let stored = Codec.encode plain
    Assert.DoesNotContain("Degree", stored)
    Assert.DoesNotContain("Preset", stored)

    match Codec.decode<DiceResult> stored with
    | Ok back -> Assert.Equal(plain, back)
    | Error problem -> failwith problem

    // ... and re-encodes to the same bytes.
    Assert.Equal(stored, (match Codec.decode<DiceResult> stored with Ok back -> Codec.encode back | Error p -> failwith p))

    // The same holds for the event that carries it.
    let event = Codec.encode (DiceRolled plain)
    Assert.DoesNotContain("Degree", event)
    roundTrip (DiceRolled { roll with Degree = None })
    Assert.DoesNotContain("Preset", event)
    roundTrip (DiceRolled plain)

    // A roll request from a client that knows no presets decodes as a plain roll.
    let request: RollRequest = { Expression = roll.Expression; Audience = Table; ManualFaces = None; Preset = None }
    let sent = Codec.encode request
    Assert.DoesNotContain("Preset", sent)

    match Codec.decode<RollRequest> sent with
    | Ok back -> Assert.Equal(request, back)
    | Error problem -> failwith problem

    roundTrip { request with Preset = Some "check" }

[<Fact>]
let ``item and handoff events and commands, and a state holding items, survive the codec (AV-042, AV-080)`` () =
    let entity = EntityId "c1"
    let fact = { Item = ItemId "i1"; Definition = CardDefinitionId "lantern"; Quantity = 2; Condition = Some "worn" }
    let carried = { Fact = fact; Visibility = GameMastersOnly }
    let character = { Character = entity; Name = "Mara"; Owner = Some ada; OwnerName = Some "Ada"; Items = [ carried ] }
    let handoff = { Id = HandoffId "h1"; Campaign = CampaignId "r0"; Source = room; Rules = { Package = PackageId "p"; Revision = 1 }; Characters = [ character ] }
    let ruling = SubstituteHeldItem(CardDefinitionId "rope", "closest card")

    for event in
        [ PossessionGranted(fact, entity)
          PossessionDropped(fact, entity, ada, Some "The ferry")
          PossessionRecovered(fact, entity, gm)
          PossessionTransferred(fact, entity, EntityId "c2", ada)
          HeldPossessionRuled(fact.Item, ruling, RulingId "r1")
          PossessionsDisclosed(entity, [ fact ])
          HandoffCommitted handoff
          HandoffClaimed(handoff.Id, RoomId "r1")
          RoomInitializedFromHandoff
              { Handoff = handoff.Id; Campaign = handoff.Campaign; Source = room; Characters = [ character ]
                Withheld = [ { Character = entity; Item = carried; Reason = "not in this package" } ] } ] do
        roundTrip event

    for command in
        [ GrantPossession(entity, fact.Definition, 3, None)
          DropPossession(fact.Item, entity, 2)
          RecoverPossession(fact.Item, 1, entity)
          TransferPossession(fact.Item, entity, EntityId "c2", 1)
          CommitHandoff [ entity ]
          ClaimHandoff(handoff.Id, RoomId "r1")
          InitializeFromHandoff handoff
          RuleOnHeldPossession(fact.Item, RetireHeldItem "withdrawn") ] do
        roundTrip command

    // A state with every kind of holder round-trips, as a checkpoint does.
    let built = Aevor.Table.TableState.empty

    let items =
        [ PossessionGranted(fact, entity); PossessionDropped({ fact with Quantity = 1 }, entity, ada, None) ]
        |> List.mapi (fun i e ->
            { Room = room; Sequence = Sequence(int64 i + 1L); EventId = EventId(System.Guid.NewGuid()); CausedBy = CommandId(System.Guid.NewGuid())
              Issuer = ada; RecordedAt = System.DateTimeOffset.UnixEpoch; Audience = Table; Event = e })
        |> List.fold (fun items e -> ItemLedger.apply e items) Map.empty

    roundTrip { built with Items = items; Campaign = Some(CampaignId "r0"); Handoffs = Map.ofList [ handoff.Id, { Handoff = handoff; ClaimedBy = Some(RoomId "r1") } ]; InitializedFrom = Some(handoff.Id, room) }

[<Fact>]
let ``text review commands and events survive the codec (DF-AEVOR-2026-0019 item 3)`` () =
    let review =
        { Text = FlagExplanationText(FlagId "f1")
          Version = "ab12"
          Reviewer = "reviewer-1"
          Scope = ResearchExportText ShareFlags
          Outcome = RevisionRequested
          At = System.DateTimeOffset.UnixEpoch }

    for text in [ FlagExplanationText(FlagId "f1"); DebriefText ada; ObservationText(EventId(System.Guid.NewGuid())) ] do
        roundTrip (ReviseText(text, "revised"))
        roundTrip (TextRevised(text, ada, "revised"))
        roundTrip (ReviewText { review with Text = text })
        roundTrip (TextReviewed { review with Text = text; Outcome = Approved })

[<Fact>]
let ``a deck change survives the codec: the command, the scheduled and applied events (AV-148)`` () =
    let rev = { Package = PackageId "starter"; Revision = 3 }
    let entity = EntityId "c1"
    let lantern = CardDefinitionId "lantern"
    let rope = CardDefinitionId "rope"
    let entry card copies : DeckEntry = { Card = card; Copies = copies }
    let choice = { Add = [ entry lantern 1 ]; Remove = []; Swap = [ { Out = rope; In = lantern; Copies = 1 } ] }
    roundTrip (AdvanceCharacterWithDeck(entity, "sharpen", choice))
    roundTrip (AdvanceCharacterWithDeck(entity, "sharpen", { Add = []; Remove = []; Swap = [] }))
    roundTrip (DeckChangeScheduled(entity, "sharpen", 2, [ entry lantern 1 ], [ entry rope 1 ], rev))

    for timing in [ NextSession; ApplyImmediately ] do
        roundTrip (
            DeckChangeApplied(
                entity,
                "sharpen",
                2,
                timing,
                [ { Copy = { Id = CardCopyId "deck:ada#x1"; Definition = lantern }; Pile = PileId "deck:ada" } ],
                [ { Copy = { Id = CardCopyId "deck:ada#4"; Definition = rope }; From = InHand(SeatId "ada") } ],
                [ entry rope 1 ],
                rev
            )
        )

[<Fact>]
let ``handoff effects, their events and the host-only command survive the codec (AV-042, AV-080)`` () =
    let entity = EntityId "c1"
    let policy = { Injuries = Transform "scar"; Resources = [ { Resource = "resolve"; Action = Reset } ]; Consequences = Carry }

    let effects =
        { Handoff = HandoffId "h1"
          Policy = policy
          Characters =
            [ { Character = entity
                Injuries = [ { Injury = { Id = "inj:c1:wounded"; Condition = "wounded" }; Action = Transform "scar"; Becomes = Some "scar" } ]
                Resources = [ { Resource = "resolve"; Before = 1; After = 3; Action = Reset } ] } ]
          Consequences =
            [ { Id = ChoiceId "k1"; Text = "The ferryman remembers."; Scope = ScopeOwnersOf [ entity ]; Action = Carry; Becomes = Some "The ferryman remembers." }
              { Id = ChoiceId "k2"; Text = "A debt."; Scope = ScopeTable; Action = Expire; Becomes = None } ] }

    roundTrip (HandoffEffectsRecorded effects)
    roundTrip (HandoffEffectsApplied effects)
    roundTrip (ApplyHandoffEffects effects)
    roundTrip ({ Handoff = { Id = HandoffId "h1"; Campaign = CampaignId "r0"; Source = room; Rules = { Package = PackageId "p"; Revision = 1 }; Characters = [] }; Effects = Some effects }: HandoffPreview)
    roundTrip { Aevor.Table.TableState.empty with HandoffEffects = Map.ofList [ effects.Handoff, effects ]; CarriedInjuries = Map.ofList [ "inj:c1:wounded", (entity, "scar") ]; EffectsApplied = Some effects.Handoff }

let ``settling a roll against a target survives the codec: the command and the outcome event (decision 15)`` () =
    roundTrip (ResolveAgainstTarget(RollId "r1", 9, GameMasters))
    roundTrip (ResolveAgainstTarget(RollId "r1", -2, Table))
    roundTrip (TargetResolved { Roll = RollId "r1"; Target = 9; Margin = 2; Degree = Some { Id = "narrow"; Label = "Narrow" } })
    roundTrip (TargetResolved { Roll = RollId "r1"; Target = 9; Margin = -4; Degree = None })

[<Fact>]
let ``a scenario with declared compatibility and requirements round-trips (decision 13)`` () =
    let scenario = Aevor.Rules.Scenarios.starter
    roundTrip scenario
    Assert.NotEmpty scenario.Compatible

let ``advancement requests, decisions and overrides survive the codec (AV-148, decision 16)`` () =
    let request = AdvancementRequestId "req-1"
    let choice = { Add = []; Remove = []; Swap = [] }
    roundTrip (ApproveAdvancement request)
    roundTrip (RejectAdvancement(request, "Not yet."))
    roundTrip (OverrideAdvancement(EntityId "c1", "keen-eye", choice, "Earned off-screen."))
    roundTrip (AdvancementRequested(request, EntityId "c1", "keen-eye", choice, SeatId "ada"))
    roundTrip (AdvancementDecided(request, true, None, SeatId "gm"))
    roundTrip (AdvancementDecided(request, false, Some "Not yet.", SeatId "gm"))
    roundTrip (AdvancementOverridden(EntityId "c1", "keen-eye", "Earned off-screen.", [ "It needs tracking." ], SeatId "gm"))

[<Fact>]
let ``a projected event carries an event id on top of the fields it always had, null when hidden (decision 15)`` () =
    let id = EventId(System.Guid.NewGuid())
    let visible: ProjectedEvent = { Sequence = Sequence 3L; CausedBy = CommandId System.Guid.Empty; Event = Some SessionStarted; Audience = Some Table; Issuer = Some(SeatId "gm"); EventId = Some id }
    roundTrip visible
    let hidden = { visible with Event = None; Audience = None; Issuer = None; EventId = None }
    roundTrip hidden

    // A hidden event is written exactly as before, plus an EventId as null as the rest.
    let wire = Codec.encode hidden
    Assert.Contains("\"Event\":null", wire)
    Assert.Contains("\"Audience\":null", wire)
    Assert.Contains("\"Issuer\":null", wire)
    Assert.Contains("\"EventId\":null", wire)

[<Fact>]
let ``a projected event body from before EventId existed decodes with the id absent (decision 15)`` () =
    let id = EventId(System.Guid.NewGuid())
    let visible: ProjectedEvent = { Sequence = Sequence 3L; CausedBy = CommandId System.Guid.Empty; Event = Some SessionStarted; Audience = Some Table; Issuer = Some(SeatId "gm"); EventId = Some id }
    let wire = Codec.encode visible
    Assert.Contains("EventId", wire)

    // The body an older server sent: the same document without the property.
    let older = System.Text.RegularExpressions.Regex.Replace(wire, ",\"EventId\":\"[^\"]*\"", "")
    Assert.DoesNotContain("EventId", older)

    match Codec.decode<ProjectedEvent> older with
    | Ok back -> Assert.Equal({ visible with EventId = None }, back)
    | Error problem -> failwith problem

    // A whole catch-up page from an older server decodes too.
    let cursor = Codec.encode (Cursor.start (RoomId "r"))
    let page = "{\"Events\":[" + older + "],\"Next\":" + cursor + ",\"SnapshotRequired\":false}"

    match Codec.decode<CatchUpResponse> page with
    | Ok back -> Assert.Equal(None, (back.Events |> List.exactlyOne).EventId)
    | Error problem -> failwith problem
