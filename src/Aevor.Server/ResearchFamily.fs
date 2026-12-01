namespace Aevor.Server

open Aevor.Contracts
open Aevor.Persistence
open Aevor.Research

/// What research reads need to know about the family of a room: every
/// member's consent records (read from events when asked, never from a
/// checkpoint) and the room's place in the family (DF-AEVOR-2026-0019 items 5, 9).
type FamilyView =
    { Consent: ConsentRecord list
      /// None when lineage cannot be read: the export then says so explicitly.
      Lineage: RoomLineage option }

[<RequireQualifiedAccess>]
module ResearchFamily =
    /// The path from the root down to `room`, from the members' parent links.
    let private lineageOf (members: FamilyMember list) (room: RoomId) : RoomLineage option =
        let byRoom = members |> List.map (fun m -> m.Room, m) |> Map.ofList

        let rec up (current: RoomId) (acc: BranchStep list) (guard: int) =
            match Map.tryFind current byRoom with
            | None -> None
            | Some m ->
                let acc = { Room = current; Boundary = m.Boundary } :: acc

                match m.Parent with
                | None -> Some { Steps = acc }
                | Some parent when guard > 0 -> up parent acc (guard - 1)
                | Some _ -> None

        up room [] 1000

    /// Read at the moment of the call: the family as it is now, each member's
    /// events as stored, so a withdrawal made in any member a moment ago counts.
    let load (host: SessionHost) (room: RoomId) (own: EventEnvelope list) : Async<FamilyView> =
        async {
            match host.Family with
            | None ->
                // Without the durable store a room cannot be forked: it is its own family.
                return
                    { Consent = FamilyConsent.records [ own ]
                      Lineage = Some(ExportLineage.standalone room) }
            | Some family ->
                let! members = family.Members room

                let! streams =
                    members
                    |> List.map (fun m ->
                        if m.Room = room then async { return own } else host.Pipeline.Store.ReadAfter m.Room Sequence.zero)
                    |> Async.Parallel

                return
                    { Consent = FamilyConsent.records (List.ofArray streams)
                      Lineage = lineageOf members room }
        }
