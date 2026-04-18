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

public sealed record CompatibilityOperationDiagnostic(
    string LegacyOperationId,
    string? TargetOperationId,
    string Method,
    IReadOnlyList<string> LegacyRoutes,
    string? TargetRoute,
    string Outcome,
    IReadOnlyList<ApiCompatibilityIssue> Issues);

public sealed record CompatibilityDiagnosticsSummary(
    int TotalOperations,
    int ExactMatches,
    int NearMatches,
    int HardIncompatibilities);

public sealed record CompatibilityDiagnosticsReport(
    bool IsReady,
    bool HasCompletedInitialization,
    string? InitializationError,
    CompatibilityDiagnosticsSummary Summary,
    IReadOnlyList<CompatibilityOperationDiagnostic> Operations)
{
    public static readonly CompatibilityDiagnosticsReport NotStarted = new(
        IsReady: false,
        HasCompletedInitialization: false,
        InitializationError: null,
        Summary: new CompatibilityDiagnosticsSummary(0, 0, 0, 0),
        Operations: []);

    public static CompatibilityDiagnosticsReport FromAnalysis(
        ApiCompatibilityAnalysis analysis,
        bool isReady,
        string? initializationError)
    {
        var operations = analysis.OperationResults.Values
            .Select(result =>
            {
                var legacyOperation = analysis.LegacyDocument.Operations
                    .FirstOrDefault(op => op.OperationId == result.LegacyOperationId);
                var targetOperation = result.TargetOperationId is not null
                    ? analysis.TargetDocument.Operations.FirstOrDefault(op => op.OperationId == result.TargetOperationId)
                    : null;

                return new CompatibilityOperationDiagnostic(
                    LegacyOperationId: result.LegacyOperationId,
                    TargetOperationId: result.TargetOperationId,
                    Method: legacyOperation?.Method ?? string.Empty,
                    LegacyRoutes: legacyOperation?.Routes ?? [],
                    TargetRoute: targetOperation?.Routes.FirstOrDefault(),
                    Outcome: result.Outcome.ToString(),
                    Issues: result.Issues);
            })
            .ToList();

        var summary = new CompatibilityDiagnosticsSummary(
            TotalOperations: operations.Count,
            ExactMatches: analysis.OperationResults.Values.Count(static r => r.Outcome == ApiCompatibilityOutcome.ExactMatch),
            NearMatches: analysis.OperationResults.Values.Count(static r => r.Outcome == ApiCompatibilityOutcome.ObviousNearMatch),
            HardIncompatibilities: analysis.OperationResults.Values.Count(static r => r.Outcome == ApiCompatibilityOutcome.HardIncompatibility));

        return new CompatibilityDiagnosticsReport(
            IsReady: isReady,
            HasCompletedInitialization: true,
            InitializationError: initializationError,
            Summary: summary,
            Operations: operations);
    }
}
