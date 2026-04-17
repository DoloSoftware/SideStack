using System.Text.Json;
using SideStack.Configuration;

namespace SideStack.Runtime;

public interface IApiDocumentSourceReader
{
    Task<JsonDocument> ReadAsync(ApiDocumentSourceOptions source, CancellationToken cancellationToken);
}

public sealed class ApiDocumentSourceReader(IHttpClientFactory httpClientFactory) : IApiDocumentSourceReader
{
    public async Task<JsonDocument> ReadAsync(ApiDocumentSourceOptions source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (!string.IsNullOrWhiteSpace(source.FilePath))
        {
            var content = await File.ReadAllTextAsync(source.FilePath, cancellationToken);
            return JsonDocument.Parse(content);
        }

        if (!string.IsNullOrWhiteSpace(source.Url))
        {
            var client = httpClientFactory.CreateClient();
            var content = await client.GetStringAsync(source.Url, cancellationToken);
            return JsonDocument.Parse(content);
        }

        throw new InvalidOperationException("An API document source must define either FilePath or Url.");
    }
}
