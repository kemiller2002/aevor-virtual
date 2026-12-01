namespace Aevor.Rules

open Aevor.Contracts

/// The authoring format of a rules package (AV-010): plain JSON an author can
/// edit, read and written without any other dependency. `write` is
/// deterministic, so the packages under packages/ can be held byte for byte
/// to the engine's own presets. Unknown or malformed input is an `Error`
/// naming the problem, never an exception (AV-012).
[<RequireQualifiedAccess>]
module PackageJson =
    let write (package: RulesPackage) : string = PackageJsonWrite.write package

    let parse (json: string) : Result<RulesPackage, string> = PackageJsonRead.parse json
