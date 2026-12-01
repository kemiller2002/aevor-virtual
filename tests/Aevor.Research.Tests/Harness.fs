/// Drives the decider the way the session host does, in memory, for any room.
module Aevor.Research.Tests.Harness

open System
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table

let gm = SeatId "gm"
let ada = SeatId "ada"
let ben = SeatId "ben"
let at = DateTimeOffset(2026, 12, 1, 20, 0, 0, TimeSpan.Zero)

let private context (events: EventEnvelope list) =
    let counter = ref 0

    { Now = at
      Random = RandomSource.deterministic (uint64 events.Length + 5UL)
      NewId =
        fun () ->
            counter.Value <- counter.Value + 1
            $"id-{events.Length}-{counter.Value}"
      DiceLimits = DiceRules.defaultLimits }

let step (room: RoomId) (events: EventEnvelope list) (issuer: SeatId) (command: RoomCommand) =
    let envelope =
        { CommandId = CommandId(Guid.NewGuid())
          Room = room
          Issuer = issuer
          CredentialGeneration = 1
          BasedOn = (Decider.fold events).Sequence
          Command = command }

    let start = Sequence.value (Decider.fold events).Sequence

    match Decider.decide (context events) (Decider.fold events) envelope with
    | Error(r: Refusal) -> failwith $"{r.Code}: {r.Explanation}"
    | Ok decided ->
        events
        @ (decided
           |> List.mapi (fun i d ->
               { Room = room
                 Sequence = Sequence(start + int64 i + 1L)
                 EventId = EventId(Guid.NewGuid())
                 CausedBy = envelope.CommandId
                 Issuer = issuer
                 RecordedAt = at.AddMinutes(float (events.Length + i))
                 Audience = d.Audience
                 Event = d.Event }))

let state events = Decider.fold events

/// A started room on the starter preset with the given seats claimed.
let started (room: RoomId) (seats: SeatId list) =
    let created = step room [] gm (CreateRoom("Night one", Presets.starterRevision, None))

    seats
    |> List.fold (fun events seat -> step room events seat (ClaimSeat(match seat with SeatId raw -> raw))) created
    |> fun events -> step room events gm StartSession

let viewerOf events seat =
    { Seat = seat
      Roles = (state events).Seats[seat].Roles }

/// Every listed seat agrees to all research recording (AV-068).
let consenting (room: RoomId) (seats: SeatId list) (events: EventEnvelope list) =
    seats |> List.fold (fun ev seat -> step room ev seat (RecordConsent { Scopes = [ ShareFlags; ShareDebrief; ShareTiming; ShareInExport ]; Experience = None })) events

/// The designated reviewer's decision about the current version of a passage,
/// recorded the way the host does (DF-AEVOR-2026-0019 item 3).
let reviewAs (room: RoomId) (events: EventEnvelope list) (passage: Aevor.Research.Passage) (outcome: ReviewOutcome) =
    step
        room
        events
        TextReviewDecisions.reviewerIssuer
        (ReviewText
            { Text = passage.Ref
              Version = passage.Version
              Reviewer = "Test Reviewer"
              Scope = Aevor.Research.Review.scopeFor passage.Ref
              Outcome = outcome
              At = at })

/// Approves every passage the reviewer may read at its current version.
let approveAll (room: RoomId) (events: EventEnvelope list) =
    let consents = Aevor.Research.Consent.latest events

    Aevor.Research.Review.passages events
    |> Aevor.Research.Review.readable consents
    |> List.fold (fun acc p -> reviewAs room acc p Approved) events
