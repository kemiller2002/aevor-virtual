namespace Aevor.Table

open Aevor.Contracts
open Aevor.Rules

/// Offers: show N cards, keep K (AV-116). The offered copies are reserved in
/// the `Offered` zone with their order until the recipient chooses, so a
/// pause, restart or reconnect leaves the same offer to choose from (AV-121,
/// AV-123).
[<RequireQualifiedAccess>]
module OfferDecisions =
    let private audience (seat: SeatId) = SeatsAndGameMasters(set [ seat ])

    /// A game master offers cards under a rule that has an offer policy.
    let make
        (catalog: DrawDecisions.Catalog)
        (context: DecisionContext)
        (state: TableState)
        (issuer: SeatId)
        (awardId: string)
        (ruleId: string)
        (recipient: SeatId)
        =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.requireActive state)
        |> Result.bind (fun () -> Guards.package catalog state)
        |> Result.bind (fun package ->
            let rule = package.DrawRules |> List.tryFind (fun r -> r.Id = ruleId && r.Occasion = GameMasterAward)
            let deck = rule |> Option.bind (fun r -> package.Decks |> List.tryFind (fun d -> d.Id = r.Source))

            match rule, rule |> Option.bind _.Offer, deck with
            | Some rule, Some policy, Some deck ->
                match rule.Quantity with
                | RefillTo _ -> Error(Guards.invalid "An offer needs a fixed number of cards.")
                | Fixed n ->
                    if state.Awards.Contains awardId then
                        Error(Guards.refuse "AEVOR.DRAW.ALREADY_AWARDED" $"Award '{awardId}' was already given.")
                    elif not (DrawDecisions.eligibleSeats state |> List.contains recipient) then
                        Error(Guards.invalid "That seat cannot receive cards.")
                    elif state.Offers.Values |> Seq.exists (fun o -> o.Open && o.Recipient = recipient) then
                        Error(Refusal.illegal "Making an offer" "that seat has an offer waiting for a choice")
                    elif deck.Custody = PhysicalCustody then
                        Error(Guards.invalid "That deck is dealt by hand at the table; its operator records the draw.")
                    else
                        let seat = if Decks.isPersonal deck then Some recipient else None
                        let prep = DrawDecisions.prepare context package state issuer deck seat
                        let working = Evolve.speculate issuer state prep
                        let pile = Decks.pileFor deck seat
                        let supply = TableState.order pile working
                        let discard = TableState.discardOf pile
                        let discards = TableState.order discard working

                        let plan =
                            DrawRules.plan
                                context.Random
                                { rule with Quantity = Fixed n; HandLimit = DrawToCapacity }
                                None
                                supply
                                discards
                                [ { Seat = recipient; Hand = 0 } ]

                        if plan.Dealt.IsEmpty then
                            Error(Guards.invalid "There are no cards to offer.")
                        else
                            let offerId = OfferId(context.NewId ())
                            let offered = plan.Dealt |> List.map snd
                            let copyOf id = fst working.Cards[id]
                            let who = audience recipient

                            let recycle =
                                [ for id in plan.Recycled do
                                      yield Guards.decided who (CardMoved(copyOf id, InPile discard, InPile pile))
                                  if not plan.Recycled.IsEmpty then
                                      yield Guards.decided ServerOnly (PileOrderSet(pile, supply @ plan.Recycled)) ]

                            let moves = [ for id in offered -> Guards.decided who (CardMoved(copyOf id, InPile pile, Offered offerId)) ]

                            Ok(
                                prep
                                @ recycle
                                @ moves
                                @ [ Guards.decided who (OfferMade(offerId, recipient, min policy.Keep offered.Length, offered, policy.Remainder, pile))
                                    Guards.decided Table (DrawRecorded(awardId, recipient, rule.Id, n, offered.Length)) ]
                            )
            | _ -> Error(Guards.invalid "That is not a game master offer rule of this package."))

    /// The recipient chooses which offered cards to keep; the rest go on in
    /// the order they were offered (AV-116).
    let keep (catalog: DrawDecisions.Catalog) (state: TableState) (issuer: SeatId) (id: OfferId) (kept: CardCopyId list) =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ -> Guards.requireActive state)
        |> Result.bind (fun () ->
            match state.Offers |> Map.tryFind id with
            | None -> Error(Guards.invalid "That offer does not exist.")
            | Some offer when offer.Recipient <> issuer ->
                Error(Guards.refuse RejectionCode.wrongOwner "That offer is for another participant.")
            | Some offer when not offer.Open -> Error(Refusal.illegal "Choosing" "the offer was already resolved")
            | Some offer when (List.distinct kept).Length <> kept.Length -> Error(Guards.invalid "Each card can be kept once.")
            | Some offer when kept |> List.exists (fun c -> not (List.contains c offer.Offered)) ->
                Error(Guards.refuse RejectionCode.wrongSourceZone "You can keep only cards from this offer.")
            | Some offer when kept.Length <> offer.Keep -> Error(Guards.invalid $"Choose exactly {offer.Keep}.")
            | Some offer ->
                Guards.package catalog state
                |> Result.bind (fun package ->
                    let hand = (TableState.hand issuer state).Length

                    if package.Settings.HandLimit |> Option.exists (fun limit -> hand + kept.Length > limit) then
                        Error(Guards.invalid "Your hand has no room for that; discard first.")
                    else
                        let who = audience issuer
                        let copyOf c = fst state.Cards[c]
                        let rest = offer.Offered |> List.filter (fun c -> not (List.contains c kept))
                        let discard = TableState.discardOf offer.Source
                        let order = TableState.order offer.Source state

                        let keeps = [ for c in kept -> Guards.decided who (CardMoved(copyOf c, Offered id, InHand issuer)) ]

                        let rest' =
                            match offer.Remainder with
                            | DiscardRemainder -> [ for c in rest -> Guards.decided Table (CardMoved(copyOf c, Offered id, InPile discard)) ]
                            | BottomOfSource ->
                                [ for c in rest do
                                      yield Guards.decided who (CardMoved(copyOf c, Offered id, InPile offer.Source))
                                  yield Guards.decided ServerOnly (PileOrderSet(offer.Source, order @ rest)) ]
                            | TopOfSource ->
                                [ for c in rest do
                                      yield Guards.decided who (CardMoved(copyOf c, Offered id, InPile offer.Source))
                                  yield Guards.decided ServerOnly (PileOrderSet(offer.Source, rest @ order)) ]

                        Ok(keeps @ rest' @ [ Guards.decided who (OfferResolved(id, kept)) ])))
