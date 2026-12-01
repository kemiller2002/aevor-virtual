namespace Aevor.Contracts

open System.Text.Json
open System.Text.Json.Serialization

[<RequireQualifiedAccess>]
module Codec =
    let options: JsonSerializerOptions =
        JsonFSharpOptions
            .Default()
            .WithUnionAdjacentTag()
            .WithUnionTagName("kind")
            .WithUnionFieldsName("fields")
            .WithUnionNamedFields()
            .WithUnionUnwrapFieldlessTags()
            .WithUnionUnwrapSingleCaseUnions()
            .WithUnionUnwrapRecordCases()
            .ToJsonSerializerOptions()

    let encode (value: 'T) : string = JsonSerializer.Serialize<'T>(value, options)

    /// Decodes a value; a malformed or incompatible document is an Error that
    /// names the JSON path only, never the content.
    let decode<'T> (json: string) : Result<'T, string> =
        try
            match JsonSerializer.Deserialize(json, typeof<'T>, options) with
            | null -> Error "The document is empty."
            | value -> Ok(unbox<'T> value)
        with
        | :? JsonException as ex -> Error $"The document does not match {typeof<'T>.Name} at {ex.Path}."
        | :? System.NotSupportedException -> Error $"{typeof<'T>.Name} cannot be decoded."
