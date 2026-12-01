namespace Aevor.Session

open System
open System.Security.Cryptography
open System.Text

/// The host-only key of the operational correlation id (OWNER decision 18).
/// It is a secret of the deployment, never stored in the database, never
/// printed, and never part of an export or a metric.
type CorrelationKey = private CorrelationKey of byte[]

/// The opaque, non-joinable id that ties fault-log rows to one room for
/// diagnosis. It is the first 16 bytes, in hex, of HMAC-SHA256 under the host's
/// key over the room id: without the key nothing links it to a room id, it is
/// not a room id, and it grants no access. An operator who holds the key and
/// has a room id recomputes it (deploy/room-correlation.sh).
[<RequireQualifiedAccess>]
module OperationalCorrelation =
    /// Settings refuse a shorter key.
    [<Literal>]
    let MinimumKeyLength = 32

    /// A key is usable only when it is long enough not to be guessed.
    let keyFrom (value: string) : CorrelationKey option =
        if String.IsNullOrWhiteSpace value || value.Trim().Length < MinimumKeyLength then
            None
        else
            Some(CorrelationKey(Encoding.UTF8.GetBytes(value.Trim())))

    /// Fixed prefix, so the same key cannot be reused to compute another kind of id.
    [<Literal>]
    let private Context = "aevor.operational-correlation.room:"

    let ofRoom (CorrelationKey key) (room: string) : string =
        HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(Context + room)) |> Array.take 16 |> Convert.ToHexStringLower
