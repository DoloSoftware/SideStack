using System.Net.Http.Headers;
using System.Diagnostics;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.WebUtilities;
using SideStack.Contracts;

namespace SideStack.Runtime;

public sealed class ProxyForwarder(
    IHttpClientFactory httpClientFactory,
    DownstreamTargetResolver downstreamTargetResolver,
    RequestCompatibilityTransformer requestCompatibilityTransformer,
    ResponseCompatibilityTransformer responseCompatibilityTransformer)
{
    public async Task<ProxyForwardResponse> ForwardAsync(
        HttpContext context,
        ApiMappingCache cache,
        RouteMatch routeMatch,
        CancellationToken cancellationToken)
    {
        var startedAt = Stopwatch.GetTimestamp();
        using var activity = SideStackTelemetry.ActivitySource.StartActivity("sidestack.forward-request", ActivityKind.Server);
        activity?.SetTag("http.request.method", context.Request.Method);
        activity?.SetTag("sidestack.legacy_operation", routeMatch.Operation.LegacyOperationId);
        activity?.SetTag("sidestack.target_operation", routeMatch.Operation.TargetOperationId);
        activity?.SetTag("sidestack.match_outcome", routeMatch.Operation.Outcome.ToString());

        var client = httpClientFactory.CreateClient();
        client.Timeout = downstreamTargetResolver.ResolveTimeout();
        var transformedRequest = await requestCompatibilityTransformer.TransformAsync(context.Request, cache, routeMatch.Operation, cancellationToken);

        using var requestMessage = new HttpRequestMessage(new HttpMethod(context.Request.Method), BuildTargetUri(routeMatch, transformedRequest));
        activity?.SetTag("url.full", requestMessage.RequestUri?.ToString());

        if (transformedRequest.Body is not null)
        {
            requestMessage.Content = new ByteArrayContent(transformedRequest.Body.Content);
            requestMessage.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(transformedRequest.Body.ContentType);
        }

        CopyRequestHeaders(transformedRequest.Headers, requestMessage);

        try
        {
            using var responseMessage = await client.SendAsync(requestMessage, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var responseBody = await responseMessage.Content.ReadAsByteArrayAsync(cancellationToken);
            activity?.SetTag("http.response.status_code", (int)responseMessage.StatusCode);

            if ((int)responseMessage.StatusCode >= 400)
            {
                SideStackTelemetry.ForwardingFailureCounter.Add(1);
            }
            else
            {
                SideStackTelemetry.ForwardedRequestCounter.Add(1);
            }

            var response = ProxyForwardResponse.FromHttpResponseMessage(responseMessage, responseBody);
            return responseCompatibilityTransformer.Transform(response, cache, routeMatch.Operation);
        }
        catch (Exception exception)
        {
            SideStackTelemetry.ForwardingFailureCounter.Add(1);
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            throw;
        }
        finally
        {
            var elapsed = Stopwatch.GetElapsedTime(startedAt);
            SideStackTelemetry.ForwardingDurationMilliseconds.Record(elapsed.TotalMilliseconds);
        }
    }

    private Uri BuildTargetUri(RouteMatch routeMatch, RequestTransformationResult transformedRequest)
    {
        var baseUri = downstreamTargetResolver.ResolveBaseUri();
        var targetUri = new Uri(baseUri, routeMatch.TargetPath);
        if (transformedRequest.QueryParameters.Count == 0)
        {
            return targetUri;
        }

        var queryBuilder = new QueryBuilder();
        foreach (var pair in transformedRequest.QueryParameters)
        {
            foreach (var value in pair.Value)
            {
                queryBuilder.Add(pair.Key, value);
            }
        }

        var uriBuilder = new UriBuilder(targetUri)
        {
            Query = queryBuilder.ToQueryString().Value?[1..] ?? string.Empty
        };

        return uriBuilder.Uri;
    }

    private static void CopyRequestHeaders(IReadOnlyDictionary<string, string[]> headers, HttpRequestMessage requestMessage)
    {
        foreach (var header in headers)
        {
            if (string.Equals(header.Key, "Host", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!requestMessage.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray()) &&
                requestMessage.Content is not null)
            {
                requestMessage.Content.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
            }
        }
    }
}

public sealed record ProxyForwardResponse(
    int StatusCode,
    byte[] Body,
    IReadOnlyDictionary<string, string[]> Headers)
{
    public static ProxyForwardResponse FromHttpResponseMessage(HttpResponseMessage responseMessage, byte[] body)
    {
        var headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        foreach (var header in responseMessage.Headers)
        {
            headers[header.Key] = header.Value.ToArray();
        }

        foreach (var header in responseMessage.Content.Headers)
        {
            headers[header.Key] = header.Value.ToArray();
        }

        return new ProxyForwardResponse((int)responseMessage.StatusCode, body, headers);
    }

    public async Task WriteToAsync(HttpContext context, CancellationToken cancellationToken)
    {
        context.Response.StatusCode = StatusCode;

        foreach (var header in Headers)
        {
            if (string.Equals(header.Key, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            context.Response.Headers[header.Key] = header.Value;
        }

        if (Body.Length > 0)
        {
            await context.Response.Body.WriteAsync(Body, cancellationToken);
        }
    }
}
