namespace SideStack.Contracts;

public static class ApiCompatibilityAnalyzer
{
    public static ApiCompatibilityAnalysis Analyze(
        NormalizedApiDocument legacyDocument,
        NormalizedApiDocument targetDocument,
        ApiOverrideConfiguration? overrideConfiguration = null)
    {
        overrideConfiguration ??= ApiOverrideConfiguration.Empty;
        var operationResults = new Dictionary<string, OperationCompatibilityResult>(StringComparer.Ordinal);

        foreach (var legacyOperation in legacyDocument.Operations)
        {
            var operationOverride = overrideConfiguration.GetOperationOverride(legacyOperation.OperationId);
            var candidates = targetDocument.Operations
                .Where(targetOperation => string.Equals(targetOperation.Method, legacyOperation.Method, StringComparison.Ordinal))
                .Where(targetOperation =>
                    string.IsNullOrWhiteSpace(operationOverride?.TargetOperationId) ||
                    string.Equals(targetOperation.OperationId, operationOverride.TargetOperationId, StringComparison.Ordinal))
                .Select(targetOperation => CompareOperation(legacyOperation, targetOperation, legacyDocument, targetDocument, operationOverride))
                .OrderByDescending(static result => GetOutcomeScore(result.Outcome))
                .ThenBy(static result => result.Issues.Count)
                .ToList();

            operationResults[legacyOperation.OperationId] = candidates.FirstOrDefault()
                ?? new OperationCompatibilityResult(
                    legacyOperation.OperationId,
                    null,
                    ApiCompatibilityOutcome.HardIncompatibility,
                    [new ApiCompatibilityIssue(ApiCompatibilityIssueSeverity.Blocking, "missing-target-operation", $"No target operation was found for method {legacyOperation.Method}.")]);
        }

        return new ApiCompatibilityAnalysis(legacyDocument, targetDocument, operationResults);
    }

    public static ApiMappingCache BuildMappingCache(
        NormalizedApiDocument legacyDocument,
        NormalizedApiDocument targetDocument,
        ApiOverrideConfiguration? overrideConfiguration = null)
    {
        overrideConfiguration ??= ApiOverrideConfiguration.Empty;
        var analysis = Analyze(legacyDocument, targetDocument, overrideConfiguration);
        var operationsByLegacyOperationId = new Dictionary<string, ApiMappedOperation>(StringComparer.Ordinal);
        var routeLookup = new Dictionary<string, ApiMappedOperation>(StringComparer.Ordinal);

        foreach (var legacyOperation in legacyDocument.Operations)
        {
            if (!analysis.OperationResults.TryGetValue(legacyOperation.OperationId, out var result) ||
                result.Outcome == ApiCompatibilityOutcome.HardIncompatibility ||
                string.IsNullOrWhiteSpace(result.TargetOperationId))
            {
                continue;
            }

            var targetOperation = targetDocument.Operations.Single(operation => operation.OperationId == result.TargetOperationId);
            var mappedOperation = new ApiMappedOperation(
                legacyOperation.OperationId,
                targetOperation.OperationId,
                legacyOperation.Method,
                legacyOperation.Routes,
                targetOperation.Routes[0],
                result.Outcome,
                result.Issues,
                overrideConfiguration.GetOperationOverride(legacyOperation.OperationId));

            operationsByLegacyOperationId[legacyOperation.OperationId] = mappedOperation;

            foreach (var legacyRoute in legacyOperation.Routes)
            {
                routeLookup[CreateRouteLookupKey(legacyOperation.Method, legacyRoute)] = mappedOperation;
            }
        }

        return new ApiMappingCache(analysis, operationsByLegacyOperationId, routeLookup);
    }

    private static OperationCompatibilityResult CompareOperation(
        NormalizedApiOperation legacyOperation,
        NormalizedApiOperation targetOperation,
        NormalizedApiDocument legacyDocument,
        NormalizedApiDocument targetDocument,
        ApiOperationOverride? operationOverride)
    {
        var issues = new List<ApiCompatibilityIssue>();
        var routeComparison = CompareRoutes(legacyOperation, targetOperation);
        issues.AddRange(routeComparison);

        if (issues.Any(static issue => issue.Severity == ApiCompatibilityIssueSeverity.Blocking))
        {
            return CreateResult(legacyOperation.OperationId, targetOperation.OperationId, issues);
        }

        issues.AddRange(CompareParameters(legacyOperation, targetOperation, operationOverride));
        issues.AddRange(CompareRequestBody(legacyOperation, targetOperation, legacyDocument, targetDocument, operationOverride));
        issues.AddRange(CompareResponseCodes(legacyOperation, targetOperation));
        issues.AddRange(CompareResponseTypes(legacyOperation, targetOperation, legacyDocument, targetDocument, operationOverride));

        return CreateResult(legacyOperation.OperationId, targetOperation.OperationId, issues);
    }

