namespace Aevor.Engine

open System
open Aevor.Contracts

/// Submitting commands, delivering what the table answers, and keeping the
/// derived facts, announcements and standing in step. Everything shown comes
/// from the projections the server sent (AV-061, AV-075).
[<RequireQualifiedAccess>]
module Play =
    let private guestSeat = SeatId "guest"

    let viewer (model: Model) (server: Scripted) =
        match model.Seat with
        | Some seat -> Scripted.viewerFor server seat
        | None -> { Seat = guestSeat; Roles = Set.empty }

    let private anyPending (sync: ClientSync) =
        sync.Submissions |> Map.exists (fun _ s -> s = Pending)

    let private anyUnknown (sync: ClientSync) =
        sync.Submissions |> Map.exists (fun _ s -> s = SubmissionStatus.Unknown)

    /// Why nothing can be sent now: not seated, offline, or waiting on an
    /// earlier action. Research actions are held only by this, not by the
    /// session's state (AV-066: a pause is something a seat may flag).
    let unavailable (model: Model) : string option =
        if model.Seat.IsNone then Some "You are not seated at this table."
        elif not model.Sync.Connected then Some "You are disconnected. Actions return when the table reconnects."
        elif anyUnknown model.Sync then Some "Waiting to learn what happened to your last action."
        elif anyPending model.Sync then Some "Waiting for the table to confirm your last action."
        elif not (ClientSync.canSubmitSharedAction model.Sync) then Some "Catching up with the table. Actions return in a moment."
        else None

    /// Why a shared action cannot be sent now, in words a person can act on
    /// (AV-095); None when it can.
    let blocked (model: Model) : string option =
        match unavailable model with
        | Some reason -> Some reason
        | None ->
            match model.Facts.RoomState with
            | Open -> Some "The session has not started yet. The game master starts it."
            | Paused -> Some "The session is paused. Play resumes when the game master resumes it."
            | Ended -> Some "The session has ended."
            | Active -> None

    /// A research action carries this label prefix (AV-068).
    [<Literal>]
    let researchPrefix = "Research: "

    /// A research action the table declined is told plainly that nothing was
    /// recorded and that play is unaffected; any other refusal keeps its words.
    let private declinedWords (label: string) (r: Rejection) =
        if label.StartsWith researchPrefix && r.Explanation.StartsWith "Research recording" then
            "That research action was not recorded: this seat has not agreed to share it. Play carries on. You can choose what to share under Research."
        else
            r.Explanation

    let private standingOf (model: Model) =
        match model.LastCommand with
        | None -> Quiet
        | Some(id, label) ->
            match model.Sync.Submissions.TryFind id with
            | Some Pending -> Sending label
            | Some(Confirmed _) -> Settled label
            | Some(SubmissionStatus.Refused r) -> Declined(declinedWords label r)
            | Some SubmissionStatus.Unknown
            | Some SubmissionStatus.Disconnected -> NoAnswer label
            | None -> Quiet

    /// Words for the screen-reader live region: new history lines, at most
    /// three, then a count of the rest.
    let private sentence (lines: HistoryLine list) =
        match lines with
        | [] -> ""
        | _ ->
            let shown = lines |> List.truncate 3 |> List.map _.Text |> String.concat " "
            let more = lines.Length - 3
            if more > 0 then $"{shown} And {more} more." else shown

    /// Typed research text is cleared only once the table confirmed what it
    /// was for: a declined action keeps the words so nothing is retyped.
    let private settleResearchDraft (model: Model) =
        let r = model.Draft.Research

        match r.Clearing |> Option.bind (fun (id, group) -> model.Sync.Submissions.TryFind id |> Option.map (fun s -> s, group)) with
        | Some(Confirmed _, group) ->
            let cleared =
                match group with
                | "scopes" -> { r with Scopes = None; Experience = None }
                | "note" -> { r with Note = "" }
                | "passage" -> { r with PassageRef = ""; PassageText = ""; Interpretation = "" }
                | "packet" -> { r with Packet = "" }
                | "assistance" -> { r with Assistance = "" }
                | "debrief" -> { r with Debrief = "" }
                | "revision" -> { r with Revision = "" }
                | "decision" -> { r with DecisionSubject = ""; DecisionSeconds = "" }
                | _ -> r

            { model with Draft = { model.Draft with Research = { cleared with Clearing = None } } }
        | Some(SubmissionStatus.Refused _, _) -> { model with Draft = { model.Draft with Research = { r with Clearing = None } } }
        | _ -> model

    /// Recomputes facts and what follows from them after the sync state moved.
    let refresh (model: Model) =
        let seat = model.Seat |> Option.defaultValue guestSeat
        let facts = Facts.ofEventsWith (Package.card model) seat model.Sync.Applied

        let fresh =
            facts.History |> List.filter (fun l -> l.Sequence > model.Announced) |> List.rev

        let announced = facts.History |> List.tryHead |> Option.map _.Sequence |> Option.defaultValue model.Announced
        let inspecting = model.Draft.Inspected.IsSome

        let held, announcement =
            if model.Prefs.Muted then [], ""
            elif inspecting then model.Held @ (fresh |> List.map _.Text), ""
            else [], sentence (fresh |> List.map (fun l -> l))

        let withHeld =
            { model with
                Facts = facts
                Announced = max announced model.Announced
                Held = held
                Announcement = if announcement = "" && not inspecting then model.Announcement else announcement }

        settleResearchDraft { withHeld with Standing = standingOf withHeld }

    /// Closing an inspection says, once, what happened meanwhile.
    let releaseHeld (model: Model) =
        match model.Held with
        | [] -> model
        | held -> { model with Held = []; Announcement = if model.Prefs.Muted then "" else "While you were inspecting a card: " + String.concat " " held }

    let private cursorOf (model: Model) = model.Sync.Cursor

    /// Reads the scripted table's page after the cursor. A second, empty page
    /// is how the client learns it is caught up (ClientSync.applyCatchUp).
    let deliver (model: Model) =
        match model.Server with
        | None -> model
        | Some server ->
            let page (m: Model) =
                let response = Scripted.catchUp server (viewer m server) (cursorOf m)
                { m with Sync = ClientSync.applyCatchUp response m.Sync }

            refresh (page (page model))

    /// The seat this command's own events name, once they are delivered: how
    /// a joining guest learns where it sits.
    let private learnSeat (model: Model) (command: CommandId) =
        match model.Seat with
        | Some _ -> model
        | None ->
            model.Sync.Applied
            |> List.tryPick (fun e ->
                match e.Event with
                | Some(SeatClaimed(seat, _)) when e.CausedBy = command -> Some seat
                | _ -> None)
            |> function
                | Some seat ->
                    // Re-read the room from the start as the seated viewer: a
                    // seat sees its own hand, which a guest was never sent.
                    let restart = { model with Seat = Some seat; Sync = ClientSync.start model.Sync.Cursor.Room }
                    let again = { restart with Sync = ClientSync.reconnected restart.Sync }

                    deliver again |> fun m -> { m with Sync = { m.Sync with Submissions = model.Sync.Submissions } } |> refresh
                | None -> model

    let private fresh (model: Model) =
        let model, _ = Model.mint "cmd" model
        let n = model.Sequence
        model, CommandId(Guid(n, 7s, 7s, Array.zeroCreate 8))

    /// Sends one command. It is pending until the table answers (AV-046);
    /// with answers held back it stays pending, and nothing is resent under a
    /// new id.
    let submit (label: string) (command: RoomCommand) (model: Model) =
        match model.Server with
        | None -> model
        | Some server ->
            let model, id = fresh model
            let room = model.Sync.Cursor.Room

            let envelope =
                { CommandId = id
                  Room = room
                  Issuer = model.Seat |> Option.defaultValue guestSeat
                  CredentialGeneration = 0
                  BasedOn = (cursorOf model).After
                  Command = command }

            let server, outcome = Scripted.submit { server with Clock = model.Now } envelope
            let sent = { model with Server = Some server; Sync = ClientSync.submitted id model.Sync; LastCommand = Some(id, label) }

            if model.Rehearsal.Hold then
                refresh { sent with Rehearsal = { sent.Rehearsal with Withheld = sent.Rehearsal.Withheld @ [ id, outcome ] } }
            else
                let answered = { sent with Sync = ClientSync.answered id outcome sent.Sync }
                learnSeat (deliver answered) id

    /// Sends several commands as one action (AV-144): each is answered in turn
    /// and the standing reports the last.
    let submitAll (label: string) (commands: RoomCommand list) (model: Model) =
        commands |> List.fold (fun m command -> submit label command m) model

    /// The held answers arrive.
    let release (model: Model) =
        let arrived =
            model.Rehearsal.Withheld
            |> List.fold (fun m (id, outcome) -> { m with Sync = ClientSync.answered id outcome m.Sync }) model

        let cleared = { arrived with Rehearsal = { arrived.Rehearsal with Hold = false; Withheld = [] } }

        model.Rehearsal.Withheld
        |> List.fold (fun m (id, _) -> learnSeat m id) (deliver cleared)

    /// The connection drops: pending actions become unknown, never resubmitted
    /// under a new id (AV-046, AV-126).
    let drop (model: Model) =
        refresh { model with Sync = ClientSync.disconnected model.Sync }

    /// The connection returns: ask what became of each unknown id, then catch
    /// up from the cursor (AV-048, AV-126).
    let reconnect (model: Model) =
        let asked =
            model.Rehearsal.Withheld
            |> List.fold
                (fun m (id, outcome) ->
                    match m.Sync.Submissions.TryFind id with
                    | Some(Confirmed _) -> m
                    | _ -> { m with Sync = ClientSync.answered id outcome m.Sync })
                { model with Sync = ClientSync.reconnected model.Sync; Rehearsal = { model.Rehearsal with Hold = false } }

        let cleared = { asked with Rehearsal = { asked.Rehearsal with Withheld = [] } }
        model.Rehearsal.Withheld |> List.fold (fun m (id, _) -> learnSeat m id) (deliver cleared)
