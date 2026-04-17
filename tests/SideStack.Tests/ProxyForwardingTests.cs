using System.Text.Json;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using SideStack.Configuration;
using SideStack.Contracts;
using SideStack.Runtime;

namespace SideStack.Tests;

public sealed class ProxyForwardingTests
{
    private static readonly string FixturesDirectory =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures"));

    [Fact]
    public void Router_matches_legacy_alias_routes_and_binds_target_path()
    {
        using var legacyDocument = LoadJson("serviceStack/swagger12/order-detail/orders.api.json");
        using var targetDocument = LoadJson("targets/order-detail.openapi3.json");

        var cache = ApiCompatibilityAnalyzer.BuildMappingCache(
            ApiDocumentLoader.Load("legacy", legacyDocument),
            ApiDocumentLoader.Load("target", targetDocument));

        var router = new ApiMappedOperationRouter();
        var match = router.TryMatch(cache, "GET", "/legacy-orders/42");

        Assert.NotNull(match);
        Assert.Equal("/orders/42", match!.TargetPath);
        Assert.Equal("42", match.RouteValues["Id"]);
    }

    [Fact]
    public async Task Forwarder_proxies_exact_match_requests()
    {
        using var legacyDocument = LoadJson("serviceStack/openapi20/customer-search/openapi.json");
        using var targetDocument = LoadJson("targets/customer-search.openapi3.json");

        var cache = ApiCompatibilityAnalyzer.BuildMappingCache(
            ApiDocumentLoader.Load("legacy", legacyDocument),
            ApiDocumentLoader.Load("target", targetDocument));

        var router = new ApiMappedOperationRouter();
        var match = router.TryMatch(cache, "GET", "/customers/search");
        Assert.NotNull(match);

        var handler = new CapturingMessageHandler();
        var forwarder = new ProxyForwarder(
            new StubHttpClientFactory(new HttpClient(handler)),
            new DownstreamTargetResolver(Options.Create(new SideStackOptions
            {
                Downstream = new DownstreamTargetOptions
                {
                    IngressBaseUrl = "https://downstream.example",
                    TimeoutSeconds = 15
                }
            })),
            new RequestCompatibilityTransformer(),
            new ResponseCompatibilityTransformer());

        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/customers/search";
        context.Request.QueryString = new QueryString("?term=coffee");
        context.Request.Headers["X-Tenant"] = "tenant-a";

        var response = await forwarder.ForwardAsync(context, cache, match!, CancellationToken.None);

        Assert.Equal(200, response.StatusCode);
        Assert.Equal("https://downstream.example/customers/search?term=coffee", handler.LastRequest!.RequestUri!.ToString());
        Assert.True(handler.LastRequest.Headers.TryGetValues("X-Tenant", out var tenantValues));
        Assert.Equal("tenant-a", Assert.Single(tenantValues));
    }

