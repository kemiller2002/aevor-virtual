namespace Aevor.Research

open System
open System.Security.Cryptography
open System.Text
open Aevor.Contracts

/// One room on the path from a family's root to the exported room, and the
/// sequence it shares with its parent (`None` for the root).
type BranchStep =
    { Room: RoomId
      Boundary: Sequence option }

/// Where an exported room sits in its family (DF-AEVOR-2026-0011): the root
/// first, the exported room last. Held by the host; only opaque codes derived
/// from it reach an export.
type RoomLineage = { Steps: BranchStep list }

/// Opaque research identifiers for a fork family (DF-AEVOR-2026-0019 item 9).
/// Every identifier is a salted hash, so none of them is a room id, a seat id,
/// a credential or a payload, and none can be reversed. They serve de-duplication
/// of inherited events and the reading of provenance, nothing else.
[<RequireQualifiedAccess>]
module ExportLineage =
    let private code (salt: string) (tag: string) (parts: string list) =
        let text = String.concat "|" (salt :: tag :: parts)
        tag + "-" + (Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).Substring(0, 12).ToLowerInvariant())

    let private raw (RoomId room) = room

    /// A room that is its own family: no fork above it, none known below.
    let standalone (room: RoomId) = { Steps = [ { Room = room; Boundary = None } ] }

    let root (lineage: RoomLineage) = (List.head lineage.Steps).Room
    let self (lineage: RoomLineage) = (List.last lineage.Steps)

    let family (salt: string) (lineage: RoomLineage) = code salt "fam" [ raw (root lineage) ]

    /// The code of a branch (a room) within the family.
    let branch (salt: string) (lineage: RoomLineage) (room: RoomId) = code salt "br" [ raw (root lineage); raw room ]

    /// The code of an event's origin: the same in the room that wrote it and in
    /// every fork that inherited it, different for every independent event.
    let origin (salt: string) (lineage: RoomLineage) (EventId id) = code salt "ev" [ raw (root lineage); string id ]

    /// Whether an event of the exported room is inherited: it lies at or before
    /// the boundary the room shares with its parent.
    let inherited (lineage: RoomLineage) (sequence: Sequence) =
        match (self lineage).Boundary with
        | Some boundary -> Sequence.value sequence <= Sequence.value boundary
        | None -> false

    /// The lineage fields of an export, or the explicit marker that none is known.
    let describe (salt: string) (lineage: RoomLineage option) : obj | null =
        match lineage with
        | None -> box "unknown"
        | Some l ->
            let me = self l
            let ancestors = l.Steps |> List.take (l.Steps.Length - 1)

            let parent: string | null =
                match List.tryLast ancestors with
                | Some s -> branch salt l s.Room
                | None -> null

            box
                {| family = family salt l
                   branch = branch salt l me.Room
                   parent = parent
                   boundary = me.Boundary |> Option.map Sequence.value |> Option.toNullable
                   ancestry = ancestors |> List.map (fun s -> {| branch = branch salt l s.Room; boundary = s.Boundary |> Option.map Sequence.value |> Option.toNullable |}) |}
