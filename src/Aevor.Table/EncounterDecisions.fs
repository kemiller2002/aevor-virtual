namespace Aevor.Table

open Aevor.Contracts

/// Encounters and exchanges under GM control (AV-036, AV-029). Draw rules for
/// the start of an encounter and the start or end of an exchange are applied
/// from the package when the GM acts.
[<RequireQualifiedAccess>]
module EncounterDecisions =
    let private gmAndActive state issuer =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.requireActive state)

    let private draws catalog context state issuer occasion occurrence (previous: Decided list) =
        match Guards.package catalog state with
        | Error _ -> []
        | Ok package ->
            let working = Evolve.speculate issuer state previous
            DrawDecisions.award context package working issuer occasion occurrence None

    let start (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (issuer: SeatId) (name: string) =
        gmAndActive state issuer
        |> Result.bind (fun () ->
            if System.String.IsNullOrWhiteSpace name then
                Error(Guards.invalid "An encounter needs a name.")
            elif state.ActiveEncounter.IsSome then
                Error(Refusal.illegal "Starting an encounter" "another encounter is in progress")
            else
                let id = EncounterId(context.NewId ())
                let started = [ Guards.decided Table (EncounterStarted(id, name)) ]
                let (EncounterId raw) = id
                Ok(started @ draws catalog context state issuer StartOfEncounter raw started))

    let private active (state: TableState) (id: EncounterId) =
        match state.Encounters |> Map.tryFind id with
        | Some e when e.Outcome.IsNone -> Ok e
        | Some _ -> Error(Refusal.illegal "That" "the encounter has ended")
        | None -> Error(Guards.invalid "That encounter does not exist.")

    let advance (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (issuer: SeatId) (id: EncounterId) =
        gmAndActive state issuer
        |> Result.bind (fun () -> active state id)
        |> Result.map (fun encounter ->
            let (EncounterId raw) = id

            let closing =
                match encounter.Exchange with
                | Some(ExchangeId previous) -> draws catalog context state issuer EndOfExchange $"{raw}/{previous}" []
                | None -> []

            let exchange = ExchangeId $"ex-{encounter.Exchanges + 1}"
            let (ExchangeId e) = exchange
            let advanced =
                TableExtrasDecisions.expire state UntilEndOfExchange
                @ closing
                @ [ Guards.decided Table (ExchangeAdvanced(id, exchange)) ]
            advanced @ draws catalog context state issuer StartOfExchange $"{raw}/{e}" advanced)

    let finish (state: TableState) (issuer: SeatId) (id: EncounterId) (outcome: string) =
        gmAndActive state issuer
        |> Result.bind (fun () -> active state id)
        |> Result.bind (fun _ ->
            if System.String.IsNullOrWhiteSpace outcome then
                Error(Guards.invalid "Record the outcome to end the encounter.")
            else
                Ok(
                    TableExtrasDecisions.expire state UntilEndOfExchange
                    @ TableExtrasDecisions.expire state UntilEndOfEncounter
                    @ [ Guards.decided Table (EncounterEnded(id, outcome)) ]
                ))
