namespace Aevor.Research

open System
open System.Security.Cryptography
open System.Text
open Aevor.Contracts

/// Someone other than the custodian who may hold an export, and why.
type Holder = { Name: string; Purpose: string }

/// A copy made from an export. It expires with the export it came from.
type DerivedCopy =
    { Description: string
      Location: string
      Deleted: DateTimeOffset option }

/// What the custodian did about a participant's withdrawal for one export.
type WithdrawalOutcome =
    | Deleted
    | Regenerated
    /// The copy was never held outside the host, or is already deleted.
    | NotHeld

/// A participant of an export, by a salted key that is not a seat id, a room id
/// or a code that appears in any export, and the scopes they contributed under.
/// The key lets the host find the exports a withdrawal reaches; nothing else.
type Contributor = { Key: string; Scopes: ConsentScope list }

type PendingWithdrawal =
    { Key: string
      At: DateTimeOffset
      Outcome: (WithdrawalOutcome * DateTimeOffset) option }

/// One export in the register (DF-AEVOR-2026-0019 item 8): the id, the
/// custodian, who else may hold it and for what, when it was made and when it
/// must be gone, where it is kept, whether its deletion was confirmed, its
/// derived copies, and the withdrawals that reach it.
type RegisterEntry =
    { ExportId: string
      Custodian: string
      Holders: Holder list
      CreatedAt: DateTimeOffset
      ExpiresAt: DateTimeOffset
      Location: string option
      DeletionConfirmed: DateTimeOffset option
      Derived: DerivedCopy list
      Family: string
      Contributors: Contributor list
      Withdrawals: PendingWithdrawal list }

/// What the custodian (and only the custodian) records.
type RegisterAction =
    | SetLocation of location: string
    | AddHolder of name: string * purpose: string
    | AddDerivedCopy of description: string * location: string
    | DeleteDerivedCopy of description: string
    | ConfirmDeletion
    | RecordWithdrawalOutcome of key: string * WithdrawalOutcome

[<RequireQualifiedAccess>]
module ExportRegister =
    /// The initial export custodian. No other detail about them is recorded.
    [<Literal>]
    let Custodian = "Kevin Miller"

    /// The pilot working-copy retention limit: 90 days from creation. A project
    /// policy decision, not a legal requirement (DF-AEVOR-2026-0019 item 8).
    let retention = TimeSpan.FromDays 90.0

    /// The key a withdrawal uses to find the exports a participant is in: a
    /// salted hash of the family and the inherited seat. Never exported.
    let contributorKey (salt: string) (lineage: RoomLineage) (SeatId seat) =
        let root = (ExportLineage.root lineage) |> fun (RoomId r) -> r
        let text = String.concat "|" [ salt; "contributor"; root; seat ]
        "C-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).Substring(0, 16).ToLowerInvariant()

    let create (id: string) (at: DateTimeOffset) (family: string) (contributors: Contributor list) : RegisterEntry =
        { ExportId = id
          Custodian = Custodian
          Holders = []
          CreatedAt = at
          ExpiresAt = at + retention
          Location = None
          DeletionConfirmed = None
          Derived = []
          Family = family
          Contributors = contributors
          Withdrawals = [] }

    /// A derived copy is kept under the original's expiry, never beyond it.
    let derivedExpiry (entry: RegisterEntry) = entry.ExpiresAt

    /// Past its expiry and not confirmed deleted: the custodian owes a deletion.
    let overdue (now: DateTimeOffset) (entry: RegisterEntry) = entry.DeletionConfirmed.IsNone && now >= entry.ExpiresAt

    let private nonEmpty (what: string) (value: string) =
        if String.IsNullOrWhiteSpace value then Error $"{what} is required" else Ok(value.Trim())

    /// The custodian's records. An additional holder is named individually and
    /// states a purpose; the register records it, and it must be disclosed in the
    /// consent materials before access (policy the register cannot check).
    let apply (now: DateTimeOffset) (action: RegisterAction) (entry: RegisterEntry) : Result<RegisterEntry, string> =
        match action with
        | SetLocation location -> nonEmpty "A storage location" location |> Result.map (fun l -> { entry with Location = Some l })
        | AddHolder(name, purpose) ->
            match nonEmpty "A holder's name" name, nonEmpty "A holder's purpose" purpose with
            | Ok n, Ok p when entry.Holders |> List.exists (fun h -> h.Name = n) -> Error $"{n} is already a holder"
            | Ok n, Ok p -> Ok { entry with Holders = entry.Holders @ [ { Name = n; Purpose = p } ] }
            | Error e, _
            | _, Error e -> Error e
        | AddDerivedCopy(description, location) ->
            match nonEmpty "A description" description, nonEmpty "A location" location with
            | Ok d, Ok l -> Ok { entry with Derived = entry.Derived @ [ { Description = d; Location = l; Deleted = None } ] }
            | Error e, _
            | _, Error e -> Error e
        | DeleteDerivedCopy description ->
            if entry.Derived |> List.exists (fun d -> d.Description = description) then
                Ok { entry with Derived = entry.Derived |> List.map (fun d -> if d.Description = description then { d with Deleted = Some now } else d) }
            else
                Error "There is no such derived copy"
        | ConfirmDeletion ->
            // The export is gone only when its derived copies are too.
            if entry.Derived |> List.exists (fun d -> d.Deleted.IsNone) then Error "Delete the derived copies first"
            else Ok { entry with DeletionConfirmed = Some now }
        | RecordWithdrawalOutcome(key, outcome) ->
            if entry.Withdrawals |> List.exists (fun w -> w.Key = key) then
                Ok { entry with Withdrawals = entry.Withdrawals |> List.map (fun w -> if w.Key = key then { w with Outcome = Some(outcome, now) } else w) }
            else
                Error "No withdrawal with that key reaches this export"

    /// A withdrawal of a participant: every export that holds them and has not been
    /// deleted now records a pending withdrawal, to be resolved by deleting or
    /// regenerating the copy and recording the outcome. Returns the changed ids.
    let withdraw (key: string) (remaining: ConsentScope list) (at: DateTimeOffset) (entries: RegisterEntry list) : RegisterEntry list * string list =
        let reaches (e: RegisterEntry) =
            e.DeletionConfirmed.IsNone
            && e.CreatedAt <= at
            && e.Contributors |> List.exists (fun c -> c.Key = key && c.Scopes |> List.exists (fun s -> not (List.contains s remaining)))
            && not (e.Withdrawals |> List.exists (fun w -> w.Key = key && w.Outcome.IsNone))

        let changed = entries |> List.filter reaches |> List.map _.ExportId

        entries
        |> List.map (fun e ->
            if List.contains e.ExportId changed then { e with Withdrawals = e.Withdrawals @ [ { Key = key; At = at; Outcome = None } ] } else e),
        changed

    /// Withdrawals recorded and not yet resolved.
    let unresolved (entries: RegisterEntry list) =
        entries |> List.collect (fun e -> e.Withdrawals |> List.filter (fun w -> w.Outcome.IsNone) |> List.map (fun w -> e.ExportId, w))
