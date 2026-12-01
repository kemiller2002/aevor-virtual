namespace Aevor.Persistence

open System
open System.Security.Cryptography
open System.Text
open System.Text.Json.Nodes
open Npgsql
open Aevor.Contracts

/// The GM-authorized portable recovery file (AV-130). It holds the complete
/// durable record of one room (room, events, receipts, checkpoints) and the
/// rules revision it depends on, and omits live credentials, invitations and
/// recovery codes. The record is encrypted with AES-256-GCM under a key
/// derived from the GM's passphrase (PBKDF2-SHA256), so hidden contents such
/// as deck order and private hands are unreadable without it; the GCM tag and
/// a SHA-256 of the plaintext protect its integrity. Import checks the format,
/// the rules dependency, the integrity and the completeness of the history
/// before it creates a new room: participants return through fresh
/// invitations and GM-authorized recovery, never with an old credential.
/// Result composition for the file checks.
type internal ResultBuilder() =
    member _.Bind(r: Result<'a, 'e>, f: 'a -> Result<'b, 'e>) = Result.bind f r
    member _.Return(x: 'a) : Result<'a, 'e> = Ok x
    member _.ReturnFrom(r: Result<'a, 'e>) = r

[<RequireQualifiedAccess>]
module RecoveryFile =
    [<Literal>]
    let Format = "aevor-recovery"

    [<Literal>]
    let Version = 1

    /// The durable tables a recovery file carries; credential tables never.
    let tables = [ "room"; "room_event"; "command_receipt"; "room_checkpoint" ]

    let private iterations = 600_000

    let private key (passphrase: string) (salt: byte array) (rounds: int) =
        Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, rounds, HashAlgorithmName.SHA256, 32)

    /// A JSON value of the expected type, or None (missing, null, other type).
    let private valueOf<'T> (node: JsonNode | null) : 'T option =
        match node with
        | null -> None
        | n ->
            try
                Some(n.GetValue<'T>())
            with
            | :? InvalidOperationException
            | :? FormatException -> None

    let private b64 (bytes: byte array) = Convert.ToBase64String bytes

    let private sha256 (text: string) =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).ToLowerInvariant()

    /// The rules revision a room pins, from its room row.
    let private rulesOf (rows: JsonObject) =
        match rows["room"] with
        | :? JsonArray as rooms when rooms.Count = 1 ->
            match rooms[0] with
            | null -> None
            | r ->
                match valueOf<string> r["rules_package"], valueOf<int> r["rules_revision"] with
                | Some package, Some revision ->
                    Some
                        { Package = PackageId package
                          Revision = revision }
                | _ -> None
        | _ -> None

    /// Encrypts a room's record. The passphrase must be at least 12 characters.
    let seal (passphrase: string) (room: RoomId) (rows: JsonObject) : Result<string, string> =
        if String.IsNullOrEmpty passphrase || passphrase.Length < 12 then
            Error "A recovery passphrase is at least 12 characters."
        else
            match rulesOf rows with
            | None -> Error "The room record is incomplete."
            | Some rules ->
                let (RoomId id) = room
                let plaintext = rows.ToJsonString()
                let salt = RandomNumberGenerator.GetBytes 16
                let nonce = RandomNumberGenerator.GetBytes 12
                let clear = Encoding.UTF8.GetBytes plaintext
                let cipher = Array.zeroCreate<byte> clear.Length
                let tag = Array.zeroCreate<byte> 16
                use aes = new AesGcm(key passphrase salt iterations, 16)
                aes.Encrypt(nonce, clear, cipher, tag)
                let (PackageId package) = rules.Package
                let file = JsonObject()
                file["format"] <- JsonValue.Create Format
                file["version"] <- JsonValue.Create Version
                file["sourceRoom"] <- JsonValue.Create id
                file["rulesPackage"] <- JsonValue.Create package
                file["rulesRevision"] <- JsonValue.Create rules.Revision
                file["kdf"] <- JsonValue.Create "PBKDF2-SHA256"
                file["iterations"] <- JsonValue.Create iterations
                file["salt"] <- JsonValue.Create(b64 salt)
                file["nonce"] <- JsonValue.Create(b64 nonce)
                file["tag"] <- JsonValue.Create(b64 tag)
                file["sha256"] <- JsonValue.Create(sha256 plaintext)
                file["ciphertext"] <- JsonValue.Create(b64 cipher)
                Ok(file.ToJsonString())

    let private field (file: JsonObject) (name: string) =
        match file[name] with
        | null -> Error $"The recovery file has no {name}."
        | node -> Ok(node.ToString())

    let private result = ResultBuilder()

    /// Header checks, decryption and integrity: the room's rows and the rules
    /// revision they depend on.
    let unseal (passphrase: string) (text: string) : Result<string * PackageRevision * JsonObject, string> =
        match (try JsonNode.Parse text with :? System.Text.Json.JsonException -> null) with
        | :? JsonObject as file ->
            result {
                let! format = field file "format"
                let! version = field file "version"

                do!
                    if format = Format && version = string Version then Ok()
                    else Error $"This is not an Aevor recovery file of version {Version}."

                let! room = field file "sourceRoom"
                let! package = field file "rulesPackage"
                let! revision = field file "rulesRevision"
                let! rounds = field file "iterations"
                let! salt = field file "salt"
                let! nonce = field file "nonce"
                let! tag = field file "tag"
                let! digest = field file "sha256"
                let! cipher = field file "ciphertext"

                let! plaintext =
                    try
                        let cipher = Convert.FromBase64String cipher
                        let clear = Array.zeroCreate<byte> cipher.Length
                        use aes = new AesGcm(key passphrase (Convert.FromBase64String salt) (int rounds), 16)
                        aes.Decrypt(Convert.FromBase64String nonce, cipher, Convert.FromBase64String tag, clear)
                        Ok(Encoding.UTF8.GetString clear)
                    with
                    | :? AuthenticationTagMismatchException
                    | :? CryptographicException -> Error "The passphrase is wrong or the file was altered."
                    | :? FormatException -> Error "The recovery file is damaged."

                do! if sha256 plaintext = digest then Ok() else Error "The recovery file failed its integrity check."

                let! rows =
                    match (try JsonNode.Parse plaintext with :? System.Text.Json.JsonException -> null) with
                    | :? JsonObject as rows -> Ok rows
                    | _ -> Error "The recovery file is damaged."

                return
                    room,
                    { Package = PackageId package
                      Revision = int revision },
                    rows
            }
        | _ -> Error "This is not an Aevor recovery file."

    let private rowsIn (rows: JsonObject) (table: string) =
        match rows[table] with
        | :? JsonArray as items -> items |> Seq.choose (fun n -> match n with :? JsonObject as o -> Some o | _ -> None) |> List.ofSeq
        | _ -> []

    /// The history is complete: one room row, and events 1..last_sequence
    /// without a gap, all of that room.
    let complete (room: string) (rows: JsonObject) : Result<unit, string> =
        let rooms = rowsIn rows "room"
        let events = rowsIn rows "room_event"

        let sequences =
            events |> List.choose (fun e -> valueOf<int64> e["sequence"]) |> List.sort

        let last =
            rooms |> List.tryHead |> Option.bind (fun r -> valueOf<int64> r["last_sequence"])

        let owned =
            tables
            |> List.forall (fun t -> rowsIn rows t |> List.forall (fun r -> valueOf<string> r["room_id"] = Some room))

        match last with
        | Some last when rooms.Length = 1 && owned && events.Length = sequences.Length && sequences = [ 1L .. last ] -> Ok()
        | _ -> Error "The recovery file's history is incomplete."

    /// The rows re-keyed to a new room id.
    let rekey (room: RoomId) (rows: JsonObject) : JsonObject =
        let (RoomId id) = room
        let copy = JsonObject()

        for table in tables do
            let items = JsonArray()

            for row in rowsIn rows table do
                match row.DeepClone() with
                | :? JsonObject as clone ->
                    clone["room_id"] <- JsonValue.Create id
                    items.Add clone
                | _ -> ()

            copy[table] <- items

        copy

    /// GM-authorized export of a room's encrypted recovery file.
    let export (source: NpgsqlDataSource) (room: RoomId) (passphrase: string) : Async<Result<string, string>> =
        async {
            let! rows = Backup.rowsOf source room tables
            return seal passphrase room rows
        }

    /// Validates a recovery file against the rules this server has and the
    /// completeness of its history, then creates it as a new room.
    let import
        (source: NpgsqlDataSource)
        (available: PackageRevision -> bool)
        (newRoom: RoomId)
        (passphrase: string)
        (text: string)
        : Async<Result<RoomId, string>> =
        match unseal passphrase text with
        | Error problem -> async { return Error problem }
        | Ok(_, rules, _) when not (available rules) ->
            let (PackageId package) = rules.Package
            async { return Error $"This server does not have the rules package {package} revision {rules.Revision}." }
        | Ok(room, _, rows) ->
            match complete room rows with
            | Error problem -> async { return Error problem }
            | Ok() ->
                let (RoomId id) = newRoom
                Backup.insert source id (rekey newRoom rows)
