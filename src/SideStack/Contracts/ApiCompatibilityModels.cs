namespace SideStack.Contracts;

public enum ApiCompatibilityOutcome
{
    ExactMatch,
    ObviousNearMatch,
    HardIncompatibility
}

public enum ApiCompatibilityIssueSeverity
{
    Warning,
    Blocking
}

public sealed record ApiCompatibilityIssue(
    ApiCompatibilityIssueSeverity Severity,
    string Code,
    string Message);

public sealed record ApiOverrideConfiguration(
    IReadOnlyDictionary<string, ApiOperationOverride> Operations)
{
    public static readonly ApiOverrideConfiguration Empty =
        new(new Dictionary<string, ApiOperationOverride>(StringComparer.Ordinal));

    public ApiOperationOverride? GetOperationOverride(string legacyOperationId)
    {
        return Operations.TryGetValue(legacyOperationId, out var operationOverride)
            ? operationOverride
            : null;
    }
}

public sealed record ApiOperationOverride(
    string LegacyOperationId,
    string? TargetOperationId,
    IReadOnlyDictionary<string, string> RequestParameterMappings,
    IReadOnlyDictionary<string, string> RequestBodyPropertyMappings,
    IReadOnlyDictionary<string, string> ResponseBodyPropertyMappings)
{
    public string ResolveRequestParameterComparableName(string legacyParameterName)
    {
        var effectiveName = RequestParameterMappings.TryGetValue(legacyParameterName, out var mappedName)
            ? mappedName
            : legacyParameterName;
        return ApiNameNormalizer.Normalize(effectiveName);
    }

    public string ResolveRequestBodyComparableName(string legacyPropertyName)
    {
        var effectiveName = RequestBodyPropertyMappings.TryGetValue(legacyPropertyName, out var mappedName)
            ? mappedName
            : legacyPropertyName;
        return ApiNameNormalizer.Normalize(effectiveName);
    }

    public string ResolveResponseBodyComparableName(string legacyPropertyName)
    {
        var effectiveName = ResponseBodyPropertyMappings.TryGetValue(legacyPropertyName, out var mappedName)
            ? mappedName
            : legacyPropertyName;
        return ApiNameNormalizer.Normalize(effectiveName);
    }
}

public sealed record OperationCompatibilityResult(
    string LegacyOperationId,
    string? TargetOperationId,
    ApiCompatibilityOutcome Outcome,
    IReadOnlyList<ApiCompatibilityIssue> Issues);

public sealed record ApiCompatibilityAnalysis(
    NormalizedApiDocument LegacyDocument,
    NormalizedApiDocument TargetDocument,
    IReadOnlyDictionary<string, OperationCompatibilityResult> OperationResults)
{
    public bool IsReady => OperationResults.Values.All(static result => result.Outcome != ApiCompatibilityOutcome.HardIncompatibility);
}

public sealed record ApiMappedOperation(
    string LegacyOperationId,
    string TargetOperationId,
    string Method,
    IReadOnlyList<string> LegacyRoutes,
    string TargetRoute,
    ApiCompatibilityOutcome Outcome,
    IReadOnlyList<ApiCompatibilityIssue> Issues,
    ApiOperationOverride? Override);

public sealed record ApiMappingCache(
    ApiCompatibilityAnalysis Analysis,
    IReadOnlyDictionary<string, ApiMappedOperation> OperationsByLegacyOperationId,
    IReadOnlyDictionary<string, ApiMappedOperation> RouteLookup)
{
    public bool IsReady => Analysis.IsReady;
}
