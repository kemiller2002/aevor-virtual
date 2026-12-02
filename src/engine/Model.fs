namespace Aevor.Engine

open Aevor.Contracts
open Limen.Routing
open Aevor.Engine.Protocol

/// This participant's own presentation choices. They affect only this
/// participant and are remembered on this device (AV-097, AV-100).
type Theme =
    | FollowSystem
    | Light
    | Dark
    | HighContrast

/// How closely the table is set (AV-104). Targets stay 44 CSS px either way.
type Density =
    | Comfortable
    | Compact

/// Which hand the participant reads (AV-105): the same cards, in the same
/// order, with the same controls.
type HandView =
    | Illustrated
    | TextFirst

type Prefs =
    { Theme: Theme
      /// A theme pack, pinned as "id@version"; empty is the base theme (AV-103).
      Pack: string
      Density: Density
      HandView: HandView
      /// Suppress all decorative movement, beyond the system setting (AV-100).
      ReduceMotion: bool
      /// Mute screen-reader announcements; the history stays readable (AV-056).
      Muted: bool }

/// What became of the participant's latest action (AV-046, AV-095, AV-096).
type Standing =
    | Quiet
    | Sending of label: string
    | Settled of label: string
    | Declined of explanation: string
    | NoAnswer of label: string

/// Research choices and notes typed but not sent (AV-068, AV-141, AV-140, AV-071).
type ResearchDraft =
    { /// The scopes ticked and not yet recorded; None shows the recorded choice.
      Scopes: ConsentScope list option
      /// The experience being chosen, not yet recorded: Some None is "prefer not to say";
      /// None shows the recorded one (AV-068, AV-072).
      Experience: Experience option option
      Note: string
      PassageKind: PassageKind
      PassageRef: string
      PassageText: string
      Interpretation: string
      Packet: string
      Assistance: string
      /// The debrief being written, not yet sent (AV-067).
      Debrief: string
      /// The revised version of a passage the reviewer asked to see again
      /// (DF-AEVOR-2026-0019 item 3).
      Revision: string
      DecisionSubject: string
      DecisionSeconds: string
      /// Why the last research action was not sent, said in the research section.
      Told: string
      /// The research command whose typed text is cleared once the table confirms it, and which text.
      Clearing: (CommandId * string) option }

/// Text the participant is typing or choosing but has not sent. Unrelated
/// updates never touch it (AV-057).
type Draft =
    { SessionName: string
      GmName: string
      JoinName: string
      JoinCode: string
      Preset: string
      /// "public", "me" or "gm".
      AudienceChoice: string
      Inspected: CardCopyId option
      Ruling: string
      ConfirmingEnd: bool
      /// The GM's preview of a sample player's screen is open (AV-139).
      Preview: bool
      /// Cards ticked in an offer, not yet sent (AV-116).
      OfferPick: CardCopyId list
      /// "table" or a seat id: who a handout portion is revealed to.
      HandoutAudience: string
      SceneLocation: string
      ScenePeople: string
      ScenePressure: string
      /// Slot -> seat id, chosen for a scenario launch and not yet sent (AV-137).
      LaunchPick: Map<string, string>
      /// "" (no ruling) or a ruling id: what the GM closes a reaction window with (AV-132).
      CloseRuling: string
      /// The initiative order the game master is choosing, first to last (AV-037).
      TurnPick: EntityId list
      /// The answer to the turn's narrative prompt, not yet sent (AV-037).
      Narration: string
      /// A creature and a group the game master is composing (AV-038).
      CreatureName: string
      CreaturePick: string list
      GroupName: string
      GroupMembers: EntityId list
      GroupPooled: string list
      /// The characters a game master would hand on to the next session, and its name, not yet sent (AV-042).
      HandoffPick: EntityId list
      NextSession: string
      /// The game master's choices for a possession and an advancement, not yet sent (AV-042, AV-148): character, card, advancement ("" = none).
      PossessionOwner: string
      PossessionCard: string
      /// How many units and in what condition the game master gives ("" = one, none) and who an item goes to (AV-042).
      PossessionQuantity: string
      PossessionCondition: string
      TransferTarget: string
      AdvanceOwner: string
      AdvanceChoice: string
      /// A player's drop, not yet sent (AV-042): the item, and how many ("" = none).
      DropItem: string
      DropQuantity: string
      /// The deck change chosen with the advancement, as "add:card", "remove:card" or "swap:out>in"; "" = none (AV-148).
      AdvanceDeck: string
      /// The waiting advancement a game master has picked to approve or reject, and the reason for a rejection (AV-148, decision 16).
      AdvanceRequest: string
      AdvanceReason: string
      /// The reason a game master gives for advancing past the rules (AV-148, decision 16).
      OverrideReason: string
      /// The roll (by its row key) the game master or roller is comparing, the roll chosen to compare it with, and the target form for a fixed difficulty ("" = none, decision 15).
      /// The starter revision the game master chose on the create page, as "package|revision"; "" = the default (decision 14).
      Revision: string
      /// The settlement being corrected (by roll row key) and the reason typed (decision 15).
      Correct: string
      CorrectReason: string
      Compare: string
      CompareWith: string
      Target: string
      TargetValue: string
      TargetAudience: string
      Research: ResearchDraft }

