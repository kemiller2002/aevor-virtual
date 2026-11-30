namespace Aevor.Persistence

open System.Text.Json.Nodes
open Aevor.Contracts
open Aevor.Session

/// The stored event payload (AV-080). Stored rows are never rewritten: a row
/// of an older `schema_version` is upcast on read, one version at a time, by
/// the upcasters below; a row newer than this server is refused rather than
/// misread.
[<RequireQualifiedAccess>]
module EventCodec =
    let current = Schema.EventSchemaVersion

    /// From version n to n+1, over the JSON document. Version 1 is the first.
    let upcasters: Map<int, JsonNode -> JsonNode> = Map.empty

    let encode (event: RoomEvent) = current, Codec.encode event

    let decode (version: int) (payload: string) : Result<RoomEvent, string> =
        if version > current then
            Error $"Event schema version {version} is newer than this server ({current})."
        elif version < 1 then
            Error $"Event schema version {version} is not valid."
        else
            let step (node: JsonNode) v =
                match upcasters.TryFind v with
                | Some up -> up node
                | None -> node

            match (try JsonNode.Parse payload with :? System.Text.Json.JsonException -> null) with
            | null -> Error "The stored event is not a JSON document."
            | node ->
                let latest = [ version .. current - 1 ] |> List.fold step node
                Codec.decode<RoomEvent> (latest.ToJsonString())
