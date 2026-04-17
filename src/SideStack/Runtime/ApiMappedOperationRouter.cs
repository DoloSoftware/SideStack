using SideStack.Contracts;

namespace SideStack.Runtime;

public sealed class ApiMappedOperationRouter
{
    public RouteMatch? TryMatch(ApiMappingCache cache, string method, string requestPath)
    {
        foreach (var mappedOperation in cache.OperationsByLegacyOperationId.Values)
        {
            if (!string.Equals(mappedOperation.Method, method, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var legacyRoute in mappedOperation.LegacyRoutes)
            {
                if (!TryMatchRoute(legacyRoute, requestPath, out var routeValues))
                {
                    continue;
                }

                return new RouteMatch(
                    mappedOperation,
                    legacyRoute,
                    routeValues,
                    BindTargetRoute(legacyRoute, mappedOperation.TargetRoute, routeValues));
            }
        }

        return null;
    }

    private static bool TryMatchRoute(string routeTemplate, string requestPath, out IReadOnlyDictionary<string, string> routeValues)
    {
        var templateSegments = SplitPath(routeTemplate);
        var pathSegments = SplitPath(requestPath);

        if (templateSegments.Length != pathSegments.Length)
        {
            routeValues = new Dictionary<string, string>(StringComparer.Ordinal);
            return false;
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var index = 0; index < templateSegments.Length; index++)
        {
            var templateSegment = templateSegments[index];
            var pathSegment = pathSegments[index];

            if (IsRouteParameter(templateSegment))
            {
                values[templateSegment[1..^1]] = pathSegment;
                continue;
            }

            if (!string.Equals(templateSegment, pathSegment, StringComparison.OrdinalIgnoreCase))
            {
                routeValues = new Dictionary<string, string>(StringComparer.Ordinal);
                return false;
            }
        }

        routeValues = values;
        return true;
    }

    private static string BindTargetRoute(
        string legacyRouteTemplate,
        string targetRouteTemplate,
        IReadOnlyDictionary<string, string> legacyRouteValues)
    {
        var legacySegments = SplitPath(legacyRouteTemplate);
        var targetSegments = SplitPath(targetRouteTemplate);
        var boundSegments = new string[targetSegments.Length];

        for (var index = 0; index < targetSegments.Length; index++)
        {
            if (!IsRouteParameter(targetSegments[index]))
            {
                boundSegments[index] = targetSegments[index];
                continue;
            }

            var legacySegment = legacySegments[index];
            var legacyParameterName = IsRouteParameter(legacySegment) ? legacySegment[1..^1] : string.Empty;
            boundSegments[index] = legacyRouteValues[legacyParameterName];
        }

        return "/" + string.Join('/', boundSegments);
    }

    private static bool IsRouteParameter(string segment)
    {
        return segment.StartsWith('{') && segment.EndsWith('}');
    }

    private static string[] SplitPath(string path)
    {
        return path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
    }
}

public sealed record RouteMatch(
    ApiMappedOperation Operation,
    string MatchedLegacyRoute,
    IReadOnlyDictionary<string, string> RouteValues,
    string TargetPath);
