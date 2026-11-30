namespace Aevor.Engine

open Limen.Routing

/// The application's navigable views (SAF-URL-1..10). The URL is the source of
/// truth: the engine adopts the location the Limen kernel reports, renders the
/// view it names, and moves only through Navigation effects. Routes live in the
/// hash (`index.html#/...`), so a reloaded or pasted deep link never 404s on
/// GitHub Pages (DF-LIMEN-2026-0006). Extend `View`, the table, `toTarget` and
/// `ofMatch` together, and regenerate `.echelon/routes.json` with
/// `Routes.inventory` (the inventory test fails until you do).
type View =
    | Home

/// The validated route table and the typed codec over it.
type Routing =
    { Table: RouteTable
      Codec: RouteCodec<View> }

[<RequireQualifiedAccess>]
module Routes =
    /// Hash mode: static hosting with relative links and no base href.
    let mode = LocationMode.Hash

    /// Interface guards decide what the interface shows, never access.
    let guard: string -> Match -> GuardDecision = Router.allowAll

    let private toTarget (view: View) : Target =
        match view with
        | Home -> { Route = "home"; Params = Map.empty; Query = Map.empty }

    let private ofMatch (matched: Match) : Result<View, string> =
        match matched.Route with
        | "home" -> Ok Home
        | route -> Error $"unmapped route {route}"

    /// The URL space as a value, validated when it is defined: a problem is a
    /// DefinitionError, never an exception.
    let define () : Result<Routing, DefinitionError list> =
        RouteTable.define
            [ Route.create "home" ""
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
    let parse (routing: Routing) (location: string) : Result<View, RouteError> =
        RouteCodec.parse routing.Codec guard location

    /// A view to its one canonical location.
    let format (routing: Routing) (view: View) : Result<string, BuildError> = RouteCodec.format routing.Codec view

    /// A deep link (Initialize) or Back/Forward (LocationChanged): never a push,
    /// at most a replace to the canonical form.
    let adopt (routing: Routing) (state: RouterState) (location: string) =
        RouteCodec.adopt routing.Codec guard state location

    /// Moving to another place: a push.
    let navigate (routing: Routing) (state: RouterState) (view: View) = RouteCodec.navigate routing.Codec state view

    /// Refining the current view (filter, sort, search, tab, page, period): a
    /// replace, so Back steps between places.
    let refine (routing: Routing) (state: RouterState) (view: View) = RouteCodec.refine routing.Codec state view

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