    private static IReadOnlyList<ApiCompatibilityIssue> CompareRoutes(NormalizedApiOperation legacyOperation, NormalizedApiOperation targetOperation)
    {
        var targetRoute = targetOperation.Routes[0];
        var exactRouteMatch = legacyOperation.Routes.Contains(targetRoute, StringComparer.Ordinal);
        var shapeMatch = legacyOperation.Routes.Any(route => string.Equals(CanonicalizeRoute(route), CanonicalizeRoute(targetRoute), StringComparison.Ordinal));

        if (!shapeMatch)
        {
            return
            [
                new ApiCompatibilityIssue(
                    ApiCompatibilityIssueSeverity.Blocking,
                    "route-mismatch",
                    $"Target route '{targetRoute}' is not an obvious match for legacy routes '{string.Join(", ", legacyOperation.Routes)}'.")
            ];
        }

        if (!exactRouteMatch || legacyOperation.Routes.Count > 1)
        {
            return
            [
                new ApiCompatibilityIssue(
                    ApiCompatibilityIssueSeverity.Warning,
                    "route-normalization",
                    $"Legacy routes '{string.Join(", ", legacyOperation.Routes)}' normalize onto target route '{targetRoute}'.")
            ];
        }

        return [];
    }

    private static IReadOnlyList<ApiCompatibilityIssue> CompareParameters(
        NormalizedApiOperation legacyOperation,
        NormalizedApiOperation targetOperation,
        ApiOperationOverride? operationOverride)
    {
        var issues = new List<ApiCompatibilityIssue>();
        var targetParameters = targetOperation.Parameters;

        foreach (var legacyParameter in legacyOperation.Parameters.Where(static parameter => parameter.Location != ApiParameterLocation.Body))
        {
            var comparableName = operationOverride?.ResolveRequestParameterComparableName(legacyParameter.Name)
                ?? legacyParameter.ComparableName;
            var matchingTarget = targetParameters.FirstOrDefault(targetParameter =>
                string.Equals(targetParameter.ComparableName, comparableName, StringComparison.Ordinal));

            if (matchingTarget is null)
            {
                issues.Add(new ApiCompatibilityIssue(
                    ApiCompatibilityIssueSeverity.Blocking,
                    "missing-parameter",
                    $"Target operation '{targetOperation.OperationId}' is missing legacy parameter '{legacyParameter.Name}'."));
                continue;
            }

            if (!AreCompatibleParameterLocations(legacyParameter.Location, matchingTarget.Location))
            {
                issues.Add(new ApiCompatibilityIssue(
                    ApiCompatibilityIssueSeverity.Blocking,
                    "parameter-location-mismatch",
                    $"Legacy parameter '{legacyParameter.Name}' is '{legacyParameter.Location}' but target parameter '{matchingTarget.Name}' is '{matchingTarget.Location}'."));
            }
            else if (legacyParameter.Location != matchingTarget.Location)
            {
                issues.Add(new ApiCompatibilityIssue(
                    ApiCompatibilityIssueSeverity.Warning,
                    "parameter-location-normalization",
                    $"Legacy parameter '{legacyParameter.Name}' maps from '{legacyParameter.Location}' to target location '{matchingTarget.Location}'."));
            }

            if (!AreCompatibleTypes(legacyParameter.Type, matchingTarget.Type))
            {
                issues.Add(new ApiCompatibilityIssue(
                    ApiCompatibilityIssueSeverity.Blocking,
                    "parameter-type-mismatch",
                    $"Legacy parameter '{legacyParameter.Name}' type '{DescribeType(legacyParameter.Type)}' is not compatible with target parameter '{matchingTarget.Name}' type '{DescribeType(matchingTarget.Type)}'."));
            }

            if (operationOverride?.RequestParameterMappings.ContainsKey(legacyParameter.Name) == true)
            {
                issues.Add(new ApiCompatibilityIssue(
                    ApiCompatibilityIssueSeverity.Warning,
                    "parameter-name-override",
                    $"Legacy parameter '{legacyParameter.Name}' is explicitly overridden to target parameter '{matchingTarget.Name}'."));
            }
            else if (!string.Equals(legacyParameter.Name, matchingTarget.Name, StringComparison.Ordinal))
            {
                issues.Add(new ApiCompatibilityIssue(
                    ApiCompatibilityIssueSeverity.Warning,
                    "parameter-name-normalization",
                    $"Legacy parameter '{legacyParameter.Name}' normalizes to target parameter '{matchingTarget.Name}'."));
            }
        }

        return issues;
    }