    [Fact]
    public async Task Forwarder_proxies_exact_match_post_bodies_without_mutation()
    {
        using var legacyDocument = LoadJson("serviceStack/openapi20/customer-search/openapi.json");
        using var targetDocument = LoadJson("targets/customer-search.openapi3.json");

        var cache = ApiCompatibilityAnalyzer.BuildMappingCache(
            ApiDocumentLoader.Load("legacy", legacyDocument),
            ApiDocumentLoader.Load("target", targetDocument));

        var router = new ApiMappedOperationRouter();
        var match = router.TryMatch(cache, "POST", "/customers/search");
        Assert.NotNull(match);

        var handler = new CapturingMessageHandler();
        var forwarder = new ProxyForwarder(
            new StubHttpClientFactory(new HttpClient(handler)),
            new DownstreamTargetResolver(Options.Create(new SideStackOptions
            {
                Downstream = new DownstreamTargetOptions
                {
                    ServiceBaseUrl = "https://customer-service.default.svc.cluster.local",
                    TimeoutSeconds = 15
                }
            })),
            new RequestCompatibilityTransformer(),
            new ResponseCompatibilityTransformer());

        var requestBody = "{\"term\":\"coffee\",\"includeInactive\":false}";
        var requestBytes = Encoding.UTF8.GetBytes(requestBody);

        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = "/customers/search";
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = requestBytes.Length;
        context.Request.Headers["X-Tenant"] = "tenant-a";
        context.Request.Body = new MemoryStream(requestBytes);

        var response = await forwarder.ForwardAsync(context, cache, match!, CancellationToken.None);

        Assert.Equal(200, response.StatusCode);
        Assert.Equal("https://customer-service.default.svc.cluster.local/customers/search", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal(requestBody, handler.LastRequestBody);
        Assert.Equal("application/json", handler.LastRequestContentType);
    }

    [Fact]
    public void Downstream_target_resolver_uses_service_base_url_when_ingress_is_not_set()
    {
        var resolver = new DownstreamTargetResolver(Options.Create(new SideStackOptions
        {
            Downstream = new DownstreamTargetOptions
            {
                ServiceBaseUrl = "https://customer-service.default.svc.cluster.local"
            }
        }));

        Assert.Equal("https://customer-service.default.svc.cluster.local/", resolver.ResolveBaseUri().ToString());
    }

    [Fact]
    public async Task Forwarder_transforms_near_match_requests_and_responses()
    {
        using var legacyDocument = LoadJson("serviceStack/swagger12/order-detail/orders.api.json");
        using var targetDocument = LoadJson("targets/order-detail.openapi3.json");

        var cache = ApiCompatibilityAnalyzer.BuildMappingCache(
            ApiDocumentLoader.Load("legacy", legacyDocument),
            ApiDocumentLoader.Load("target", targetDocument));

        var router = new ApiMappedOperationRouter();
        var match = router.TryMatch(cache, "GET", "/orders/42");
        Assert.NotNull(match);

        var handler = new CapturingMessageHandler(System.Net.HttpStatusCode.OK, "{\"result\":{\"id\":42,\"customerName\":\"ACME\",\"lineCount\":3}}");
        var forwarder = new ProxyForwarder(
            new StubHttpClientFactory(new HttpClient(handler)),
            new DownstreamTargetResolver(Options.Create(new SideStackOptions
            {
                Downstream = new DownstreamTargetOptions
                {
                    IngressBaseUrl = "https://downstream.example",
                    TimeoutSeconds = 15
                }
            })),
            new RequestCompatibilityTransformer(),
            new ResponseCompatibilityTransformer());

        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/orders/42";
        context.Request.QueryString = new QueryString("?include_lines=full");

        var response = await forwarder.ForwardAsync(context, cache, match!, CancellationToken.None);
        var body = Encoding.UTF8.GetString(response.Body);

        Assert.Equal("https://downstream.example/orders/42?includeLines=full", handler.LastRequest!.RequestUri!.ToString());
        Assert.Contains("\"customer_name\":\"ACME\"", body);
        Assert.Contains("\"line_count\":3", body);
    }

    [Fact]
    public async Task Forwarder_transforms_error_responses_into_response_status_shape()
    {
        using var legacyDocument = LoadJson("serviceStack/swagger12/attachment-command/attachments.api.json");
        using var targetDocument = LoadJson("targets/attachment-command.openapi3.json");

        var cache = ApiCompatibilityAnalyzer.BuildMappingCache(
            ApiDocumentLoader.Load("legacy", legacyDocument),
            ApiDocumentLoader.Load("target", targetDocument));

        var router = new ApiMappedOperationRouter();
        var match = router.TryMatch(cache, "POST", "/attachments");
        Assert.NotNull(match);

        var handler = new CapturingMessageHandler(System.Net.HttpStatusCode.BadRequest, "{\"code\":\"Validation\",\"message\":\"Bad input\"}");
        var forwarder = new ProxyForwarder(
            new StubHttpClientFactory(new HttpClient(handler)),
            new DownstreamTargetResolver(Options.Create(new SideStackOptions
            {
                Downstream = new DownstreamTargetOptions
                {
                    ServiceBaseUrl = "https://customer-service.default.svc.cluster.local",
                    TimeoutSeconds = 15
                }
            })),
            new RequestCompatibilityTransformer(),
            new ResponseCompatibilityTransformer());

        var body = "{\"file_name\":\"doc.txt\",\"tags\":[\"one\"]}";
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = "/attachments";
        context.Request.QueryString = new QueryString("?upload_mode=append");
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = bodyBytes.Length;
        context.Request.Body = new MemoryStream(bodyBytes);
        context.Request.Headers["X-Tenant"] = "tenant-a";

        var response = await forwarder.ForwardAsync(context, cache, match!, CancellationToken.None);
        var responseBody = Encoding.UTF8.GetString(response.Body);

        Assert.Equal("https://customer-service.default.svc.cluster.local/attachments?uploadMode=append", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("{\"fileName\":\"doc.txt\",\"tags\":[\"one\"]}", handler.LastRequestBody);
        Assert.Contains("\"response_status\"", responseBody);
        Assert.Contains("\"error_code\":\"Validation\"", responseBody);
    }

    private static JsonDocument LoadJson(string relativePath)
    {
        var normalizedRelativePath = relativePath.Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.Combine(FixturesDirectory, normalizedRelativePath);
        return JsonDocument.Parse(File.ReadAllText(fullPath));
    }

    private sealed class StubHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            return client;
        }
    }

    private sealed class CapturingMessageHandler : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        public string? LastRequestBody { get; private set; }

        public string? LastRequestContentType { get; private set; }

        private readonly System.Net.HttpStatusCode statusCode;
        private readonly string responseBody;

        public CapturingMessageHandler()
            : this(System.Net.HttpStatusCode.OK, "{\"ok\":true}")
        {
        }

        public CapturingMessageHandler(System.Net.HttpStatusCode statusCode, string responseBody)
        {
            this.statusCode = statusCode;
            this.responseBody = responseBody;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastRequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            LastRequestContentType = request.Content?.Headers.ContentType?.MediaType;

            return new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
            };
        }
    }
}
