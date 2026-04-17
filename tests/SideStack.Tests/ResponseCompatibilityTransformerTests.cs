using System.Text.Json;
using System.Text;
using SideStack.Contracts;
using SideStack.Runtime;

namespace SideStack.Tests;

public sealed class ResponseCompatibilityTransformerTests
{
    private static readonly string FixturesDirectory =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures"));

    [Fact]
    public void Transformer_renames_success_response_properties_back_to_legacy_shape()
    {
        using var legacyDocument = LoadJson("serviceStack/swagger12/order-detail/orders.api.json");
        using var targetDocument = LoadJson("targets/order-detail.openapi3.json");

        var cache = ApiCompatibilityAnalyzer.BuildMappingCache(
            ApiDocumentLoader.Load("legacy", legacyDocument),
            ApiDocumentLoader.Load("target", targetDocument));

        var transformer = new ResponseCompatibilityTransformer();
        var response = new ProxyForwardResponse(
            200,
            Encoding.UTF8.GetBytes("{\"result\":{\"id\":42,\"customerName\":\"ACME\",\"lineCount\":3}}"),
            new Dictionary<string, string[]>
            {
                ["Content-Type"] = ["application/json"]
            });

        var transformed = transformer.Transform(response, cache, cache.OperationsByLegacyOperationId["GetOrderDetail"]);
        var body = Encoding.UTF8.GetString(transformed.Body);

        Assert.Contains("\"customer_name\":\"ACME\"", body);
        Assert.Contains("\"line_count\":3", body);
    }

    [Fact]
    public void Transformer_populates_response_status_for_error_responses()
    {
        using var legacyDocument = LoadJson("serviceStack/swagger12/attachment-command/attachments.api.json");
        using var targetDocument = LoadJson("targets/attachment-command.openapi3.json");

        var cache = ApiCompatibilityAnalyzer.BuildMappingCache(
            ApiDocumentLoader.Load("legacy", legacyDocument),
            ApiDocumentLoader.Load("target", targetDocument));

        var transformer = new ResponseCompatibilityTransformer();
        var response = new ProxyForwardResponse(
            400,
            Encoding.UTF8.GetBytes("{\"code\":\"Validation\",\"message\":\"Bad input\"}"),
            new Dictionary<string, string[]>
            {
                ["Content-Type"] = ["application/json"]
            });

        var transformed = transformer.Transform(response, cache, cache.OperationsByLegacyOperationId["UploadAttachment"]);
        var body = Encoding.UTF8.GetString(transformed.Body);

        Assert.Contains("\"response_status\"", body);
        Assert.Contains("\"error_code\":\"Validation\"", body);
        Assert.Contains("\"message\":\"Bad input\"", body);
    }

    [Fact]
    public void Transformer_applies_explicit_response_property_overrides()
    {
        using var legacyDocument = LoadJson("serviceStack/openapi20/report-sync/openapi.json");
        using var targetDocument = LoadJson("targets/report-sync.openapi3.json");

        var cache = ApiCompatibilityAnalyzer.BuildMappingCache(
            ApiDocumentLoader.Load("legacy", legacyDocument),
            ApiDocumentLoader.Load("target", targetDocument),
            new ApiOverrideConfiguration(new Dictionary<string, ApiOperationOverride>(StringComparer.Ordinal)
            {
                ["SyncReport"] = new(
                    "SyncReport",
                    "Reports_Sync",
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["include_archived"] = "historyMode"
                    },
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["payload_name"] = "displayLabel"
                    },
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["order_total"] = "grandTotal"
                    })
            }));

        var transformer = new ResponseCompatibilityTransformer();
        var response = new ProxyForwardResponse(
            200,
            Encoding.UTF8.GetBytes("{\"result\":{\"grandTotal\":12.5}}"),
            new Dictionary<string, string[]>
            {
                ["Content-Type"] = ["application/json"]
            });

        var transformed = transformer.Transform(response, cache, cache.OperationsByLegacyOperationId["SyncReport"]);
        var body = Encoding.UTF8.GetString(transformed.Body);

        Assert.Contains("\"order_total\":12.5", body);
        Assert.DoesNotContain("\"grandTotal\"", body);
    }

    private static JsonDocument LoadJson(string relativePath)
    {
        var normalizedRelativePath = relativePath.Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.Combine(FixturesDirectory, normalizedRelativePath);
        return JsonDocument.Parse(File.ReadAllText(fullPath));
    }
}