    private static IReadOnlyList<ApiCompatibilityIssue> CompareRequestBody(
        NormalizedApiOperation legacyOperation,
        NormalizedApiOperation targetOperation,
        NormalizedApiDocument legacyDocument,
        NormalizedApiDocument targetDocument,
        ApiOperationOverride? operationOverride)
    {
        if (legacyOperation.RequestBodyType is null && targetOperation.RequestBodyType is null)
        {
            return [];
        }

        if (legacyOperation.RequestBodyType is null || targetOperation.RequestBodyType is null)
        {
            return
            [
                new ApiCompatibilityIssue(
                    ApiCompatibilityIssueSeverity.Blocking,
                    "request-body-mismatch",
                    $"Legacy operation '{legacyOperation.OperationId}' and target operation '{targetOperation.OperationId}' disagree on whether a request body exists.")
            ];
        }

        return CompareTypes(
            legacyOperation.RequestBodyType,
            targetOperation.RequestBodyType,
            legacyDocument,
            targetDocument,
            "request-body",
            ignoreLegacyResponseStatus: false,
            propertyNameOverrides: operationOverride?.RequestBodyPropertyMappings);
    }

    private static IReadOnlyList<ApiCompatibilityIssue> CompareResponseCodes(NormalizedApiOperation legacyOperation, NormalizedApiOperation targetOperation)
    {
        var targetStatusCodes = targetOperation.Responses.Select(static response => response.StatusCode).ToHashSet();
        return legacyOperation.Responses
            .Where(legacyResponse => !targetStatusCodes.Contains(legacyResponse.StatusCode))
            .Select(legacyResponse => new ApiCompatibilityIssue(
                ApiCompatibilityIssueSeverity.Blocking,
                "missing-response-code",
                $"Target operation '{targetOperation.OperationId}' does not declare legacy response code {legacyResponse.StatusCode}."))
            .ToArray();
    }

    private static IReadOnlyList<ApiCompatibilityIssue> CompareResponseTypes(
        NormalizedApiOperation legacyOperation,
        NormalizedApiOperation targetOperation,
        NormalizedApiDocument legacyDocument,
        NormalizedApiDocument targetDocument,
        ApiOperationOverride? operationOverride)
    {
        if (legacyOperation.ResponseType is null || targetOperation.ResponseType is null)
        {
            return [];
        }

        return CompareTypes(
            legacyOperation.ResponseType,
            targetOperation.ResponseType,
            legacyDocument,
            targetDocument,
            "response-body",
            ignoreLegacyResponseStatus: true,
            propertyNameOverrides: operationOverride?.ResponseBodyPropertyMappings);
    }

    private static IReadOnlyList<ApiCompatibilityIssue> CompareTypes(
        NormalizedApiType legacyType,
        NormalizedApiType targetType,
        NormalizedApiDocument legacyDocument,
        NormalizedApiDocument targetDocument,
        string context,
        bool ignoreLegacyResponseStatus,
        IReadOnlyDictionary<string, string>? propertyNameOverrides = null,
        HashSet<string>? visitedSchemas = null)
    {
        visitedSchemas ??= new HashSet<string>(StringComparer.Ordinal);

        if (!AreCompatibleTypes(legacyType, targetType))
        {
            return
            [
                new ApiCompatibilityIssue(
                    ApiCompatibilityIssueSeverity.Blocking,
                    $"{context}-type-mismatch",
                    $"Legacy {context} type '{DescribeType(legacyType)}' is not compatible with target type '{DescribeType(targetType)}'.")
            ];
        }

        if (legacyType.Name == "array" && legacyType.ItemType is not null && targetType.ItemType is not null)
        {
            return CompareTypes(
                legacyType.ItemType,
                targetType.ItemType,
                legacyDocument,
                targetDocument,
                context,
                ignoreLegacyResponseStatus,
                propertyNameOverrides: propertyNameOverrides,
                visitedSchemas: visitedSchemas);
        }

        if (legacyType.SchemaId is null || targetType.SchemaId is null)
        {
            return [];
        }

        var visitedKey = $"{legacyType.SchemaId}->{targetType.SchemaId}";
        if (!visitedSchemas.Add(visitedKey))
        {
            return [];
        }

        if (!legacyDocument.Schemas.TryGetValue(legacyType.SchemaId, out var legacySchema) ||
            !targetDocument.Schemas.TryGetValue(targetType.SchemaId, out var targetSchema))
        {
            return [];
        }

        var issues = new List<ApiCompatibilityIssue>();

        foreach (var legacyProperty in legacySchema.Properties.Values)
        {
            if (ignoreLegacyResponseStatus &&
                string.Equals(legacyProperty.ComparableName, "RESPONSESTATUS", StringComparison.Ordinal))
            {
                continue;
            }

            var targetProperty = targetSchema.Properties.Values.FirstOrDefault(property =>
                string.Equals(
                    property.ComparableName,
                    ResolveComparableName(legacyProperty.Name, legacyProperty.ComparableName, propertyNameOverrides),
                    StringComparison.Ordinal));

            if (targetProperty is null)
            {
                issues.Add(new ApiCompatibilityIssue(
                    ApiCompatibilityIssueSeverity.Blocking,
                    $"{context}-property-missing",
                    $"Target schema '{targetSchema.SchemaId}' is missing legacy property '{legacyProperty.Name}'."));
                continue;
            }

            if (propertyNameOverrides?.ContainsKey(legacyProperty.Name) == true)
            {
                issues.Add(new ApiCompatibilityIssue(
                    ApiCompatibilityIssueSeverity.Warning,
                    $"{context}-property-name-override",
                    $"Legacy property '{legacyProperty.Name}' is explicitly overridden to target property '{targetProperty.Name}'."));
            }
            else if (!string.Equals(legacyProperty.Name, targetProperty.Name, StringComparison.Ordinal))
            {
                issues.Add(new ApiCompatibilityIssue(
                    ApiCompatibilityIssueSeverity.Warning,
                    $"{context}-property-name-normalization",
                    $"Legacy property '{legacyProperty.Name}' normalizes to target property '{targetProperty.Name}'."));
            }

            issues.AddRange(CompareTypes(
                legacyProperty.Type,
                targetProperty.Type,
                legacyDocument,
                targetDocument,
                context,
                ignoreLegacyResponseStatus,
                propertyNameOverrides: propertyNameOverrides,
                visitedSchemas: visitedSchemas));
        }

        return issues;
    }

