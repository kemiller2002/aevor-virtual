/// A stand-in for table commands the domain does not decide yet (EQ-086 owns
/// them). It delegates to Decider.decide and answers only commands that come
/// back AEVOR.NOT_IMPLEMENTED, so once Package A implements a command the real
/// rules take over these tests unchanged. It exists so the session properties
/// (ordering, idempotency, visibility, credentials) are tested now; it is
/// never composed into the server.
module Aevor.Tests.StandInRules

open Aevor.Contracts
open Aevor.Table

let private gm (state: TableState) (seat: SeatId) =
    state.Seats
    |> Map.tryFind seat
    |> Option.exists (fun s -> s.State <> Removed && Role.isGameMaster s.Roles)

let private refuse code explanation = Error { Code = code; Explanation = explanation }

let private inPile (state: TableState) (pile: PileId) =
    state.Cards
    |> Map.toList
    |> List.choose (fun (_, (copy, zone)) -> if zone = InPile pile then Some copy else None)
    |> List.sortBy (fun c -> c.Id)

let private standIn (state: TableState) (envelope: CommandEnvelope) : Result<Decided list, Refusal> option =
    let gmOnly events =
        if gm state envelope.Issuer then
            Ok events
        else
            refuse RejectionCode.notAuthorized "Only a game master can do that."

    let seatGeneration seat =
        state.Seats |> Map.tryFind seat |> Option.map _.CredentialGeneration

    match envelope.Command with
    | CloseAdmission -> Some(gmOnly [ { Audience = Table; Event = AdmissionClosed } ])
    | ReopenAdmission -> Some(gmOnly [ { Audience = Table; Event = AdmissionReopened } ])
    | RemoveSeat seat -> Some(gmOnly [ { Audience = Table; Event = SeatRemoved seat } ])
    | RecoverSeat seat ->
        match seatGeneration seat with
        | Some generation -> Some(gmOnly [ { Audience = Table; Event = SeatRecovered(seat, generation + 1) } ])
        | None -> Some(refuse RejectionCode.invalidInput "No such seat.")
    // Stocks a pile with two hidden copies: future deck contents are ServerOnly.
    | Shuffle pile ->
        let copies =
            [ 1..2 ]
            |> List.map (fun i ->
                { Id = CardCopyId $"{pile}-copy-{state.Cards.Count + i}"
                  Definition = CardDefinitionId "ace-of-knives" })

        Some(
            gmOnly (
                copies
                |> List.map (fun copy ->
                    { Audience = ServerOnly
                      Event = CardMoved(copy, RemovedFromPlay, InPile pile) })
            )
        )
    // The face goes to the drawer only; everyone learns that a draw happened.
    | DrawCards(_, pile, count) ->
        let drawn = inPile state pile |> List.truncate count

        let faces =
            drawn
            |> List.map (fun copy ->
                { Audience = Seats(set [ envelope.Issuer ])
                  Event = CardMoved(copy, InPile pile, InHand envelope.Issuer) })

        let short =
            if drawn.Length < count then
                [ { Audience = Table
                    Event = DrawShort(envelope.Issuer, count, drawn.Length, "The pile is empty.") } ]
            else
                []

        Some(Ok(faces @ short))
    | AdjustResource(entity, resource, delta) ->
        Some(
            Ok
                [ { Audience = Table
                    Event = ResourceAdjusted(entity, resource, 0, delta) } ]
        )
    | _ -> None

let decide: DecisionContext -> TableState -> CommandEnvelope -> Result<Decided list, Refusal> =
    fun context state envelope ->
        match Decider.decide context state envelope with
        | Error refusal when refusal.Code = "AEVOR.NOT_IMPLEMENTED" ->
            standIn state envelope |> Option.defaultValue (Error refusal)
        | decided -> decided
