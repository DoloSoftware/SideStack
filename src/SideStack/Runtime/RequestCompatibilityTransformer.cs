using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;
using SideStack.Contracts;

namespace SideStack.Runtime;

public sealed class RequestCompatibilityTransformer
{
    public async Task<RequestTransformationResult> TransformAsync(
        HttpRequest request,
        ApiMappingCache cache,
        ApiMappedOperation mappedOperation,
        CancellationToken cancellationToken)
    {
        var legacyOperation = cache.Analysis.LegacyDocument.Operations.Single(operation => operation.OperationId == mappedOperation.LegacyOperationId);
        var targetOperation = cache.Analysis.TargetDocument.Operations.Single(operation => operation.OperationId == mappedOperation.TargetOperationId);

        var query = await TransformQueryAsync(request, legacyOperation, targetOperation, mappedOperation, cancellationToken);
        var headers = TransformHeaders(request, legacyOperation, targetOperation, mappedOperation);
        var body = await TransformBodyAsync(request, legacyOperation, targetOperation, cache, mappedOperation, cancellationToken);

        return new RequestTransformationResult(query, headers, body);
    }

    private static async Task<IReadOnlyDictionary<string, string[]>> TransformQueryAsync(
        HttpRequest request,
        NormalizedApiOperation legacyOperation,
        NormalizedApiOperation targetOperation,
        ApiMappedOperation mappedOperation,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var consumedQueryKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IFormCollection? form = null;

        foreach (var targetParameter in targetOperation.Parameters.Where(static parameter => parameter.Location == ApiParameterLocation.Query))
        {
            var legacyParameter = legacyOperation.Parameters.FirstOrDefault(parameter =>
                parameter.Location is ApiParameterLocation.Query or ApiParameterLocation.Form &&
                string.Equals(
                    mappedOperation.Override?.ResolveRequestParameterComparableName(parameter.Name) ?? parameter.ComparableName,
                    targetParameter.ComparableName,
                    StringComparison.Ordinal));

            if (legacyParameter is null)
            {
                continue;
            }

            string[]? values = null;
            if (request.Query.TryGetValue(legacyParameter.Name, out var queryValues))
            {
                values = queryValues.Select(static value => value ?? string.Empty).ToArray();
                consumedQueryKeys.Add(legacyParameter.Name);
            }
            else if (legacyParameter.Location == ApiParameterLocation.Form)
            {
                form ??= request.HasFormContentType
                    ? await request.ReadFormAsync(cancellationToken)
                    : null;

                if (form is not null && form.TryGetValue(legacyParameter.Name, out var formValues))
                {
                    values = formValues.Select(static value => value ?? string.Empty).ToArray();
                }
            }

            if (values is not null)
            {
                result[targetParameter.Name] = values;
            }
        }

        foreach (var queryPair in request.Query)
        {
            if (!consumedQueryKeys.Contains(queryPair.Key) && !result.ContainsKey(queryPair.Key))
            {
                result[queryPair.Key] = queryPair.Value.Select(static value => value ?? string.Empty).ToArray();
            }
        }

        return result;
    }

    private static IReadOnlyDictionary<string, string[]> TransformHeaders(
        HttpRequest request,
        NormalizedApiOperation legacyOperation,
        NormalizedApiOperation targetOperation,
        ApiMappedOperation mappedOperation)
    {
        var result = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var consumedHeaderKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var targetParameter in targetOperation.Parameters.Where(static parameter => parameter.Location == ApiParameterLocation.Header))
        {
            var legacyParameter = legacyOperation.Parameters.FirstOrDefault(parameter =>
                parameter.Location == ApiParameterLocation.Header &&
                string.Equals(
                    mappedOperation.Override?.ResolveRequestParameterComparableName(parameter.Name) ?? parameter.ComparableName,
                    targetParameter.ComparableName,
                    StringComparison.Ordinal));

            if (legacyParameter is null)
            {
                continue;
            }

            if (!request.Headers.TryGetValue(legacyParameter.Name, out var headerValues))
            {
                continue;
            }

            result[targetParameter.Name] = headerValues.Select(static value => value ?? string.Empty).ToArray();
            consumedHeaderKeys.Add(legacyParameter.Name);
        }

        foreach (var header in request.Headers)
        {
            if (!consumedHeaderKeys.Contains(header.Key) && !result.ContainsKey(header.Key))
            {
                result[header.Key] = header.Value.Select(static value => value ?? string.Empty).ToArray();
            }
        }

        return result;
    }

    private static async Task<RequestBodyTransformationResult?> TransformBodyAsync(
        HttpRequest request,
        NormalizedApiOperation legacyOperation,
        NormalizedApiOperation targetOperation,
        ApiMappingCache cache,
        ApiMappedOperation mappedOperation,
        CancellationToken cancellationToken)
    {
        if (legacyOperation.RequestBodyType is null || targetOperation.RequestBodyType is null)
        {
            return null;
        }

        request.Body.Position = 0;
        using var bodyReader = new MemoryStream();
        await request.Body.CopyToAsync(bodyReader, cancellationToken);
        var bodyBytes = bodyReader.ToArray();

        if (bodyBytes.Length == 0)
        {
            return null;
        }

        var contentType = request.ContentType ?? "application/json";
        if (!contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            return new RequestBodyTransformationResult(bodyBytes, contentType);
        }

        var sourceNode = JsonNode.Parse(bodyBytes);
        var transformedNode = JsonCompatibilityTransformer.TransformNode(
            sourceNode,
            legacyOperation.RequestBodyType,
            targetOperation.RequestBodyType,
            cache.Analysis.LegacyDocument,
            cache.Analysis.TargetDocument,
            ignoreMissingResponseStatus: false,
            propertyNameOverrides: mappedOperation.Override?.RequestBodyPropertyMappings);

        var transformedBytes = Encoding.UTF8.GetBytes(transformedNode?.ToJsonString() ?? "null");
        return new RequestBodyTransformationResult(transformedBytes, contentType);
    }
}

public sealed record RequestTransformationResult(
    IReadOnlyDictionary<string, string[]> QueryParameters,
    IReadOnlyDictionary<string, string[]> Headers,
    RequestBodyTransformationResult? Body);

public sealed record RequestBodyTransformationResult(
    byte[] Content,
    string ContentType);