    private static bool AreCompatibleParameterLocations(ApiParameterLocation legacyLocation, ApiParameterLocation targetLocation)
    {
        return legacyLocation == targetLocation ||
               (legacyLocation == ApiParameterLocation.Form && targetLocation == ApiParameterLocation.Query);
    }

    private static bool AreCompatibleTypes(NormalizedApiType legacyType, NormalizedApiType targetType)
    {
        if (legacyType.Name == "array" || targetType.Name == "array")
        {
            return legacyType.Name == targetType.Name;
        }

        if (legacyType.SchemaId is not null && targetType.SchemaId is not null)
        {
            return true;
        }

        return string.Equals(legacyType.Name, targetType.Name, StringComparison.Ordinal) &&
               string.Equals(legacyType.Format, targetType.Format, StringComparison.OrdinalIgnoreCase);
    }

    private static OperationCompatibilityResult CreateResult(
        string legacyOperationId,
        string? targetOperationId,
        IReadOnlyList<ApiCompatibilityIssue> issues)
    {
        var outcome = issues.Any(static issue => issue.Severity == ApiCompatibilityIssueSeverity.Blocking)
            ? ApiCompatibilityOutcome.HardIncompatibility
            : issues.Count == 0
                ? ApiCompatibilityOutcome.ExactMatch
                : ApiCompatibilityOutcome.ObviousNearMatch;

        return new OperationCompatibilityResult(legacyOperationId, targetOperationId, outcome, issues);
    }

    private static string CanonicalizeRoute(string route)
    {
        var segments = route.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(
            "/",
            segments.Select(static segment =>
                segment.StartsWith('{') && segment.EndsWith('}')
                    ? "{}"
                    : ApiNameNormalizer.Normalize(segment)));
    }

    private static int GetOutcomeScore(ApiCompatibilityOutcome outcome)
    {
        return outcome switch
        {
            ApiCompatibilityOutcome.ExactMatch => 2,
            ApiCompatibilityOutcome.ObviousNearMatch => 1,
            _ => 0
        };
    }

    private static string DescribeType(NormalizedApiType type)
    {
        if (type.Name == "array" && type.ItemType is not null)
        {
            return $"array<{DescribeType(type.ItemType)}>";
        }

        if (!string.IsNullOrWhiteSpace(type.SchemaId))
        {
            return type.SchemaId!;
        }

        return string.IsNullOrWhiteSpace(type.Format) ? type.Name : $"{type.Name}:{type.Format}";
    }

    public static string CreateRouteLookupKey(string method, string route)
    {
        return $"{method.ToUpperInvariant()} {route}";
    }

    private static string ResolveComparableName(
        string originalName,
        string fallbackComparableName,
        IReadOnlyDictionary<string, string>? overrides)
    {
        return overrides is not null && overrides.TryGetValue(originalName, out var overrideName)
            ? ApiNameNormalizer.Normalize(overrideName)
            : fallbackComparableName;
    }
}
