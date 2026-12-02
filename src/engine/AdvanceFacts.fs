namespace Aevor.Engine

open Aevor.Contracts

/// What the client keeps of advancement events (AV-148, decision 16): the
/// requests still waiting for a game master, and the history text of the deck
/// and advancement events. Pure and free of the Facts record, so Facts only
/// delegates here.
type RequestFact =
    { Id: AdvancementRequestId
      Entity: EntityId
      Advancement: string
      By: SeatId }

[<RequireQualifiedAccess>]
module AdvanceFacts =
    let apply (event: RoomEvent) (requests: RequestFact list) : RequestFact list =
        match event with
        | AdvancementRequested(id, entity, advancement, _, by) -> requests @ [ { Id = id; Entity = entity; Advancement = advancement; By = by } ]
        | AdvancementDecided(id, _, _, _) -> requests |> List.filter (fun r -> r.Id <> id)
        | _ -> requests

    /// The events with a history line here.
    let handles (event: RoomEvent) =
        match event with
        | DeckChangeScheduled _ | DeckChangeApplied _ | AdvancementRequested _ | AdvancementDecided _ | AdvancementOverridden _ -> true
        | _ -> false

    /// The history line of a deck or advancement event, given how to name a character.
    let describe (owner: EntityId -> string) (seat: SeatId -> string) (event: RoomEvent) : string option =
        match event with
        | DeckChangeScheduled(entity, advancement, session, _, _, _) -> Some $"A deck change for {owner entity} ({advancement}) takes effect in session {session}."
        | DeckChangeApplied(entity, advancement, session, _, created, retired, outstanding, _) ->
            Some $"The deck of {owner entity} changed in session {session} ({advancement}): {created.Length} added, {retired.Length} retired, {outstanding.Length} still pending."
        | AdvancementRequested(_, entity, advancement, _, by) -> Some $"{seat by} asked to advance {owner entity} with {advancement}; a game master decides."
        | AdvancementDecided(_, true, _, by) -> Some $"{seat by} approved an advancement."
        | AdvancementDecided(_, false, reason, by) ->
            let why = reason |> Option.defaultValue "no reason given"
            Some $"{seat by} rejected an advancement: {why}."
        | AdvancementOverridden(entity, advancement, reason, _, by) -> Some $"{seat by} advanced {owner entity} with {advancement} past the rules: {reason}"
        | _ -> None
