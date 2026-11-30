namespace Aevor.Contracts

/// A role is granted to a seat, never inferred from an account (AV-007,
/// AV-160). Sign-in alone grants no role.
type Role =
    | GameMaster
    | CoGameMaster
    | Player
    | Observer

/// The seat lifecycle states (Ordo model `seat`, .echelon/state-model.json).
type SeatState =
    | Invited
    | Occupied
    | Disconnected
    | Removed

type Seat =
    { Id: SeatId
      DisplayName: string
      Roles: Set<Role>
      State: SeatState
      /// Credential generation: recovery on a replacement device increments it
      /// and invalidates every older credential (AV-003, AV-005).
      CredentialGeneration: int }

/// The room lifecycle states (Ordo model `room`).
type RoomState =
    | Open
    | Active
    | Paused
    | Ended

/// Who is reading or acting. The session host resolves it from a verified seat
/// credential before any command or read is evaluated (AV-060).
type Viewer =
    { Seat: SeatId
      Roles: Set<Role> }

[<RequireQualifiedAccess>]
module Role =
    let isGameMaster (roles: Set<Role>) =
        roles.Contains GameMaster || roles.Contains CoGameMaster
