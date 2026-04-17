using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using SideStack.Contracts;
using SideStack.Runtime;

namespace SideStack.Tests;

public sealed class RequestCompatibilityTransformerTests
{
    private static readonly string FixturesDirectory =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures"));

    [Fact]
    public async Task Transformer_renames_query_parameters_for_obvious_near_matches()
    {
        using var legacyDocument = LoadJson("serviceStack/swagger12/order-detail/orders.api.json");
        using var targetDocument = LoadJson("targets/order-detail.openapi3.json");

        var cache = ApiCompatibilityAnalyzer.BuildMappingCache(
            ApiDocumentLoader.Load("legacy", legacyDocument),
            ApiDocumentLoader.Load("target", targetDocument));

        var transformer = new RequestCompatibilityTransformer();
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/orders/42";
        context.Request.QueryString = new QueryString("?include_lines=full");

        var result = await transformer.TransformAsync(
            context.Request,
            cache,
            cache.OperationsByLegacyOperationId["GetOrderDetail"],
            CancellationToken.None);

        Assert.True(result.QueryParameters.ContainsKey("includeLines"));
        Assert.Equal("full", Assert.Single(result.QueryParameters["includeLines"]));
    }

    [Fact]
    public async Task Transformer_renames_json_request_body_properties()
    {
        using var legacyDocument = LoadJson("serviceStack/swagger12/attachment-command/attachments.api.json");
        using var targetDocument = LoadJson("targets/attachment-command.openapi3.json");

        var cache = ApiCompatibilityAnalyzer.BuildMappingCache(
            ApiDocumentLoader.Load("legacy", legacyDocument),
            ApiDocumentLoader.Load("target", targetDocument));

        var transformer = new RequestCompatibilityTransformer();
        var context = new DefaultHttpContext();
        var body = "{\"file_name\":\"doc.txt\",\"tags\":[\"one\"]}";
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        context.Request.Method = "POST";
        context.Request.Path = "/attachments";
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = bodyBytes.Length;
        context.Request.Body = new MemoryStream(bodyBytes);
        context.Request.QueryString = new QueryString("?upload_mode=append");
        context.Request.Headers["X-Tenant"] = "tenant-a";

        var result = await transformer.TransformAsync(
            context.Request,
            cache,
            cache.OperationsByLegacyOperationId["UploadAttachment"],
            CancellationToken.None);

        Assert.Equal("append", Assert.Single(result.QueryParameters["uploadMode"]));
        Assert.NotNull(result.Body);

        using var transformedBody = JsonDocument.Parse(result.Body!.Content);
        Assert.True(transformedBody.RootElement.TryGetProperty("fileName", out _));
        Assert.False(transformedBody.RootElement.TryGetProperty("file_name", out _));
    }

    [Fact]
    public async Task Transformer_applies_explicit_overrides_for_non_obvious_names()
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

        var transformer = new RequestCompatibilityTransformer();
        var context = new DefaultHttpContext();
        var body = "{\"payload_name\":\"Quarterly\"}";
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        context.Request.Method = "POST";
        context.Request.Path = "/reports/sync";
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = bodyBytes.Length;
        context.Request.Body = new MemoryStream(bodyBytes);
        context.Request.QueryString = new QueryString("?include_archived=true");

        var result = await transformer.TransformAsync(
            context.Request,
            cache,
            cache.OperationsByLegacyOperationId["SyncReport"],
            CancellationToken.None);

        Assert.Equal("true", Assert.Single(result.QueryParameters["historyMode"]));
        Assert.NotNull(result.Body);

        using var transformedBody = JsonDocument.Parse(result.Body!.Content);
        Assert.True(transformedBody.RootElement.TryGetProperty("displayLabel", out _));
        Assert.False(transformedBody.RootElement.TryGetProperty("payload_name", out _));
    }

    private static JsonDocument LoadJson(string relativePath)
    {
        var normalizedRelativePath = relativePath.Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.Combine(FixturesDirectory, normalizedRelativePath);
        return JsonDocument.Parse(File.ReadAllText(fullPath));
    }
}