/// The rehearsal table's own controls: what the scripted server withholds.
type Rehearsal =
    { /// Answers are held back (a slow network).
      Hold: bool
      Withheld: (CommandId * CommandOutcome) list
      Guest: SeatId option }

/// What an in-flight Http request is for.
type Purpose =
    | PCreate
    | PHandoffRoom
    | PHandoffPreview
    | PJoin
    | PSend of CommandId
    | PRead
    | PAsk of CommandId
    | PSnapshot
    | PPrivacy
    /// The host's own description: whether it is the mock table (WI-0210).
    | PHost
    | PRevisions
    | PRules
    | PSummary

/// The real session server (AV-154). Absent at a practice table, where the
/// scripted table answers instead (AV-138).
type RemoteState =
    { Credential: string option
      Invite: string option
      InFlight: Map<string, Purpose>
      /// The commands still awaiting an outcome, so one that never committed
      /// can be sent again under the same id (AV-126).
      Envelopes: Map<CommandId, RoomCommand>
      Polling: bool
      /// A seat key and offline record are being read for a cold start.
      Resuming: bool }

type Model =
    { Page: PageAddress
      Routing: Routing
      Router: RouterState
      Place: Result<Place, RouteError>
      Prefs: Prefs
      Sequence: int
      Draft: Draft
      Server: Scripted option
      Seat: SeatId option
      Sync: ClientSync
      Facts: Facts
      Rehearsal: Rehearsal
      Standing: Standing
      LastCommand: (CommandId * string) option
      Announced: int64
      /// Announcements held back while a card is being inspected.
      Held: string list
      Announcement: string
      LinkNote: string
      LinkText: string
      Problem: string
      /// A practice table: scripted in this browser, no server (AV-138).
      Practice: bool
      Remote: RemoteState
      /// The browser's clock at the latest message: only for advisory
      /// countdowns, never for a rule (AV-037).
      Now: System.DateTimeOffset
      /// A countdown wake-up is scheduled.
      Ticking: bool
      /// The host's participant statement (AV-064): None until it arrives;
      /// `PrivacyFailed` when it could not be read.
      Privacy: ServerWire.PrivacyStatement option
      PrivacyFailed: bool
      /// Some "mock" when the host says it is the mock table (WI-0210, DF-AEVOR-2026-0021).
      Mock: string option
      /// The revisions the create page offers, read from the host (decision 14).
      Revisions: ServerWire.StarterRevisions option
      /// The room's pinned rules package as this seat may read it (AV-008):
      /// None until the host has served it.
      Rules: ServerWire.RoomRules option
      /// What confirming the chosen handoff would record, as the host computes it (AV-042).
      HandoffPreview: HandoffPreview option
      /// The card definitions the rules were last asked for because the table
      /// named them and the package did not hold them; asked again only for new ones.
      RulesAskedFor: Set<CardDefinitionId>
      /// The game master's session summary (AV-067): held only by a game master's own device.
      Summary: SummaryState
      /// Requests the engine will ask of the browser with its next reply.
      Outbox: Request list }

