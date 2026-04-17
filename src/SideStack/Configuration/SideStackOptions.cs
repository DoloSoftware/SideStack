namespace SideStack.Configuration;

public sealed class SideStackOptions
{
    public const string SectionName = "SideStack";

    public ApiDocumentSourceOptions ServiceStackDocument { get; set; } = new();

    public ApiDocumentSourceOptions TargetWebApiDocument { get; set; } = new();

    public DownstreamTargetOptions Downstream { get; set; } = new();

    public List<OperationOverrideOptions> Overrides { get; set; } = [];
}

public sealed class ApiDocumentSourceOptions
{
    public string? FilePath { get; set; }

    public string? Url { get; set; }
}

public sealed class DownstreamTargetOptions
{
    public string? IngressBaseUrl { get; set; }

    public string? ServiceBaseUrl { get; set; }

    public int TimeoutSeconds { get; set; } = 100;
}

public sealed class OperationOverrideOptions
{
    public string LegacyOperationId { get; set; } = string.Empty;

    public string? TargetOperationId { get; set; }

    public Dictionary<string, string> RequestParameterMappings { get; set; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> RequestBodyPropertyMappings { get; set; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> ResponseBodyPropertyMappings { get; set; } = new(StringComparer.Ordinal);
}
