using System.Text.Json;
using SideStack.Contracts;

namespace SideStack.Tests;

public sealed class ApiCompatibilityAnalyzerTests
{
    private static readonly string FixturesDirectory =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures"));

    [Fact]
    public void Analyzer_matches_fixture_expectations()
    {
        using var manifest = LoadJson("fixture-manifest.json");

        foreach (var scenario in manifest.RootElement.GetProperty("scenarios").EnumerateArray())
        {
            var files = scenario.GetProperty("files");
            var legacyPath = files.TryGetProperty("serviceStackApi", out var serviceStackApi)
                ? serviceStackApi.GetString()!
                : files.GetProperty("serviceStackOpenApi").GetString()!;
            var targetPath = files.GetProperty("targetOpenApi").GetString()!;
            var expectedOutcome = scenario.GetProperty("expectedCompatibilityOutcome").GetString()!;

            using var legacyDocument = LoadJson(legacyPath);
            using var targetDocument = LoadJson(targetPath);

            var legacy = ApiDocumentLoader.Load($"{scenario.GetProperty("id").GetString()}-legacy", legacyDocument);
            var target = ApiDocumentLoader.Load($"{scenario.GetProperty("id").GetString()}-target", targetDocument);
            var overrides = files.TryGetProperty("overrides", out var overridePath)
                ? LoadOverrides(overridePath.GetString()!)
                : ApiOverrideConfiguration.Empty;
            var analysis = ApiCompatibilityAnalyzer.Analyze(legacy, target, overrides);

            Assert.All(
                analysis.OperationResults.Values,
                result => Assert.Equal(expectedOutcome, ToFixtureOutcome(result.Outcome)));
        }
    }

    [Fact]
    public void Mapping_cache_includes_all_legacy_routes_for_compatible_operations()
    {
        using var legacyDocument = LoadJson("serviceStack/swagger12/order-detail/orders.api.json");
        using var targetDocument = LoadJson("targets/order-detail.openapi3.json");

        var legacy = ApiDocumentLoader.Load("order-detail-legacy", legacyDocument);
        var target = ApiDocumentLoader.Load("order-detail-target", targetDocument);

        var cache = ApiCompatibilityAnalyzer.BuildMappingCache(legacy, target);

        Assert.True(cache.IsReady);
        Assert.True(cache.RouteLookup.ContainsKey(ApiCompatibilityAnalyzer.CreateRouteLookupKey("GET", "/orders/{Id}")));
        Assert.True(cache.RouteLookup.ContainsKey(ApiCompatibilityAnalyzer.CreateRouteLookupKey("GET", "/legacy-orders/{Id}")));
        Assert.Equal("Orders_GetDetail", cache.OperationsByLegacyOperationId["GetOrderDetail"].TargetOperationId);
    }

    [Fact]
    public void Mapping_cache_reports_not_ready_when_hard_incompatibilities_exist()
    {
        using var legacyDocument = LoadJson("serviceStack/openapi20/inventory-detail/openapi.json");
        using var targetDocument = LoadJson("targets/inventory-detail.openapi3.json");

        var legacy = ApiDocumentLoader.Load("inventory-detail-legacy", legacyDocument);
        var target = ApiDocumentLoader.Load("inventory-detail-target", targetDocument);

        var cache = ApiCompatibilityAnalyzer.BuildMappingCache(legacy, target);

        Assert.False(cache.IsReady);
        Assert.Empty(cache.OperationsByLegacyOperationId);
    }

    private static string ToFixtureOutcome(ApiCompatibilityOutcome outcome)
    {
        return outcome switch
        {
            ApiCompatibilityOutcome.ExactMatch => "exact-match",
            ApiCompatibilityOutcome.ObviousNearMatch => "obvious-near-match",
            _ => "hard-incompatibility"
        };
    }

    private static JsonDocument LoadJson(string relativePath)
    {
        var normalizedRelativePath = relativePath.Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.Combine(FixturesDirectory, normalizedRelativePath);
        return JsonDocument.Parse(File.ReadAllText(fullPath));
    }

    private static ApiOverrideConfiguration LoadOverrides(string relativePath)
    {
        using var document = LoadJson(relativePath);
        var operations = document.RootElement.GetProperty("operations")
            .EnumerateArray()
            .Select(operation => new ApiOperationOverride(
                operation.GetProperty("legacyOperationId").GetString() ?? string.Empty,
                operation.TryGetProperty("targetOperationId", out var targetOperationId) ? targetOperationId.GetString() : null,
                ReadMappings(operation, "requestParameterMappings"),
                ReadMappings(operation, "requestBodyPropertyMappings"),
                ReadMappings(operation, "responseBodyPropertyMappings")))
            .ToDictionary(static operation => operation.LegacyOperationId, StringComparer.Ordinal);

        return new ApiOverrideConfiguration(operations);
    }

    private static IReadOnlyDictionary<string, string> ReadMappings(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var mappingElement) || mappingElement.ValueKind != JsonValueKind.Object)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        return mappingElement.EnumerateObject()
            .ToDictionary(static item => item.Name, static item => item.Value.GetString() ?? string.Empty, StringComparer.Ordinal);
    }
}
