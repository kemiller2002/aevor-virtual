namespace Aevor.Server

open Aevor.Contracts
open Aevor.Research
open Aevor.Session

/// Practice rooms never reach the durable store (AV-138). A room whose id
/// carries the reserved `practice-` prefix is decided against, and keeps its
/// events, checkpoints and credentials in memory only: the PostgreSQL
/// adapters are never handed one, so practice can write nothing there and is
/// forgotten on restart.
[<RequireQualifiedAccess>]
module PracticeRouting =
    let private pick (room: RoomId) (practice: 'a) (durable: 'a) = if Practice.isPractice room then practice else durable

    let events (practice: EventStore) (durable: EventStore) : EventStore =
        let first (ask: EventStore -> Async<'t option>) =
            async {
                match! ask practice with
                | Some found -> return Some found
                | None -> return! ask durable
            }

        { ReadAfter = fun room after -> (pick room practice durable).ReadAfter room after
          Append = fun room expected command events -> (pick room practice durable).Append room expected command events
          OutcomeOf = fun id -> first (fun s -> s.OutcomeOf id)
          RecordRejection = fun command rejection -> (pick command.Room practice durable).RecordRejection command rejection
          ReceiptOf = fun id -> first (fun s -> s.ReceiptOf id) }

    let checkpoints (practice: CheckpointStore) (durable: CheckpointStore) : CheckpointStore =
        { Latest = fun room -> (pick room practice durable).Latest room
          Save = fun room sequence state -> (pick room practice durable).Save room sequence state }

    let access (practice: AccessStore) (durable: AccessStore) : AccessStore =
        { SaveCredential = fun room seat generation hash -> (pick room practice durable).SaveCredential room seat generation hash
          FindCredential =
            fun hash ->
                async {
                    match! practice.FindCredential hash with
                    | Some found -> return Some found
                    | None -> return! durable.FindCredential hash
                }
          HasCredential = fun room seat generation -> (pick room practice durable).HasCredential room seat generation
          RevokeSeat = fun room seat -> (pick room practice durable).RevokeSeat room seat
          RevokeBefore = fun room seat generation -> (pick room practice durable).RevokeBefore room seat generation
          SaveInvite = fun room id hash -> (pick room practice durable).SaveInvite room id hash
          InviteValid = fun room invite -> (pick room practice durable).InviteValid room invite
          RevokeInvite = fun room id -> (pick room practice durable).RevokeInvite room id
          SaveRecovery = fun room seat generation hash -> (pick room practice durable).SaveRecovery room seat generation hash
          RedeemRecovery = fun room code -> (pick room practice durable).RedeemRecovery room code }
