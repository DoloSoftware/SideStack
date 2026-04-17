using Microsoft.Extensions.Options;
using SideStack.Configuration;
using SideStack.Contracts;
using System.Diagnostics;

namespace SideStack.Runtime;

public sealed class CompatibilityBootstrapper(
    IApiDocumentSourceReader documentSourceReader,
    IOptions<SideStackOptions> options,
    ILogger<CompatibilityBootstrapper> logger)
{
    public async Task InitializeAsync(CompatibilityStartupState startupState, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(startupState);

        using var activity = SideStackTelemetry.ActivitySource.StartActivity("sidestack.initialize-compatibility", ActivityKind.Internal);

        try
        {
            ValidateOptions(options.Value);

            using var legacyDocument = await documentSourceReader.ReadAsync(options.Value.ServiceStackDocument, cancellationToken);
            using var targetDocument = await documentSourceReader.ReadAsync(options.Value.TargetWebApiDocument, cancellationToken);

            var legacy = ApiDocumentLoader.Load("service-stack", legacyDocument);
            var target = ApiDocumentLoader.Load("target-web-api", targetDocument);
            var cache = ApiCompatibilityAnalyzer.BuildMappingCache(legacy, target, BuildOverrideConfiguration(options.Value));
            activity?.SetTag("sidestack.compatibility.exact_matches", cache.Analysis.OperationResults.Values.Count(static result => result.Outcome == ApiCompatibilityOutcome.ExactMatch));
            activity?.SetTag("sidestack.compatibility.near_matches", cache.Analysis.OperationResults.Values.Count(static result => result.Outcome == ApiCompatibilityOutcome.ObviousNearMatch));
            activity?.SetTag("sidestack.compatibility.hard_incompatibilities", cache.Analysis.OperationResults.Values.Count(static result => result.Outcome == ApiCompatibilityOutcome.HardIncompatibility));

            if (!cache.IsReady)
            {
                logger.LogWarning(
                    "SideStack startup compatibility analysis found hard incompatibilities. Exact={ExactMatches} Near={NearMatches} Hard={HardIncompatibilities}",
                    cache.Analysis.OperationResults.Values.Count(static result => result.Outcome == ApiCompatibilityOutcome.ExactMatch),
                    cache.Analysis.OperationResults.Values.Count(static result => result.Outcome == ApiCompatibilityOutcome.ObviousNearMatch),
                    cache.Analysis.OperationResults.Values.Count(static result => result.Outcome == ApiCompatibilityOutcome.HardIncompatibility));

                SideStackTelemetry.InitializationFailureCounter.Add(1);
                activity?.SetStatus(ActivityStatusCode.Error, "Compatibility mapping could not be built safely.");
                startupState.MarkFailure("Compatibility mapping could not be built safely.", cache.Analysis);
                return;
            }

            logger.LogInformation(
                "SideStack compatibility mapping cache initialized. Exact={ExactMatches} Near={NearMatches} Hard={HardIncompatibilities}",
                cache.Analysis.OperationResults.Values.Count(static result => result.Outcome == ApiCompatibilityOutcome.ExactMatch),
                cache.Analysis.OperationResults.Values.Count(static result => result.Outcome == ApiCompatibilityOutcome.ObviousNearMatch),
                cache.Analysis.OperationResults.Values.Count(static result => result.Outcome == ApiCompatibilityOutcome.HardIncompatibility));

            startupState.MarkReady(cache);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "SideStack failed to initialize its compatibility mapping cache.");
            SideStackTelemetry.InitializationFailureCounter.Add(1);
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            startupState.MarkFailure(exception.Message);
        }
    }

    private static void ValidateOptions(SideStackOptions options)
    {
        ValidateDocumentSource(options.ServiceStackDocument, "ServiceStackDocument");
        ValidateDocumentSource(options.TargetWebApiDocument, "TargetWebApiDocument");
    }

    private static void ValidateDocumentSource(ApiDocumentSourceOptions source, string name)
    {
        if (string.IsNullOrWhiteSpace(source.FilePath) && string.IsNullOrWhiteSpace(source.Url))
        {
            throw new InvalidOperationException($"{name} must define either FilePath or Url.");
        }
    }

    private static ApiOverrideConfiguration BuildOverrideConfiguration(SideStackOptions options)
    {
        var operations = options.Overrides
            .Where(static item => !string.IsNullOrWhiteSpace(item.LegacyOperationId))
            .ToDictionary(
                static item => item.LegacyOperationId,
                static item => new ApiOperationOverride(
                    item.LegacyOperationId,
                    item.TargetOperationId,
                    new Dictionary<string, string>(item.RequestParameterMappings, StringComparer.Ordinal),
                    new Dictionary<string, string>(item.RequestBodyPropertyMappings, StringComparer.Ordinal),
                    new Dictionary<string, string>(item.ResponseBodyPropertyMappings, StringComparer.Ordinal)),
                StringComparer.Ordinal);

        return operations.Count == 0
            ? ApiOverrideConfiguration.Empty
            : new ApiOverrideConfiguration(operations);
    }
}
