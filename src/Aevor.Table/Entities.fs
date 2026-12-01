namespace Aevor.Table

open Aevor.Contracts

/// A creature's compact reference (AV-038): its name, the balances it uses
/// (pooled ones from its group), its active conditions and only the
/// capabilities those conditions leave active.
type CompactReference =
    { Entity: EntityId
      Name: string
      Group: string option
      Resources: (string * int) list
      Conditions: string list
      Capabilities: CapabilityDefinition list }

/// Creatures, groups and turns as the table holds them (AV-037, AV-038).
[<RequireQualifiedAccess>]
module Entities =
    let entity (id: EntityId) (name: string) (capabilities: CapabilityDefinition list) : Character =
        { Id = id
          Name = name
          Owner = None
          Resources = Map.empty
          Conditions = Map.empty
          Abilities = []
          Occupation = None
          Capabilities = capabilities
          Group = None
          Advancements = []
          Possessions = [] }

    let groupOf (state: TableState) (id: EntityId) =
        state.Characters
        |> Map.tryFind id
        |> Option.bind _.Group
        |> Option.bind state.Groups.TryFind

    /// The entity that holds a resource's balance: the group for a pooled
    /// resource, otherwise the entity itself.
    let poolFor (state: TableState) (id: EntityId) (resource: string) =
        match groupOf state id with
        | Some g when List.contains resource g.Pooled -> g.Id
        | _ -> id

    let balance (package: RulesPackage) (state: TableState) (id: EntityId) (resource: string) =
        state.Characters
        |> Map.tryFind (poolFor state id resource)
        |> Option.map (fun c -> TableState.balance package c resource)
        |> Option.defaultValue 0

    /// Active conditions: the entity's own and its group's.
    let conditions (state: TableState) (id: EntityId) : Set<string> =
        let own (e: EntityId) =
            state.Characters |> Map.tryFind e |> Option.map (fun c -> c.Conditions.Keys |> Set.ofSeq) |> Option.defaultValue Set.empty

        own id + (groupOf state id |> Option.map (fun g -> own g.Id) |> Option.defaultValue Set.empty)

    /// The compact reference of one entity (AV-038), or None if it does not
    /// exist.
    let reference (package: RulesPackage) (state: TableState) (id: EntityId) : CompactReference option =
        state.Characters
        |> Map.tryFind id
        |> Option.map (fun c ->
            let active = conditions state id

            { Entity = id
              Name = c.Name
              Group = groupOf state id |> Option.map _.Name
              Resources = package.Resources |> List.map (fun r -> r.Label, balance package state id r.Id)
              Conditions = active |> Set.toList
              Capabilities = c.Capabilities |> List.filter (Capability.isActive active) })

    /// Whether a seat controls an entity's turn: its owner, or a game master
    /// for an entity no seat owns.
    let controls (state: TableState) (viewer: Viewer) (id: EntityId) =
        match state.Characters |> Map.tryFind id |> Option.bind _.Owner with
        | Some owner -> owner = viewer.Seat
        | None -> Role.isGameMaster viewer.Roles

    let private next (order: EntityId list) (current: EntityId) =
        match order |> List.tryFindIndex ((=) current) with
        | Some i when i + 1 < order.Length -> order[i + 1]
        | _ -> List.head order

    /// The entity whose turn follows the current one; the order wraps.
    let nextTurn (turns: TurnState) = next turns.Order turns.Current

    /// The state change of the creature, group and turn events.
    let apply (state: TableState) (event: RoomEvent) : TableState =
        match event with
        | CreatureAdded(id, name, capabilities) -> { state with Characters = state.Characters.Add(id, entity id name capabilities) }
        // A creature joins by name; its capabilities follow for game masters (DF-AEVOR-2026-0020).
        | CreatureIntroduced(id, name) -> { state with Characters = state.Characters.Add(id, entity id name []) }
        | CreatureCapabilitiesSet(id, capabilities) ->
            { state with Characters = state.Characters |> Map.change id (Option.map (fun c -> { c with Capabilities = capabilities })) }
        | GroupDisbanded group ->
            let members = state.Groups |> Map.tryFind group |> Option.map _.Members |> Option.defaultValue []
            { state with
                Groups = state.Groups.Remove group
                Characters = members |> List.fold (fun cs m -> cs |> Map.change m (Option.map (fun c -> { c with Group = None }))) (state.Characters.Remove group) }
        | GroupMemberRemoved(group, removed) ->
            { state with
                Groups = state.Groups |> Map.change group (Option.map (fun g -> { g with Members = g.Members |> List.filter ((<>) removed) }))
                Characters = state.Characters |> Map.change removed (Option.map (fun c -> { c with Group = None })) }
        | GroupFormed(id, name, members, pooled) ->
            { state with
                Groups = state.Groups.Add(id, { Id = id; Name = name; Members = members; Pooled = pooled })
                Characters =
                    members
                    |> List.fold
                        (fun (characters: Map<EntityId, Character>) m -> characters |> Map.change m (Option.map (fun c -> { c with Group = Some id })))
                        (state.Characters.Add(id, entity id name [])) }
        | TurnOrderSet(encounter, order) ->
            { state with
                Turns =
                    Some
                        { Encounter = encounter
                          Order = order
                          Current = List.head order
                          Deadline = None
                          Prompt = None } }
        | TurnStarted(encounter, id, deadline, prompt) ->
            { state with
                Turns =
                    state.Turns
                    |> Option.filter (fun t -> t.Encounter = encounter)
                    |> Option.map (fun t -> { t with Current = id; Deadline = deadline; Prompt = prompt }) }
        | _ -> state
