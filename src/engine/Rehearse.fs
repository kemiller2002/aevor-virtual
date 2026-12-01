namespace Aevor.Engine

open Aevor.Contracts
open Aevor.Engine.Protocol

/// The practice table's rehearsal controls (AV-138): other seats and the
/// scripted game master act by the same commands a person would send, and
/// the network can be held, dropped and restored.
[<RequireQualifiedAccess>]
module Rehearse =
    type private Step = Model * Request list

    let private others (model: Model) (action: (Scripted -> SeatId -> CommandEnvelope) option) : Step =
        match model.Server with
        | None -> model, []
        | Some server ->
            let ada, guestId =
                match model.Rehearsal.Guest with
                | Some seat -> server, seat
                | None -> Scripted.guest server "Ada" (CommandId(System.Guid(900, 1s, 1s, Array.zeroCreate 8)))

            let served =
                match action with
                | Some make -> Scripted.submit ada (make ada guestId) |> fst
                | None -> ada

            let next = { model with Server = Some served; Rehearsal = { model.Rehearsal with Guest = Some guestId } }
            (if next.Sync.Connected then Play.deliver next else next), []

    let private lastWindow (server: Scripted) =
        server.Log
        |> List.rev
        |> List.tryPick (fun e -> match e.Event with | ReactionWindowOpened(w, _) -> Some w | _ -> None)

    /// Another seat acts, by the same command a person would send.
    let private actAs (model: Model) (seat: SeatId) (build: Scripted -> RoomCommand option) : Step =
        match model.Server with
        | None -> model, []
        | Some server ->
            match build server with
            | None -> model, []
            | Some command ->
                let envelope =
                    { CommandId = CommandId(System.Guid(2000 + server.Log.Length, 3s, 3s, Array.zeroCreate 8))
                      Room = server.Room
                      Issuer = seat
                      CredentialGeneration = 0
                      BasedOn = Sequence.zero
                      Command = command }

                let served, _ = Scripted.submit { server with Clock = model.Now } envelope
                let next = { model with Server = Some served }
                (if next.Sync.Connected then Play.deliver next else next), []

    let private guestCommand (command: RoomCommand) (server: Scripted) (seat: SeatId) =
        { CommandId = CommandId(System.Guid(1000 + server.Log.Length, 2s, 2s, Array.zeroCreate 8))
          Room = server.Room
          Issuer = seat
          CredentialGeneration = 0
          BasedOn = Sequence.zero
          Command = command }

    let update (model: Model) (name: string) : Model * Request list =
        match name with
        | "rehearseHold" -> { model with Rehearsal = { model.Rehearsal with Hold = true } }, []
        | "rehearseRelease" -> Play.release model, []
        | "rehearseDrop" -> Play.drop model, []
        | "rehearseReconnect" -> Play.reconnect model, []
        | "rehearseRefuseNext" -> { model with Server = model.Server |> Option.map (fun s -> { s with RefuseNext = true }) }, []
        | "rehearseJoin" -> others model None
        | "rehearseGmRolls" ->
            match model.Server with
            | None -> model, []
            | Some server ->
                let secret = RollDice { Expression = Catalogue.presets.Head.Expression; Audience = GameMasters; ManualFaces = None; Preset = None }
                let served, _ = Scripted.submit server (guestCommand secret server Scripted.gameMasterSeat)
                let next = { model with Server = Some served }
                (if next.Sync.Connected then Play.deliver next else next), []
        | "rehearseGmOpensWindow" ->
            // The latest roll anyone made, as the GM sees it.
            actAs model Scripted.gameMasterSeat (fun server ->
                server.Log
                |> List.rev
                |> List.tryPick (fun e -> match e.Event with | DiceRolled r -> Some r.Roll | _ -> None)
                |> Option.map OpenReactionWindow)
        | "rehearseGmClosesWindow" -> actAs model Scripted.gameMasterSeat (fun server -> lastWindow server |> Option.map (fun w -> CloseReactionWindow(w, None)))
        | "rehearseGmOffersCards" ->
            actAs model Scripted.gameMasterSeat (fun _ -> model.Seat |> Option.map (fun seat -> OfferCards($"gm{model.Sequence}", "offer", seat)))
        | "rehearseGmRevealsPortion" ->
            actAs model Scripted.gameMasterSeat (fun _ ->
                model.Seat |> Option.map (fun seat -> RevealHandoutPortion(Catalogue.handout.Id, "greeting", SeatsAndGameMasters(Set.singleton seat))))
        | "rehearseGmUpdatesScene" -> actAs model Scripted.gameMasterSeat (fun _ -> Some(UpdateScene(SceneField.Pressure, "The floor groans underfoot.")))
        | "rehearseAdaReacts" ->
            let ada = model.Rehearsal.Guest |> Option.defaultValue (SeatId "seat-1")
            actAs model ada (fun server -> lastWindow server |> Option.map (fun w -> SubmitReaction(w, Pass)))
        | "rehearseOtherRolls" ->
            others model (Some(fun s seat -> guestCommand (RollDice { Expression = Catalogue.presets.Head.Expression; Audience = Table; ManualFaces = None; Preset = None }) s seat))
        | "rehearseOtherDraws" ->
            others
                model
                (Some(fun s seat ->
                    let (SeatId id) = seat
                    guestCommand (DrawCards(None, PileId $"deck-{id}", 1)) s seat))
        // Turn order (AV-037): Ada joins if she has not, the GM starts an
        // encounter if none runs, then sets the order Ada first, then this seat.
        | "rehearseGmSetsTurns" ->
            match model.Seat with
            | None -> model, []
            | Some(SeatId me) ->
                let joined, _ = if model.Rehearsal.Guest.IsSome then model, [] else others model None
                let ada = joined.Rehearsal.Guest |> Option.defaultValue (SeatId "seat-1")
                let (SeatId adaId) = ada
                let encountered, _ =
                    if joined.Facts.Encounter.IsSome then joined, []
                    else actAs joined Scripted.gameMasterSeat (fun _ -> Some(StartEncounter "The Collapsing Gallery"))
                match encountered.Facts.Encounter with
                | Some e -> actAs encountered Scripted.gameMasterSeat (fun _ -> Some(SetTurnOrder(e.Id, [ EntityId adaId; EntityId me ])))
                | None -> encountered, []
        | "rehearseAdaEndsTurn" ->
            let ada = model.Rehearsal.Guest |> Option.defaultValue (SeatId "seat-1")
            match model.Facts.Encounter with
            | Some e -> actAs model ada (fun _ -> Some(EndTurn(e.Id, Some "Ada slips past the guard.")))
            | None -> model, []
        // Creatures and groups (AV-038): a condition on the group, a spend from its pool.
        | "rehearseGmKnocksGroupProne" ->
            match model.Facts.Groups |> List.tryLast with
            | Some g -> actAs model Scripted.gameMasterSeat (fun _ -> Some(SetCondition(g.Id, "prone", true, UntilEndOfEncounter)))
            | None -> model, []
        | "rehearseGmSpendsPool" ->
            match model.Facts.Groups |> List.tryLast with
            | Some g -> actAs model Scripted.gameMasterSeat (fun _ -> Some(AdjustResource(g.Id, Catalogue.resolveResource, -1)))
            | None -> model, []
        | _ -> invalidOp $"Unknown event name: {name}"
