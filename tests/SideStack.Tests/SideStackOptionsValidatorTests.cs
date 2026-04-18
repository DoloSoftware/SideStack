using Microsoft.Extensions.Options;
using SideStack.Configuration;

namespace SideStack.Tests;

public sealed class SideStackOptionsValidatorTests
{
    private readonly SideStackOptionsValidator _validator = new();

    [Fact]
    public void Validate_succeeds_for_valid_file_path_configuration()
    {
        var options = ValidOptionsWithFilePaths();

        var result = _validator.Validate(null, options);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validate_succeeds_for_valid_url_configuration()
    {
        var options = new SideStackOptions
        {
            ServiceStackDocument = new ApiDocumentSourceOptions { Url = "https://legacy.example.com/swagger.json" },
            TargetWebApiDocument = new ApiDocumentSourceOptions { Url = "https://api.example.com/openapi.json" },
            Downstream = new DownstreamTargetOptions { IngressBaseUrl = "https://api.example.com" }
        };

        var result = _validator.Validate(null, options);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validate_fails_when_ServiceStackDocument_source_is_missing()
    {
        var options = ValidOptionsWithFilePaths();
        options.ServiceStackDocument = new ApiDocumentSourceOptions();

        var result = _validator.Validate(null, options);

        Assert.False(result.Succeeded);
        Assert.Contains("ServiceStackDocument must define either FilePath or Url.", result.Failures!);
    }

    [Fact]
    public void Validate_fails_when_TargetWebApiDocument_source_is_missing()
    {
        var options = ValidOptionsWithFilePaths();
        options.TargetWebApiDocument = new ApiDocumentSourceOptions();

        var result = _validator.Validate(null, options);

        Assert.False(result.Succeeded);
        Assert.Contains("TargetWebApiDocument must define either FilePath or Url.", result.Failures!);
    }

    [Fact]
    public void Validate_fails_when_ServiceStackDocument_url_is_not_absolute()
    {
        var options = ValidOptionsWithFilePaths();
        options.ServiceStackDocument = new ApiDocumentSourceOptions { Url = "not-a-url" };

        var result = _validator.Validate(null, options);

        Assert.False(result.Succeeded);
        Assert.Contains("ServiceStackDocument.Url must be a valid absolute URL.", result.Failures!);
    }

    [Fact]
    public void Validate_fails_when_TargetWebApiDocument_url_is_not_absolute()
    {
        var options = ValidOptionsWithFilePaths();
        options.TargetWebApiDocument = new ApiDocumentSourceOptions { Url = "/relative/path.json" };

        var result = _validator.Validate(null, options);

        Assert.False(result.Succeeded);
        Assert.Contains("TargetWebApiDocument.Url must be a valid absolute URL.", result.Failures!);
    }

    [Fact]
    public void Validate_fails_when_downstream_target_is_missing()
    {
        var options = ValidOptionsWithFilePaths();
        options.Downstream = new DownstreamTargetOptions();

        var result = _validator.Validate(null, options);

        Assert.False(result.Succeeded);
        Assert.Contains("Downstream must define either IngressBaseUrl or ServiceBaseUrl.", result.Failures!);
    }

    [Fact]
    public void Validate_fails_when_downstream_ingress_url_is_not_absolute()
    {
        var options = ValidOptionsWithFilePaths();
        options.Downstream = new DownstreamTargetOptions { IngressBaseUrl = "not-a-url" };

        var result = _validator.Validate(null, options);

        Assert.False(result.Succeeded);
        Assert.Contains("Downstream.IngressBaseUrl must be a valid absolute URL.", result.Failures!);
    }

    [Fact]
    public void Validate_fails_when_downstream_service_url_is_not_absolute()
    {
        var options = ValidOptionsWithFilePaths();
        options.Downstream = new DownstreamTargetOptions { ServiceBaseUrl = "not-a-url" };

        var result = _validator.Validate(null, options);

        Assert.False(result.Succeeded);
        Assert.Contains("Downstream.ServiceBaseUrl must be a valid absolute URL.", result.Failures!);
    }

    [Fact]
    public void Validate_fails_when_timeout_is_zero()
    {
        var options = ValidOptionsWithFilePaths();
        options.Downstream = new DownstreamTargetOptions { IngressBaseUrl = "https://api.example.com", TimeoutSeconds = 0 };

        var result = _validator.Validate(null, options);

        Assert.False(result.Succeeded);
        Assert.Contains("Downstream.TimeoutSeconds must be greater than zero.", result.Failures!);
    }

    [Fact]
    public void Validate_fails_when_timeout_is_negative()
    {
        var options = ValidOptionsWithFilePaths();
        options.Downstream = new DownstreamTargetOptions { IngressBaseUrl = "https://api.example.com", TimeoutSeconds = -1 };

        var result = _validator.Validate(null, options);

        Assert.False(result.Succeeded);
        Assert.Contains("Downstream.TimeoutSeconds must be greater than zero.", result.Failures!);
    }

    [Fact]
    public void Validate_fails_when_override_has_empty_legacy_operation_id()
    {
        var options = ValidOptionsWithFilePaths();
        options.Overrides =
        [
            new OperationOverrideOptions { LegacyOperationId = "" }
        ];

        var result = _validator.Validate(null, options);

        Assert.False(result.Succeeded);
        Assert.Contains("Overrides[0].LegacyOperationId must not be empty.", result.Failures!);
    }

    [Fact]
    public void Validate_collects_all_failures_not_just_first()
    {
        var options = new SideStackOptions
        {
            ServiceStackDocument = new ApiDocumentSourceOptions(),
            TargetWebApiDocument = new ApiDocumentSourceOptions(),
            Downstream = new DownstreamTargetOptions()
        };

        var result = _validator.Validate(null, options);

        Assert.False(result.Succeeded);
        var failures = result.Failures!.ToList();
        Assert.Contains("ServiceStackDocument must define either FilePath or Url.", failures);
        Assert.Contains("TargetWebApiDocument must define either FilePath or Url.", failures);
        Assert.Contains("Downstream must define either IngressBaseUrl or ServiceBaseUrl.", failures);
        Assert.True(failures.Count >= 3);
    }

    [Fact]
    public void Validate_succeeds_for_valid_overrides()
    {
        var options = ValidOptionsWithFilePaths();
        options.Overrides =
        [
            new OperationOverrideOptions { LegacyOperationId = "SomeOperation", TargetOperationId = "Other_Operation" }
        ];

        var result = _validator.Validate(null, options);

        Assert.True(result.Succeeded);
    }

    private static SideStackOptions ValidOptionsWithFilePaths() => new()
    {
        ServiceStackDocument = new ApiDocumentSourceOptions { FilePath = "/legacy/swagger.json" },
        TargetWebApiDocument = new ApiDocumentSourceOptions { FilePath = "/target/openapi.json" },
        Downstream = new DownstreamTargetOptions { IngressBaseUrl = "https://api.example.com", TimeoutSeconds = 30 }
    };
}
