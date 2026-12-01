namespace Aevor.Engine

open Aevor.Contracts
open Aevor.Engine.View

/// The view of reaction windows, card offers, handouts and the scene. Like
/// Project, it only formats what the projections hold (AV-131..133, AV-116,
/// AV-142..144).
[<RequireQualifiedAccess>]
module Extras =
    let private text name value = name, Value(Text value)
    let private flag name value = name, Value(Flag value)

    let private audienceFields (facts: Facts) (me: SeatId) (audience: Audience) =
        let kind = Catalogue.audienceKind audience

        [ "audience", Text(Catalogue.audienceName (Facts.seatName facts) me audience)
          "audienceCode", Text(Catalogue.audienceCode kind)
          "audienceMark", Text(Catalogue.audienceMark kind) ]

    let private cardLine (model: Model) (copy: CardCopy) =
        Package.card model copy.Definition |> Option.map _.Name |> Option.defaultValue "a card"

    let private windows (model: Model) =
        let facts = model.Facts
        let me = model.Seat |> Option.defaultValue (SeatId "")
        let gm = Facts.isGameMaster facts me
        let blocked = (Play.blocked model).IsSome

        let rows =
            facts.Windows
            |> List.rev
            |> List.map (fun w ->
                let (ReactionWindowId key) = w.Id
                let roll = facts.Rolls |> List.tryFind (fun r -> r.Result.Roll = w.Subject)
                let subject = roll |> Option.map (fun r -> $"On the roll with total {r.Result.Total}.") |> Option.defaultValue "On a roll you cannot see."

                let said =
                    w.Reactions
                    |> List.map (fun (seat, intent) ->
                        let what =
                            match intent with
                            | PlayCardReaction card -> "played " + (facts.InPlay |> List.tryFind (fun c -> c.Id = card) |> Option.map (cardLine model) |> Option.defaultValue "a card")
                            | SpendResource(_, resource, amount) -> $"spent {amount} {Catalogue.resourceLabel resource}"
                            | Pass -> "passed"

                        $"{Facts.seatName facts seat} {what}")
                    |> String.concat "; "

                let status =
                    match w.Status with
                    | WindowCollecting -> "Open: reactions are being collected."
                    | WindowClosed ->
                        match w.Ruling |> Option.bind (fun r -> facts.Rulings |> List.tryFind (fun (id, _) -> id = r)) with
                        | Some(_, ruling) -> $"Closed with the ruling: {ruling}"
                        | None -> "Closed: the game master has stopped taking reactions."
                    | WindowSettled -> "Settled: the game master resolved it."

                let mine = w.Reactions |> List.exists (fun (seat, _) -> seat = me)

                [ "key", Text key
                  "status", Text status
                  "subject", Text subject
                  "reactions", Text(if said = "" then "No reactions yet." else said)
                  "isOpen", Flag(w.Status = WindowCollecting)
                  "canClose", Flag(gm && w.Status = WindowCollecting)
                  "canResolve", Flag(gm && w.Status = WindowClosed)
                  "canReact", Flag(not gm && w.Status = WindowCollecting)
                  "cardBlocked", Flag(blocked || model.Draft.Inspected.IsNone)
                  "mine", Flag mine
                  "blocked", Flag blocked ])

        let rulings =
            ("", "No ruling")
            :: (facts.Rulings |> List.map (fun (RulingId id, text) -> id, text))
            |> List.map (fun (key, label) -> [ "key", Text(if key = "" then "none" else key); "label", Text label; "checked", Flag(model.Draft.CloseRuling = key) ])

        [ flag "hasWindows" (not facts.Windows.IsEmpty)
          flag "canChooseRuling" (gm && facts.Windows |> List.exists (fun w -> w.Status = WindowCollecting))
          "closeRulings", Items rulings
          flag "canOpenWindow" (gm && not facts.Rolls.IsEmpty && (facts.Windows |> List.forall (fun w -> w.Status <> WindowCollecting)))
          "windows", Items rows ]

    let private offers (model: Model) =
        let facts = model.Facts
        let offer = facts.Offers |> List.tryHead

        let rows =
            offer
            |> Option.map (fun o ->
                o.Cards
                |> List.map (fun c ->
                    let def = Package.card model c.Definition
                    let (CardCopyId key) = c.Id
                    let picked = model.Draft.OfferPick |> List.contains c.Id

                    [ "key", Text key
                      "name", Text(def |> Option.map _.Name |> Option.defaultValue "Unknown card")
                      "type", Text(def |> Option.map _.CardType |> Option.defaultValue "")
                      "effect", Text(def |> Option.map _.Effect |> Option.defaultValue "")
                      "cost", Text(def |> Option.bind _.Cost |> Option.map (fun x -> $"Cost: {x}") |> Option.defaultValue "No cost")
                      "picked", Flag picked
                      "pickedLabel", Text(if picked then "Chosen to keep" else "") ]))
            |> Option.defaultValue []

        let keep = offer |> Option.map _.Keep |> Option.defaultValue 0
        let ready = model.Draft.OfferPick.Length = keep

        [ flag "hasOffer" offer.IsSome
          text "offerHeading" (offer |> Option.map (fun o -> $"Choose {o.Keep} of {o.Cards.Length} cards to keep.") |> Option.defaultValue "")
          text "offerHint" (if ready then "Ready to keep your choice." else $"You have chosen {model.Draft.OfferPick.Length} of {keep}.")
          flag "offerBlocked" (not ready || (Play.blocked model).IsSome)
          "offerCards", Items rows ]

    let private handouts (model: Model) =
        let facts = model.Facts
        let me = model.Seat |> Option.defaultValue (SeatId "")
        let gm = Facts.isGameMaster facts me
        let blocked = (Play.blocked model).IsSome

        let rows =
            facts.Handouts
            |> List.collect (fun h ->
                let (HandoutId hid) = h.Id
                let shown (p: HandoutPortion) = h.Shown |> List.tryFind (fun (x, _) -> x.Id = p.Id)

                if gm then
                    h.Prepared
                    |> List.map (fun p ->
                        let seen = shown p
                        let toTable = seen |> Option.exists (fun (_, a) -> a = Table)

                        [ "key", Text $"{hid}/{p.Id}"
                          "title", Text h.Title
                          "text", Text p.Text
                          "revealed", Flag seen.IsSome
                          "state", Text(if seen.IsSome then "Revealed" else "Not yet revealed")
                          "canReveal", Flag(not toTable)
                          "canShare", Flag false
                          "blocked", Flag blocked ]
                        @ (seen |> Option.map (fun (_, a) -> audienceFields facts me a) |> Option.defaultValue (audienceFields facts me GameMasters)))
                else
                    h.Shown
                    |> List.map (fun (p, a) ->
                        [ "key", Text $"{hid}/{p.Id}"
                          "title", Text h.Title
                          "text", Text p.Text
                          "revealed", Flag true
                          "state", Text "Shown to you"
                          "canReveal", Flag false
                          "canShare", Flag(a <> Table)
                          "blocked", Flag blocked ]
                        @ audienceFields facts me a))

        let choices =
            ("table", "Everyone at the table")
            :: (facts.Seats
                |> Map.toList
                |> List.filter (fun (id, s) -> s.State <> Removed && not (Role.isGameMaster s.Roles))
                |> List.map (fun (SeatId id, s) -> id, s.Name + " only"))

        [ flag "hasHandouts" (not rows.IsEmpty)
          "portions", Items rows
          "handoutChoices",
          Items(choices |> List.map (fun (key, label) -> [ "key", Text key; "label", Text label; "checked", Flag(model.Draft.HandoutAudience = key) ])) ]

    let private scene (model: Model) =
        let facts = model.Facts
        let current field = facts.Scene |> List.tryFind (fun (f, _) -> f = field) |> Option.map snd |> Option.defaultValue ""
        let known = [ SceneField.Location; SceneField.People; SceneField.Pressure ]

        let basics =
            known
            |> List.map (fun f -> [ "key", Text(Facts.sceneLabel f); "label", Text(Facts.sceneLabel f); "value", Text(match current f with | "" -> "Not set." | t -> t) ])

        let rows =
            basics
            @ (facts.Scene
               |> List.choose (fun (f, t) ->
                   match f with
                   | EstablishedFact k -> Some [ "key", Text $"fact-{k}"; "label", Text $"Established: {k}"; "value", Text t ]
                   | _ -> None))

        [ "scene", Items rows
          text "sceneLocationValue" model.Draft.SceneLocation
          text "scenePeopleValue" model.Draft.ScenePeople
          text "scenePressureValue" model.Draft.ScenePressure
          text "sceneLocationNow" (current SceneField.Location)
          text "scenePeopleNow" (current SceneField.People)
          text "scenePressureNow" (current SceneField.Pressure) ]

    /// The scenario launch control (AV-137): the game master's, at a shared table, until one is launched.
    let private launch (model: Model) =
        let facts = model.Facts
        let me = model.Seat |> Option.defaultValue (SeatId "")
        let gm = model.Seat.IsSome && Facts.isGameMaster facts me
        let scenario = Catalogue.scenarios |> List.tryHead
        let pick = model.Draft.LaunchPick

        let seats =
            facts.Seats
            |> Map.toList
            |> List.filter (fun (_, s) -> s.State <> Removed && not (Role.isGameMaster s.Roles))

        let rows =
            match scenario with
            | None -> []
            | Some s ->
                [ for slot, label in s.Slots do
                      for SeatId id, seat in seats do
                          let chosen = pick.TryFind slot = Some id
                          yield
                              [ "key", Text $"{slot}/{id}"
                                "label", Text $"{label}: {seat.Name}"
                                "picked", Flag chosen
                                "pickedLabel", Text(if chosen then "Chosen" else "") ] ]

        let hint =
            match scenario with
            | Some s when seats.Length < s.Slots.Length -> $"{s.Slots.Length} players are needed, one for each character. {seats.Length} at the table."
            | Some _ -> "Choose a different seat for each character."
            | None -> ""

        [ flag "canLaunch" (gm && not model.Practice && facts.Launched.IsNone && scenario.IsSome)
          flag "wasLaunched" (facts.Launched.IsSome)
          text "launchedName" (facts.Launched |> Option.map Catalogue.scenarioName |> Option.defaultValue "")
          text "scenarioName" (scenario |> Option.map _.Name |> Option.defaultValue "")
          text "launchHint" hint
          "launchChoices", Items rows ]

    let view (model: Model) : ViewState = windows model @ offers model @ handouts model @ scene model @ launch model
