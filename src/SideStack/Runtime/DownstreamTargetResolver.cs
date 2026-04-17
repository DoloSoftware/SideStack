using Microsoft.Extensions.Options;
using SideStack.Configuration;

namespace SideStack.Runtime;

public sealed class DownstreamTargetResolver(IOptions<SideStackOptions> options)
{
    public Uri ResolveBaseUri()
    {
        var downstream = options.Value.Downstream;
        var rawBaseUrl = !string.IsNullOrWhiteSpace(downstream.IngressBaseUrl)
            ? downstream.IngressBaseUrl
            : downstream.ServiceBaseUrl;

        if (string.IsNullOrWhiteSpace(rawBaseUrl))
        {
            throw new InvalidOperationException("Downstream target configuration must define either IngressBaseUrl or ServiceBaseUrl.");
        }

        return new Uri(AppendTrailingSlash(rawBaseUrl), UriKind.Absolute);
    }

    public TimeSpan ResolveTimeout()
    {
        return TimeSpan.FromSeconds(options.Value.Downstream.TimeoutSeconds);
    }

    private static string AppendTrailingSlash(string value)
    {
        return value.EndsWith('/') ? value : $"{value}/";
    }
}
