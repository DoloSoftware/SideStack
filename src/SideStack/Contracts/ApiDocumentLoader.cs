using System.Text.Json;

namespace SideStack.Contracts;

public static class ApiDocumentLoader
{
    private static readonly HashSet<string> HttpMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "get",
        "post",
        "put",
        "delete",
        "patch",
        "head",
        "options"
    };

    public static NormalizedApiDocument Load(string documentId, JsonDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var root = document.RootElement;

        if (root.TryGetProperty("swaggerVersion", out var swaggerVersion) &&
            string.Equals(swaggerVersion.GetString(), "1.2", StringComparison.Ordinal))
        {
            return LoadSwagger12(documentId, root);
        }

        if (root.TryGetProperty("swagger", out var swaggerValue) &&
            string.Equals(swaggerValue.GetString(), "2.0", StringComparison.Ordinal))
        {
            return LoadOpenApi20(documentId, root);
        }

        if (root.TryGetProperty("openapi", out var openApiValue) &&
            openApiValue.GetString()?.StartsWith("3.", StringComparison.Ordinal) == true)
        {
            return LoadOpenApi30(documentId, root);
        }

        throw new NotSupportedException($"Unsupported API document format for '{documentId}'.");
    }

    private static NormalizedApiDocument LoadSwagger12(string documentId, JsonElement root)
    {
        var basePath = GetOptionalString(root, "basePath");
        var isApiDeclaration = root.TryGetProperty("resourcePath", out _);

        if (!isApiDeclaration)
        {
            return new NormalizedApiDocument(
                documentId,
                ApiDocumentFormat.ServiceStackSwagger12ResourceListing,
                basePath,
                ParseResourceDocuments(root),
                [],
                new Dictionary<string, NormalizedApiSchema>(StringComparer.Ordinal));
        }

        var schemas = ParseSwagger12Schemas(root);
        var operations = ParseSwagger12Operations(root);

        return new NormalizedApiDocument(
            documentId,
            ApiDocumentFormat.ServiceStackSwagger12ApiDeclaration,
            basePath,
            [],
            operations,
            schemas);
    }

    private static NormalizedApiDocument LoadOpenApi20(string documentId, JsonElement root)
    {
        var basePath = GetOptionalString(root, "basePath");
        var schemas = root.TryGetProperty("definitions", out var definitions)
            ? ParseOpenApiSchemas(definitions)
            : new Dictionary<string, NormalizedApiSchema>(StringComparer.Ordinal);
        var operations = ParseOpenApiOperations(root, useOpenApi3RequestBodies: false);

        return new NormalizedApiDocument(
            documentId,
            ApiDocumentFormat.ServiceStackOpenApi20,
            basePath,
            [],
            operations,
            schemas);
    }

    private static NormalizedApiDocument LoadOpenApi30(string documentId, JsonElement root)
    {
        string? basePath = null;
        if (root.TryGetProperty("servers", out var servers) &&
            servers.ValueKind == JsonValueKind.Array &&
            servers.GetArrayLength() > 0 &&
            servers[0].TryGetProperty("url", out var serverUrl))
        {
            basePath = serverUrl.GetString();
        }

        var schemas = root.TryGetProperty("components", out var components) &&
                      components.TryGetProperty("schemas", out var componentSchemas)
            ? ParseOpenApiSchemas(componentSchemas)
            : new Dictionary<string, NormalizedApiSchema>(StringComparer.Ordinal);

        var operations = ParseOpenApiOperations(root, useOpenApi3RequestBodies: true);

        return new NormalizedApiDocument(
            documentId,
            ApiDocumentFormat.TargetOpenApi30,
            basePath,
            [],
            operations,
            schemas);
    }

    private static IReadOnlyList<NormalizedApiResourceDocument> ParseResourceDocuments(JsonElement root)
    {
        if (!root.TryGetProperty("apis", out var apis) || apis.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return apis.EnumerateArray()
            .Select(static api => new NormalizedApiResourceDocument(
                api.GetProperty("path").GetString() ?? string.Empty,
                GetOptionalString(api, "description")))
            .ToArray();
    }

    private static IReadOnlyList<NormalizedApiOperation> ParseSwagger12Operations(JsonElement root)
    {
        if (!root.TryGetProperty("apis", out var apis) || apis.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var groupedOperations = apis.EnumerateArray()
            .SelectMany(static api =>
            {
                var path = api.GetProperty("path").GetString() ?? string.Empty;
                if (!api.TryGetProperty("operations", out var operations) || operations.ValueKind != JsonValueKind.Array)
                {
                    return [];
                }

                return operations.EnumerateArray()
                    .Select(operation => new Swagger12OperationPathPair(path, operation))
                    .ToArray();
            })
            .GroupBy(static item => new
            {
                OperationId = item.Operation.GetProperty("nickname").GetString() ?? string.Empty,
                Method = (item.Operation.GetProperty("method").GetString() ?? string.Empty).ToUpperInvariant()
            });

        return groupedOperations
            .Select(group =>
            {
                var first = group.First().Operation;
                var parameters = ParseSwagger12Parameters(first);
                return new NormalizedApiOperation(
                    group.Key.OperationId,
                    group.Key.Method,
                    group.Select(static item => item.Path).Distinct(StringComparer.Ordinal).ToArray(),
                    GetOptionalString(first, "summary"),
                    parameters,
                    parameters.FirstOrDefault(static parameter => parameter.Location == ApiParameterLocation.Body)?.Type,
                    ParseSwagger12DeclaredResponseType(first),
                    ParseSwagger12Responses(first));
            })
            .OrderBy(static operation => operation.OperationId, StringComparer.Ordinal)
            .ToArray();
    }

    private static IReadOnlyList<NormalizedApiParameter> ParseSwagger12Parameters(JsonElement operation)
    {
        if (!operation.TryGetProperty("parameters", out var parameters) || parameters.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return parameters.EnumerateArray()
            .Select(ParseSwagger12Parameter)
            .ToArray();
    }

    private static NormalizedApiParameter ParseSwagger12Parameter(JsonElement parameter)
    {
        var type = ParseSwagger12Type(parameter);
        return new NormalizedApiParameter(
            parameter.GetProperty("name").GetString() ?? string.Empty,
            ParseParameterLocation(GetOptionalString(parameter, "paramType")),
            type,
            GetOptionalBoolean(parameter, "required"),
            ParseEnumValues(parameter, "allowableValues"));
    }

    private static IReadOnlyList<NormalizedApiResponse> ParseSwagger12Responses(JsonElement operation)
    {
        if (!operation.TryGetProperty("responseMessages", out var responses) || responses.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return responses.EnumerateArray()
            .Select(response => new NormalizedApiResponse(
                response.GetProperty("code").GetInt32(),
                response.GetProperty("message").GetString() ?? string.Empty,
                null))
            .ToArray();
    }

    private static NormalizedApiType? ParseSwagger12DeclaredResponseType(JsonElement operation)
    {
        if (!operation.TryGetProperty("type", out var typeElement))
        {
            return null;
        }

        return ParseSwagger12Type(typeElement);
    }

    private static IReadOnlyDictionary<string, NormalizedApiSchema> ParseSwagger12Schemas(JsonElement root)
    {
        if (!root.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Object)
        {
            return new Dictionary<string, NormalizedApiSchema>(StringComparer.Ordinal);
        }

        var schemas = new Dictionary<string, NormalizedApiSchema>(StringComparer.Ordinal);

        foreach (var modelProperty in models.EnumerateObject())
        {
            var schemaElement = modelProperty.Value;
            var properties = new Dictionary<string, NormalizedApiSchemaProperty>(StringComparer.Ordinal);
            var requiredProperties = new List<string>();

            if (schemaElement.TryGetProperty("properties", out var propertyBag) &&
                propertyBag.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in propertyBag.EnumerateObject())
                {
                    var required = GetOptionalBoolean(property.Value, "required");
                    var schemaProperty = new NormalizedApiSchemaProperty(
                        property.Name,
                        ParseSwagger12Type(property.Value),
                        required);

                    properties[property.Name] = schemaProperty;

                    if (required)
                    {
                        requiredProperties.Add(property.Name);
                    }
                }
            }

            schemas[modelProperty.Name] = new NormalizedApiSchema(
                modelProperty.Name,
                new NormalizedApiType("object", SchemaId: modelProperty.Name),
                properties,
                requiredProperties,
                DeclaredPropertiesOnly: true);
        }

        return schemas;
    }

    private static IReadOnlyList<NormalizedApiOperation> ParseOpenApiOperations(JsonElement root, bool useOpenApi3RequestBodies)
    {
        if (!root.TryGetProperty("paths", out var paths) || paths.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        var operations = new List<NormalizedApiOperation>();

        foreach (var pathProperty in paths.EnumerateObject())
        {
            var path = pathProperty.Name;
            var pathItem = pathProperty.Value;
            var pathParameters = ParseOpenApiParameterCollection(
                pathItem.TryGetProperty("parameters", out var pathParameterElement) ? pathParameterElement : default,
                useOpenApi3RequestBodies);

            foreach (var operationProperty in pathItem.EnumerateObject())
            {
                if (!HttpMethods.Contains(operationProperty.Name))
                {
                    continue;
                }

                var operation = operationProperty.Value;
                var operationParameters = ParseOpenApiParameterCollection(
                    operation.TryGetProperty("parameters", out var operationParameterElement) ? operationParameterElement : default,
                    useOpenApi3RequestBodies);

                var combinedParameters = pathParameters.Concat(operationParameters).ToList();
                NormalizedApiType? requestBodyType = null;

                if (useOpenApi3RequestBodies && operation.TryGetProperty("requestBody", out var requestBody))
                {
                    requestBodyType = ParseOpenApi3RequestBodyType(requestBody);
                }
                else
                {
                    requestBodyType = combinedParameters.FirstOrDefault(static parameter => parameter.Location == ApiParameterLocation.Body)?.Type;
                }

                operations.Add(new NormalizedApiOperation(
                    GetOptionalString(operation, "operationId") ?? $"{operationProperty.Name.ToUpperInvariant()} {path}",
                    operationProperty.Name.ToUpperInvariant(),
                    [path],
                    GetOptionalString(operation, "summary"),
                    combinedParameters,
                    requestBodyType,
                    ParsePrimaryResponseType(operation, useOpenApi3RequestBodies),
                    ParseResponses(operation, useOpenApi3RequestBodies)));
            }
        }

        return operations
            .OrderBy(static operation => operation.OperationId, StringComparer.Ordinal)
            .ToArray();
    }

    private static IReadOnlyList<NormalizedApiParameter> ParseOpenApiParameterCollection(JsonElement parametersElement, bool useOpenApi3RequestBodies)
    {
        if (parametersElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return parametersElement.EnumerateArray()
            .Where(static parameter => !parameter.TryGetProperty("$ref", out _))
            .Select(parameter => ParseOpenApiParameter(parameter, useOpenApi3RequestBodies))
            .ToArray();
    }

    private static NormalizedApiParameter ParseOpenApiParameter(JsonElement parameter, bool useOpenApi3RequestBodies)
    {
        var location = ParseParameterLocation(GetOptionalString(parameter, "in"));
        NormalizedApiType type;

        if (!useOpenApi3RequestBodies &&
            location == ApiParameterLocation.Body &&
            parameter.TryGetProperty("schema", out var bodySchema))
        {
            type = ParseOpenApiSchemaType(bodySchema);
        }
        else if (parameter.TryGetProperty("schema", out var schema))
        {
            type = ParseOpenApiSchemaType(schema);
        }
        else
        {
            type = ParsePrimitiveType(
                GetOptionalString(parameter, "type"),
                GetOptionalString(parameter, "format"));
        }

        return new NormalizedApiParameter(
            parameter.GetProperty("name").GetString() ?? string.Empty,
            location,
            type,
            GetOptionalBoolean(parameter, "required"),
            ParseEnumValues(parameter, "enum"));
    }

    private static IReadOnlyList<NormalizedApiResponse> ParseResponses(JsonElement operation, bool useOpenApi3RequestBodies)
    {
        if (!operation.TryGetProperty("responses", out var responses) || responses.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        return responses.EnumerateObject()
            .Where(static response => int.TryParse(response.Name, out _))
            .Select(response => new NormalizedApiResponse(
                int.Parse(response.Name),
                GetOptionalString(response.Value, "description") ?? string.Empty,
                ParseResponseBodyType(response.Value, useOpenApi3RequestBodies)))
            .OrderBy(static response => response.StatusCode)
            .ToArray();
    }

    private static NormalizedApiType? ParsePrimaryResponseType(JsonElement operation, bool useOpenApi3RequestBodies)
    {
        var responses = ParseResponses(operation, useOpenApi3RequestBodies);
        return responses.FirstOrDefault(static response => response.StatusCode is >= 200 and < 300)?.BodyType;
    }

    private static NormalizedApiType? ParseResponseBodyType(JsonElement response, bool useOpenApi3RequestBodies)
    {
        if (useOpenApi3RequestBodies)
        {
            if (!response.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var firstContent = content.EnumerateObject().FirstOrDefault();
            return firstContent.Value.ValueKind == JsonValueKind.Undefined ||
                   !firstContent.Value.TryGetProperty("schema", out var schema)
                ? null
                : ParseOpenApiSchemaType(schema);
        }

        return response.TryGetProperty("schema", out var responseSchema)
            ? ParseOpenApiSchemaType(responseSchema)
            : null;
    }

    private static NormalizedApiType? ParseOpenApi3RequestBodyType(JsonElement requestBody)
    {
        if (!requestBody.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var firstContent = content.EnumerateObject().FirstOrDefault();
        if (firstContent.Value.ValueKind == JsonValueKind.Undefined ||
            !firstContent.Value.TryGetProperty("schema", out var schema))
        {
            return null;
        }

        return ParseOpenApiSchemaType(schema);
    }

    private static IReadOnlyDictionary<string, NormalizedApiSchema> ParseOpenApiSchemas(JsonElement schemasElement)
    {
        if (schemasElement.ValueKind != JsonValueKind.Object)
        {
            return new Dictionary<string, NormalizedApiSchema>(StringComparer.Ordinal);
        }

        var schemas = new Dictionary<string, NormalizedApiSchema>(StringComparer.Ordinal);

        foreach (var schemaProperty in schemasElement.EnumerateObject())
        {
            var schemaId = schemaProperty.Name;
            var schemaElement = schemaProperty.Value;
            var properties = new Dictionary<string, NormalizedApiSchemaProperty>(StringComparer.Ordinal);
            var requiredProperties = schemaElement.TryGetProperty("required", out var requiredElement) &&
                                     requiredElement.ValueKind == JsonValueKind.Array
                ? requiredElement.EnumerateArray().Select(static item => item.GetString()).OfType<string>().ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);

            if (schemaElement.TryGetProperty("properties", out var propertyBag) &&
                propertyBag.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in propertyBag.EnumerateObject())
                {
                    properties[property.Name] = new NormalizedApiSchemaProperty(
                        property.Name,
                        ParseOpenApiSchemaType(property.Value),
                        requiredProperties.Contains(property.Name));
                }
            }

            schemas[schemaId] = new NormalizedApiSchema(
                schemaId,
                ParseOpenApiSchemaType(schemaElement, schemaId),
                properties,
                requiredProperties.OrderBy(static name => name, StringComparer.Ordinal).ToArray(),
                DeclaredPropertiesOnly: true);
        }

        return schemas;
    }

    private static NormalizedApiType ParseSwagger12Type(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            var rawStringType = element.GetString();
            if (TryNormalizePrimitiveType(rawStringType, null, out var primitiveFromString))
            {
                return primitiveFromString;
            }

            return new NormalizedApiType("object", SchemaId: rawStringType);
        }

        if (element.TryGetProperty("$ref", out var reference))
        {
            return new NormalizedApiType("object", SchemaId: ParseSchemaId(reference.GetString()));
        }

        var rawType = GetOptionalString(element, "type");
        if (string.IsNullOrWhiteSpace(rawType))
        {
            return new NormalizedApiType("object");
        }

        if (string.Equals(rawType, "array", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(rawType, "Array", StringComparison.OrdinalIgnoreCase))
        {
            var itemType = element.TryGetProperty("items", out var items)
                ? ParseSwagger12Type(items)
                : new NormalizedApiType("object");
            return new NormalizedApiType("array", ItemType: itemType);
        }

        if (TryNormalizePrimitiveType(rawType, GetOptionalString(element, "format"), out var primitiveType))
        {
            return primitiveType;
        }

        return new NormalizedApiType("object", SchemaId: rawType);
    }

    private static NormalizedApiType ParseOpenApiSchemaType(JsonElement element, string? schemaId = null)
    {
        if (element.TryGetProperty("$ref", out var reference))
        {
            return new NormalizedApiType("object", SchemaId: ParseSchemaId(reference.GetString()));
        }

        var rawType = GetOptionalString(element, "type");
        var rawFormat = GetOptionalString(element, "format");

        if (string.Equals(rawType, "array", StringComparison.OrdinalIgnoreCase))
        {
            var itemType = element.TryGetProperty("items", out var items)
                ? ParseOpenApiSchemaType(items)
                : new NormalizedApiType("object");
            return new NormalizedApiType("array", ItemType: itemType, SchemaId: schemaId);
        }

        if (TryNormalizePrimitiveType(rawType, rawFormat, out var primitiveType))
        {
            return schemaId is null ? primitiveType : primitiveType with { SchemaId = schemaId };
        }

        return new NormalizedApiType(rawType ?? "object", rawFormat, schemaId);
    }

    private static bool TryNormalizePrimitiveType(string? rawType, string? rawFormat, out NormalizedApiType type)
    {
        switch (rawType?.ToLowerInvariant())
        {
            case "int":
            case "integer":
                type = new NormalizedApiType("integer", rawFormat ?? "int32");
                return true;
            case "long":
                type = new NormalizedApiType("integer", rawFormat ?? "int64");
                return true;
            case "float":
                type = new NormalizedApiType("number", rawFormat ?? "float");
                return true;
            case "double":
            case "decimal":
            case "number":
                type = new NormalizedApiType("number", rawFormat ?? "double");
                return true;
            case "bool":
            case "boolean":
                type = new NormalizedApiType("boolean");
                return true;
            case "datetime":
                type = new NormalizedApiType("string", rawFormat ?? "date-time");
                return true;
            case "guid":
                type = new NormalizedApiType("string", rawFormat ?? "uuid");
                return true;
            case "string":
                type = new NormalizedApiType("string", rawFormat);
                return true;
            default:
                type = new NormalizedApiType(rawType ?? "object", rawFormat);
                return false;
        }
    }

    private static NormalizedApiType ParsePrimitiveType(string? rawType, string? rawFormat)
    {
        return TryNormalizePrimitiveType(rawType, rawFormat, out var type)
            ? type
            : new NormalizedApiType(rawType ?? "object", rawFormat);
    }

    private static IReadOnlyList<string> ParseEnumValues(JsonElement element, string propertyName)
    {
        if (propertyName == "allowableValues" &&
            element.TryGetProperty(propertyName, out var allowableValues) &&
            allowableValues.TryGetProperty("values", out var values) &&
            values.ValueKind == JsonValueKind.Array)
        {
            return values.EnumerateArray().Select(static value => value.ToString()).ToArray();
        }

        if (element.TryGetProperty(propertyName, out var enumValues) && enumValues.ValueKind == JsonValueKind.Array)
        {
            return enumValues.EnumerateArray().Select(static value => value.ToString()).ToArray();
        }

        if (element.TryGetProperty("schema", out var schema) &&
            schema.TryGetProperty("enum", out var schemaEnum) &&
            schemaEnum.ValueKind == JsonValueKind.Array)
        {
            return schemaEnum.EnumerateArray().Select(static value => value.ToString()).ToArray();
        }

        return [];
    }

    private static ApiParameterLocation ParseParameterLocation(string? rawLocation)
    {
        return rawLocation?.ToLowerInvariant() switch
        {
            "path" => ApiParameterLocation.Path,
            "query" => ApiParameterLocation.Query,
            "body" => ApiParameterLocation.Body,
            "form" => ApiParameterLocation.Form,
            "formdata" => ApiParameterLocation.Form,
            "header" => ApiParameterLocation.Header,
            _ => ApiParameterLocation.Unknown
        };
    }

    private static string? ParseSchemaId(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return null;
        }

        var segments = reference.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 0 ? reference : segments[^1];
    }

    private static string? GetOptionalString(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var value) ? value.GetString() : null;
    }

    private static bool GetOptionalBoolean(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var value) &&
               value.ValueKind is JsonValueKind.True or JsonValueKind.False &&
               value.GetBoolean();
    }

    private readonly record struct Swagger12OperationPathPair(string Path, JsonElement Operation);
}
