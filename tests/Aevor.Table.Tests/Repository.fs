module Aevor.Tests.Repository

open System.IO

/// The repository root: the nearest ancestor of the test binaries holding
/// App.slnx.
let root =
    lazy
        (let rec up (dir: DirectoryInfo) =
            if isNull dir then
                failwith "App.slnx not found above the test binaries."
            elif File.Exists(Path.Combine(dir.FullName, "App.slnx")) then
                dir.FullName
            else
                up dir.Parent

         up (DirectoryInfo(System.AppContext.BaseDirectory)))

let path (relative: string) = Path.Combine(root.Value, relative)

let read (relative: string) = File.ReadAllText(path relative)
