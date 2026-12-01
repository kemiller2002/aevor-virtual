namespace Aevor.Engine

open Aevor.Contracts
open Limen.Routing

/// The application's navigable views (SAF-URL-1..10). The URL is the source of
/// truth: the engine adopts the location the Limen kernel reports, renders the
/// view it names, and moves only through Navigation effects. Routes live in the
/// hash (`index.html#/...`), so a reloaded or pasted deep link never 404s on
/// GitHub Pages (DF-LIMEN-2026-0006). Extend `Place`, the table, `toTarget` and
/// `ofMatch` together, and regenerate `.echelon/routes.json` with
/// `Routes.inventory` (the inventory test fails until you do).
///
/// The URL names the room and never a credential: admission and seat
/// credentials stay out of every shareable address (AV-154).
type Place =
    /// Landing: a clear route to create or join (AV-087).
    | Landing
    /// A game master creates a room (AV-001).
    | Create
    /// The canonical join link (AV-002).
    | Join of RoomId * invite: string option
    /// The table: the player or GM view, chosen by the seat's roles.
    | Room of RoomId
    /// The printable view of the table: rules reference, the cards and
    /// handouts this viewer may see (AV-059, AV-106, AV-156).
    | Print of RoomId

/// The validated route table and the typed codec over it.
type Routing =
    { Table: RouteTable
      Codec: RouteCodec<Place> }

[<RequireQualifiedAccess>]
module Routes =
    /// Hash mode: static hosting with relative links and no base href.
    let mode = LocationMode.Hash

    /// Interface guards decide what the interface shows, never access.
    let guard: string -> Match -> GuardDecision = Router.allowAll

    let private toTarget (place: Place) : Target =
        let named route (RoomId room) =
            { Route = route; Params = Map [ "room", Value.Text room ]; Query = Map.empty }

        match place with
        | Landing -> { Route = "home"; Params = Map.empty; Query = Map.empty }
        | Create -> { Route = "create"; Params = Map.empty; Query = Map.empty }
        | Join(room, invite) ->
            let target = named "join" room
            { target with Query = invite |> Option.map (fun i -> Map [ "invite", Value.Text i ]) |> Option.defaultValue Map.empty }
        | Room room -> named "table" room
        | Print room -> named "print" room

    let private ofMatch (matched: Match) : Result<Place, string> =
        let parameters = matched.Chain |> List.collect (fun level -> Map.toList level.Params) |> Map.ofList

        let room () =
            match parameters.TryFind "room" with
            | Some(Value.Text text) when text <> "" -> Ok(RoomId text)
            | _ -> Error "the room is missing"

        match matched.Route with
        | "home" -> Ok Landing
        | "create" -> Ok Create
        | "join" ->
            let invite = match matched.Query.TryFind "invite" with | Some(Value.Text i) when i <> "" -> Some i | _ -> None
            room () |> Result.map (fun r -> Join(r, invite))
        | "table" -> room () |> Result.map Room
        | "print" -> room () |> Result.map Print
        | route -> Error $"unmapped route {route}"

    /// The URL space as a value, validated when it is defined: a problem is a
    /// DefinitionError, never an exception.
    let define () : Result<Routing, DefinitionError list> =
        RouteTable.define
            [ Route.create "home" ""
              Route.create "create" "create"
              { Route.create "join" "join/{room}" with Query = [ QueryParam.optional "invite" ParamType.String ] }
              Route.create "table" "room/{room}"
              Route.create "print" "room/{room}/print"
              { Route.create "signIn" "sign-in" with
                  ReturnTarget = false
                  Query = [ QueryParam.optional ReturnTo.parameter ParamType.String ] }
              Route.create "notFound" "{*rest}" ]
            []
            { Home = "home"
              SignIn = Some "signIn"
              NotFound = Some "notFound" }
        |> Result.map (fun table ->
            { Table = table
              Codec = RouteCodec.create table toTarget ofMatch })

    /// A routed location ("/path?query") to its view, or the typed reason it
    /// is not one: NotFound, NotPermitted, Invalid, Malformed, RedirectLoop or
    /// Unmapped. Render each; none is a blank page or another view.
    let parse (routing: Routing) (location: string) : Result<Place, RouteError> =
        RouteCodec.parse routing.Codec guard location

    /// A view to its one canonical location.
    let format (routing: Routing) (place: Place) : Result<string, BuildError> = RouteCodec.format routing.Codec place

    /// A deep link (Initialize) or Back/Forward (LocationChanged): never a push,
    /// at most a replace to the canonical form.
    let adopt (routing: Routing) (state: RouterState) (location: string) =
        RouteCodec.adopt routing.Codec guard state location

    /// Moving to another place: a push.
    let navigate (routing: Routing) (state: RouterState) (place: Place) = RouteCodec.navigate routing.Codec state place

    /// Refining the current view (filter, sort, search, tab, page, period): a
    /// replace, so Back steps between places.
    let refine (routing: Routing) (state: RouterState) (place: Place) = RouteCodec.refine routing.Codec state place

    /// The sign-in location that keeps `location` as its return target.
    let signInFor (routing: Routing) (location: string) : Result<string, BuildError> =
        ReturnTo.signIn routing.Table (ReturnTo.capture routing.Table location)

    /// Where to go after sign-in: the kept target when it is still allowed,
    /// otherwise home. Apply it with Navigation.replace.
    let afterSignIn (routing: Routing) (target: string option) : string = ReturnTo.resume routing.Table guard target

    /// The absolute URL "Copy link" writes with the Core Clipboard effect.
    let share (page: PageLocation) (location: string) : string = Link.share mode page location

    /// `.echelon/routes.json` (echelon.routes/v1), byte for byte.
    let inventory (routing: Routing) : string = Inventory.render mode routing.Table
