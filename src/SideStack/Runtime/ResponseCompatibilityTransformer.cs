using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SideStack.Contracts;

namespace SideStack.Runtime;

public sealed class ResponseCompatibilityTransformer
{
    public ProxyForwardResponse Transform(
        ProxyForwardResponse response,
        ApiMappingCache cache,
        ApiMappedOperation mappedOperation)
    {
        var legacyOperation = cache.Analysis.LegacyDocument.Operations.Single(operation => operation.OperationId == mappedOperation.LegacyOperationId);
        var targetOperation = cache.Analysis.TargetDocument.Operations.Single(operation => operation.OperationId == mappedOperation.TargetOperationId);

        if (!TryGetContentType(response.Headers, out var contentType) ||
            !contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            return response;
        }

        if (response.StatusCode is >= 200 and < 300)
        {
            return TransformSuccessResponse(response, cache, legacyOperation, targetOperation, mappedOperation);
        }

        return TransformErrorResponse(response, cache, legacyOperation, targetOperation);
    }

    private static ProxyForwardResponse TransformSuccessResponse(
        ProxyForwardResponse response,
        ApiMappingCache cache,
        NormalizedApiOperation legacyOperation,
        NormalizedApiOperation targetOperation,
        ApiMappedOperation mappedOperation)
    {
        if (legacyOperation.ResponseType is null || targetOperation.ResponseType is null || response.Body.Length == 0)
        {
            return response;
        }

        var sourceNode = JsonNode.Parse(response.Body);
        var transformedNode = JsonCompatibilityTransformer.TransformNode(
            sourceNode,
            targetOperation.ResponseType,
            legacyOperation.ResponseType,
            cache.Analysis.TargetDocument,
            cache.Analysis.LegacyDocument,
            ignoreMissingResponseStatus: true,
            propertyNameOverrides: ResponseCompatibilityTransformerExtensions.ReverseMappings(mappedOperation.Override?.ResponseBodyPropertyMappings));

        return response with
        {
            Body = Encoding.UTF8.GetBytes(transformedNode?.ToJsonString() ?? "null")
        };
    }

    private static ProxyForwardResponse TransformErrorResponse(
        ProxyForwardResponse response,
        ApiMappingCache cache,
        NormalizedApiOperation legacyOperation,
        NormalizedApiOperation targetOperation)
    {
        if (legacyOperation.ResponseType?.SchemaId is null ||
            !cache.Analysis.LegacyDocument.Schemas.TryGetValue(legacyOperation.ResponseType.SchemaId, out var legacyResponseSchema))
        {
            return response;
        }

        var responseStatusProperty = legacyResponseSchema.Properties.Values.FirstOrDefault(property =>
            string.Equals(property.ComparableName, "RESPONSESTATUS", StringComparison.Ordinal));

        if (responseStatusProperty?.Type.SchemaId is null ||
            !cache.Analysis.LegacyDocument.Schemas.TryGetValue(responseStatusProperty.Type.SchemaId, out var responseStatusSchema))
        {
            return response;
        }

        string? errorCode = null;
        string? message = null;

        if (response.Body.Length > 0)
        {
            var sourceNode = JsonNode.Parse(response.Body);
            if (sourceNode is JsonObject sourceObject)
            {
                errorCode = ReadJsonProperty(sourceObject, "ERRORCODE", "CODE", "TITLE");
                message = ReadJsonProperty(sourceObject, "MESSAGE", "DETAIL", "TITLE");
            }
        }

        var responseStatusObject = new JsonObject();
        foreach (var property in responseStatusSchema.Properties.Values)
        {
            if (string.Equals(property.ComparableName, "ERRORCODE", StringComparison.Ordinal) && errorCode is not null)
            {
                responseStatusObject[property.Name] = errorCode;
            }
            else if (string.Equals(property.ComparableName, "MESSAGE", StringComparison.Ordinal) && message is not null)
            {
                responseStatusObject[property.Name] = message;
            }
        }

        var legacyResponseObject = new JsonObject
        {
            [responseStatusProperty.Name] = responseStatusObject
        };

        return response with
        {
            Body = Encoding.UTF8.GetBytes(legacyResponseObject.ToJsonString())
        };
    }

