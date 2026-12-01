namespace Aevor.Table

open Aevor.Contracts

/// Admission, removal, recovery and roles (AV-002..AV-005, AV-007). The domain
/// decides only which seat and room transitions are legal and emits the
/// events; credentials belong to the session host. A recovery emits the next
/// credential generation, which is what invalidates the older credentials.
[<RequireQualifiedAccess>]
module SeatDecisions =
    let private table event = [ Guards.decided Table event ]

    let private notEnded (state: TableState) =
        match state.State with
        | Ended -> Error(Refusal.illegal "Seat changes" "the session has ended")
        | _ -> Ok()

    let private target (state: TableState) (seat: SeatId) : Result<Seat, Refusal> =
        match state.Seats |> Map.tryFind seat with
        | Some s when s.State <> Removed -> Ok s
        | _ -> Error(Guards.invalid "That seat is not at this table.")

    /// Roles and the removal of a game master are the game master's own:
    /// a co-game master runs the table but cannot promote itself or remove the
    /// seat that granted it the role (AV-007).
    let private requirePrimary (state: TableState) (issuer: SeatId) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun v ->
            if v.Roles.Contains GameMaster then
                Ok v
            else
                Error(Guards.refuse RejectionCode.notAuthorized "Only a game master can change roles."))

    let claim (state: TableState) (issuer: SeatId) (name: string) =
        if not state.AdmissionOpen then
            Error(Guards.refuse RejectionCode.notAuthorized $"Admission is closed; {name} cannot take a seat.")
        elif System.String.IsNullOrWhiteSpace name then
            Error(Guards.invalid "Choose a name to take a seat.")
        else
            match state.Seats |> Map.tryFind issuer with
            | Some s when s.State = Removed ->
                Error(Guards.refuse RejectionCode.notAuthorized "That seat was removed and cannot be claimed again.")
            | Some _ -> Error(Refusal.illegal "Claiming a seat" "it is already taken")
            | None ->
                notEnded state
                |> Result.bind (fun () -> SeatLifecycle.transition SeatLifecycle.create SeatLifecycle.Claim)
                |> Result.map (fun _ -> table (SeatClaimed(issuer, name)))

    let closeAdmission (state: TableState) (issuer: SeatId) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> notEnded state)
        |> Result.bind (fun () ->
            if state.AdmissionOpen then Ok(table AdmissionClosed) else Error(Refusal.illegal "Closing admission" "it is already closed"))

    let reopenAdmission (state: TableState) (issuer: SeatId) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> notEnded state)
        |> Result.bind (fun () ->
            if state.AdmissionOpen then Error(Refusal.illegal "Reopening admission" "it is already open") else Ok(table AdmissionReopened))

    /// A game master removes any seat; a participant may remove their own.
    /// The last game master cannot be removed (AV-007).
    let remove (state: TableState) (issuer: SeatId) (seat: SeatId) =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ ->
            if seat <> issuer then
                let holdsGameMaster = state.Seats |> Map.tryFind seat |> Option.exists (fun s -> s.Roles.Contains GameMaster)

                (if holdsGameMaster then requirePrimary state issuer else Guards.requireGameMaster state issuer)
                |> Result.map ignore
            else
                Ok())
        |> Result.bind (fun () -> target state seat)
        |> Result.bind (fun s -> SeatLifecycle.transition s.State SeatLifecycle.Remove)
        |> Result.bind (fun _ -> SeatLifecycle.guardLastGameMaster (state.Seats |> Map.values |> List.ofSeq) seat)
        |> Result.map (fun () -> table (SeatRemoved seat))

    /// Game-master-authorized recovery for a replacement device: the next
    /// credential generation supersedes every older one (AV-003, AV-005).
    let recover (state: TableState) (issuer: SeatId) (seat: SeatId) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> notEnded state)
        |> Result.bind (fun () -> target state seat)
        |> Result.bind (fun s ->
            SeatLifecycle.transition s.State SeatLifecycle.Recover
            |> Result.map (fun _ -> table (SeatRecovered(seat, s.CredentialGeneration + 1))))

    let grant (state: TableState) (issuer: SeatId) (seat: SeatId) (role: Role) =
        requirePrimary state issuer
        |> Result.bind (fun _ -> target state seat)
        |> Result.bind (fun s ->
            if s.Roles.Contains role then Error(Guards.invalid "That seat already has the role.") else Ok(table (RoleGranted(seat, role))))

    let revoke (state: TableState) (issuer: SeatId) (seat: SeatId) (role: Role) =
        requirePrimary state issuer
        |> Result.bind (fun _ -> target state seat)
        |> Result.bind (fun s ->
            if not (s.Roles.Contains role) then
                Error(Guards.invalid "That seat does not have the role.")
            elif role = GameMaster then
                SeatLifecycle.guardLastGameMaster (state.Seats |> Map.values |> List.ofSeq) seat
                |> Result.map (fun () -> table (RoleRevoked(seat, role)))
            else
                Ok(table (RoleRevoked(seat, role))))
