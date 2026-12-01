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

type Prefs =
    { Theme: Theme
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
      ScenePressure: string }

/// The rehearsal table's own controls: what the scripted server withholds.
type Rehearsal =
    { /// Answers are held back (a slow network).
      Hold: bool
      Withheld: (CommandId * CommandOutcome) list
      Guest: SeatId option }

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
      Problem: string }

[<RequireQualifiedAccess>]
module Model =
    let defaultPrefs = { Theme = FollowSystem; ReduceMotion = false; Muted = false }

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
          ScenePressure = "" }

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
          Problem = "" }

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

        $"theme={theme};motion={(if p.ReduceMotion then 1 else 0)};muted={(if p.Muted then 1 else 0)}"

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
                | [| "motion"; v |] -> { p with ReduceMotion = (v = "1") }
                | [| "muted"; v |] -> { p with Muted = (v = "1") }
                | _ -> p)
            defaultPrefs

    let prefsKey = "aevor.prefs"
    let roomKey (RoomId room) = $"aevor.room.{room}"