    private static bool TryGetContentType(IReadOnlyDictionary<string, string[]> headers, out string contentType)
    {
        if (headers.TryGetValue("Content-Type", out var values))
        {
            contentType = values[0];
            return true;
        }

        contentType = string.Empty;
        return false;
    }

    private static string? ReadJsonProperty(JsonObject source, params string[] comparableNames)
    {
        foreach (var property in source)
        {
            var comparableName = ApiNameNormalizer.Normalize(property.Key);
            if (comparableNames.Contains(comparableName, StringComparer.Ordinal))
            {
                return property.Value?.GetValue<string>();
            }
        }

        return null;
    }
}

internal static class JsonCompatibilityTransformer
{
    public static JsonNode? TransformNode(
        JsonNode? sourceNode,
        NormalizedApiType sourceType,
        NormalizedApiType targetType,
        NormalizedApiDocument sourceDocument,
        NormalizedApiDocument targetDocument,
        bool ignoreMissingResponseStatus,
        IReadOnlyDictionary<string, string>? propertyNameOverrides = null)
    {
        if (sourceNode is null)
        {
            return null;
        }

        if (sourceType.Name == "array" && sourceNode is JsonArray sourceArray && sourceType.ItemType is not null && targetType.ItemType is not null)
        {
            var targetArray = new JsonArray();
            foreach (var item in sourceArray)
            {
                targetArray.Add(TransformNode(item, sourceType.ItemType, targetType.ItemType, sourceDocument, targetDocument, ignoreMissingResponseStatus, propertyNameOverrides));
            }

            return targetArray;
        }

        if (sourceType.SchemaId is not null &&
            targetType.SchemaId is not null &&
            sourceDocument.Schemas.TryGetValue(sourceType.SchemaId, out var sourceSchema) &&
            targetDocument.Schemas.TryGetValue(targetType.SchemaId, out var targetSchema) &&
            sourceNode is JsonObject sourceObject)
        {
            var targetObject = new JsonObject();

            foreach (var targetProperty in targetSchema.Properties.Values)
            {
                var sourceProperty = sourceSchema.Properties.Values.FirstOrDefault(property =>
                    string.Equals(
                        ResolveComparableName(property.Name, property.ComparableName, propertyNameOverrides),
                        targetProperty.ComparableName,
                        StringComparison.Ordinal));

                if (sourceProperty is null)
                {
                    if (ignoreMissingResponseStatus &&
                        string.Equals(targetProperty.ComparableName, "RESPONSESTATUS", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    continue;
                }

                if (!sourceObject.TryGetPropertyValue(sourceProperty.Name, out var sourcePropertyNode))
                {
                    continue;
                }

                targetObject[targetProperty.Name] = TransformNode(
                    sourcePropertyNode,
                    sourceProperty.Type,
                    targetProperty.Type,
                    sourceDocument,
                    targetDocument,
                    ignoreMissingResponseStatus,
                    propertyNameOverrides);
            }

            return targetObject;
        }

        return sourceNode.DeepClone();
    }

    private static string ResolveComparableName(
        string sourcePropertyName,
        string fallbackComparableName,
        IReadOnlyDictionary<string, string>? propertyNameOverrides)
    {
        return propertyNameOverrides is not null && propertyNameOverrides.TryGetValue(sourcePropertyName, out var overriddenName)
            ? ApiNameNormalizer.Normalize(overriddenName)
            : fallbackComparableName;
    }
}

public static class ResponseCompatibilityTransformerExtensions
{
    internal static IReadOnlyDictionary<string, string>? ReverseMappings(IReadOnlyDictionary<string, string>? mappings)
    {
        if (mappings is null || mappings.Count == 0)
        {
            return null;
        }

        return mappings.ToDictionary(static pair => pair.Value, static pair => pair.Key, StringComparer.Ordinal);
    }
}
