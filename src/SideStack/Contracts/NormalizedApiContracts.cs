namespace SideStack.Contracts;

public enum ApiDocumentFormat
{
    ServiceStackSwagger12ResourceListing,
    ServiceStackSwagger12ApiDeclaration,
    ServiceStackOpenApi20,
    TargetOpenApi30
}

public enum ApiParameterLocation
{
    Unknown,
    Path,
    Query,
    Body,
    Form,
    Header
}

public sealed record NormalizedApiDocument(
    string DocumentId,
    ApiDocumentFormat Format,
    string? BasePath,
    IReadOnlyList<NormalizedApiResourceDocument> ResourceDocuments,
    IReadOnlyList<NormalizedApiOperation> Operations,
    IReadOnlyDictionary<string, NormalizedApiSchema> Schemas);

public sealed record NormalizedApiResourceDocument(
    string Path,
    string? Description);

public sealed record NormalizedApiOperation(
    string OperationId,
    string Method,
    IReadOnlyList<string> Routes,
    string? Summary,
    IReadOnlyList<NormalizedApiParameter> Parameters,
    NormalizedApiType? RequestBodyType,
    NormalizedApiType? ResponseType,
    IReadOnlyList<NormalizedApiResponse> Responses);

public sealed record NormalizedApiParameter(
    string Name,
    ApiParameterLocation Location,
    NormalizedApiType Type,
    bool Required,
    IReadOnlyList<string> EnumValues)
{
    public string ComparableName => ApiNameNormalizer.Normalize(Name);
}

public sealed record NormalizedApiResponse(
    int StatusCode,
    string Description,
    NormalizedApiType? BodyType);

public sealed record NormalizedApiSchema(
    string SchemaId,
    NormalizedApiType SchemaType,
    IReadOnlyDictionary<string, NormalizedApiSchemaProperty> Properties,
    IReadOnlyList<string> RequiredProperties,
    bool DeclaredPropertiesOnly);

public sealed record NormalizedApiSchemaProperty(
    string Name,
    NormalizedApiType Type,
    bool Required)
{
    public string ComparableName => ApiNameNormalizer.Normalize(Name);
}

public sealed record NormalizedApiType(
    string Name,
    string? Format = null,
    string? SchemaId = null,
    NormalizedApiType? ItemType = null);

public static class ApiNameNormalizer
{
    public static string Normalize(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        return string.Concat(value.Where(static character => char.IsLetterOrDigit(character)))
            .ToUpperInvariant();
    }
}
