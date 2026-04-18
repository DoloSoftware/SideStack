using Microsoft.Extensions.Options;

namespace SideStack.Configuration;

public sealed class SideStackOptionsValidator : IValidateOptions<SideStackOptions>
{
    public ValidateOptionsResult Validate(string? name, SideStackOptions options)
    {
        var failures = new List<string>();

        ValidateDocumentSource(options.ServiceStackDocument, "ServiceStackDocument", failures);
        ValidateDocumentSource(options.TargetWebApiDocument, "TargetWebApiDocument", failures);
        ValidateDownstream(options.Downstream, failures);
        ValidateOverrides(options.Overrides, failures);

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidateDocumentSource(ApiDocumentSourceOptions source, string name, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(source.FilePath) && string.IsNullOrWhiteSpace(source.Url))
        {
            failures.Add($"{name} must define either FilePath or Url.");
            return;
        }

        if (!string.IsNullOrWhiteSpace(source.Url) && !Uri.TryCreate(source.Url, UriKind.Absolute, out _))
        {
            failures.Add($"{name}.Url must be a valid absolute URL.");
        }
    }

    private static void ValidateDownstream(DownstreamTargetOptions downstream, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(downstream.IngressBaseUrl) && string.IsNullOrWhiteSpace(downstream.ServiceBaseUrl))
        {
            failures.Add("Downstream must define either IngressBaseUrl or ServiceBaseUrl.");
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(downstream.IngressBaseUrl)
                && !Uri.TryCreate(downstream.IngressBaseUrl, UriKind.Absolute, out _))
            {
                failures.Add("Downstream.IngressBaseUrl must be a valid absolute URL.");
            }

            if (!string.IsNullOrWhiteSpace(downstream.ServiceBaseUrl)
                && !Uri.TryCreate(downstream.ServiceBaseUrl, UriKind.Absolute, out _))
            {
                failures.Add("Downstream.ServiceBaseUrl must be a valid absolute URL.");
            }
        }

        if (downstream.TimeoutSeconds <= 0)
        {
            failures.Add("Downstream.TimeoutSeconds must be greater than zero.");
        }
    }

    private static void ValidateOverrides(List<OperationOverrideOptions> overrides, List<string> failures)
    {
        for (var i = 0; i < overrides.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(overrides[i].LegacyOperationId))
            {
                failures.Add($"Overrides[{i}].LegacyOperationId must not be empty.");
            }
        }
    }
}