[<RequireQualifiedAccess>]
module Model =
    let defaultPrefs = { Theme = FollowSystem; Pack = ""; Density = Comfortable; HandView = Illustrated; ReduceMotion = false; Muted = false }

    let emptyDraft =
        { SessionName = ""
          GmName = ""
          JoinName = ""
          JoinCode = ""
          Preset = "2d6"
          AudienceChoice = "public"
          Inspected = None
          Ruling = ""
          ConfirmingEnd = false
          Preview = false
          OfferPick = []
          HandoutAudience = "table"
          SceneLocation = ""
          ScenePeople = ""
          ScenePressure = ""
          LaunchPick = Map.empty
          CloseRuling = ""
          TurnPick = []
          Narration = ""
          CreatureName = ""
          CreaturePick = []
          GroupName = ""
          GroupMembers = []
          GroupPooled = []
          HandoffPick = []
          NextSession = ""
          PossessionOwner = ""
          PossessionCard = ""
          PossessionQuantity = ""
          PossessionCondition = ""
          TransferTarget = ""
          AdvanceOwner = ""
          AdvanceChoice = ""
          DropItem = ""
          DropQuantity = ""
          AdvanceDeck = ""
          AdvanceRequest = ""
          AdvanceReason = ""
          Revision = ""
          Correct = ""
          CorrectReason = ""
          OverrideReason = ""
          Compare = ""
          CompareWith = ""
          Target = ""
          TargetValue = ""
          TargetAudience = "gm"
          Research =
            { Scopes = None
              Experience = None
              Note = ""
              PassageKind = RulePassage
              PassageRef = ""
              PassageText = ""
              Interpretation = ""
              Packet = ""
              Assistance = ""
              Debrief = ""
              Revision = ""
              DecisionSubject = ""
              DecisionSeconds = ""
              Told = ""
              Clearing = None } }

    let initial (routing: Routing) (page: PageAddress) =
        { Page = page
          Routing = routing
          Router = Navigation.initial
          Place = Ok Landing
          Prefs = defaultPrefs
          Sequence = 0
          Draft = emptyDraft
          Server = None
          Seat = None
          Sync = ClientSync.start (RoomId "")
          Facts = Facts.empty
          Rehearsal = { Hold = false; Withheld = []; Guest = None }
          Standing = Quiet
          LastCommand = None
          Announced = 0L
          Held = []
          Announcement = ""
          LinkNote = ""
          LinkText = ""
          Problem = ""
          Practice = page.Query.Contains "practice"
          Remote = { Credential = None; Invite = None; InFlight = Map.empty; Envelopes = Map.empty; Polling = false; Resuming = false }
          Now = System.DateTimeOffset.MinValue
          Ticking = false
          Privacy = None
          PrivacyFailed = false
          Mock = None
          Revisions = None
          Rules = None
          HandoffPreview = None
          RulesAskedFor = Set.empty
          Summary = NotAsked
          Outbox = [] }

    /// The next correlation id the engine mints (the one place one is made).
    let mint (prefix: string) (model: Model) =
        let n = model.Sequence + 1
        { model with Sequence = n }, $"{prefix}-{n}"

    let encodePrefs (p: Prefs) =
        let theme =
            match p.Theme with
            | FollowSystem -> "system"
            | Light -> "light"
            | Dark -> "dark"
            | HighContrast -> "high"

        let pack = if p.Pack = "" then "" else $";pack={p.Pack}"
        let density = match p.Density with | Compact -> ";density=compact" | Comfortable -> ""
        let hand = match p.HandView with | TextFirst -> ";hand=text" | Illustrated -> ""
        $"theme={theme}{pack}{density}{hand};motion={(if p.ReduceMotion then 1 else 0)};muted={(if p.Muted then 1 else 0)}"

    /// A stored value that is not understood is ignored field by field: it
    /// never blocks the page (AV-101).
    let decodePrefs (text: string) =
        text.Split ';'
        |> Array.fold
            (fun p pair ->
                match pair.Split '=' with
                | [| "theme"; "light" |] -> { p with Theme = Light }
                | [| "theme"; "dark" |] -> { p with Theme = Dark }
                | [| "theme"; "high" |] -> { p with Theme = HighContrast }
                | [| "theme"; "system" |] -> { p with Theme = FollowSystem }
                | [| "pack"; v |] -> { p with Pack = v }
                | [| "density"; "compact" |] -> { p with Density = Compact }
                | [| "hand"; "text" |] -> { p with HandView = TextFirst }
                | [| "motion"; v |] -> { p with ReduceMotion = (v = "1") }
                | [| "muted"; v |] -> { p with Muted = (v = "1") }
                | _ -> p)
            defaultPrefs

    let prefsKey = "aevor.prefs"
    let roomKey (RoomId room) = $"aevor.room.{room}"
