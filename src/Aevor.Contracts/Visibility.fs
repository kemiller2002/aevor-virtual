namespace Aevor.Contracts

/// Who may see a piece of information (AV-021, AV-028, AV-061, AV-092,
/// AV-142). Every event, roll, card face and handout portion carries one.
/// Visibility is decided by the server when it projects; the client never
/// filters data it should not have received.
type Audience =
    /// Everyone seated at the table, including observers.
    | Table
    /// Game masters and co-game masters only.
    | GameMasters
    /// Exactly these seats; game masters see it only if listed.
    | Seats of Set<SeatId>
    /// These seats plus every game master.
    | SeatsAndGameMasters of Set<SeatId>
    /// Nobody: retained server-side (future deck order, unrevealed faces).
    | ServerOnly

[<RequireQualifiedAccess>]
module Audience =
    /// Pure visibility rule shared by command authorization, live delivery,
    /// snapshots, catch-up and history (AV-060: the same check everywhere).
    let admits (viewer: Viewer) (audience: Audience) =
        match audience with
        | Table -> true
        | GameMasters -> Role.isGameMaster viewer.Roles
        | Seats seats -> seats.Contains viewer.Seat
        | SeatsAndGameMasters seats -> seats.Contains viewer.Seat || Role.isGameMaster viewer.Roles
        | ServerOnly -> false

    /// Widening only: a reveal publishes to a larger audience and never hides
    /// what was already disclosed (AV-021, AV-050).
    let widen (current: Audience) (added: Audience) =
        match current, added with
        | ServerOnly, a
        | a, ServerOnly -> a
        | Table, _
        | _, Table -> Table
        | GameMasters, GameMasters -> GameMasters
        | Seats a, Seats b -> Seats(Set.union a b)
        | (Seats a | SeatsAndGameMasters a), (Seats b | SeatsAndGameMasters b) -> SeatsAndGameMasters(Set.union a b)
        | GameMasters, (Seats s | SeatsAndGameMasters s)
        | (Seats s | SeatsAndGameMasters s), GameMasters -> SeatsAndGameMasters s

/// A value together with the audience allowed to see it. Projection replaces
/// a hidden value with its redacted shape (for example a card back).
type Visible<'T> = { Audience: Audience; Value: 'T }
