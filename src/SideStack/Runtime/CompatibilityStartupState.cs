using SideStack.Contracts;

namespace SideStack.Runtime;

public sealed class CompatibilityStartupState
{
    private readonly object sync = new();
    private ApiMappingCache? cache;
    private CompatibilityStartupSummary summary = CompatibilityStartupSummary.NotStarted;

    public bool HasCompletedInitialization
    {
        get
        {
            lock (sync)
            {
                return summary.HasCompletedInitialization;
            }
        }
    }

    public bool IsReady
    {
        get
        {
            lock (sync)
            {
                return summary.IsReady;
            }
        }
    }

    public ApiMappingCache? Cache
    {
        get
        {
            lock (sync)
            {
                return cache;
            }
        }
    }

    public CompatibilityStartupSummary GetSummary()
    {
        lock (sync)
        {
            return summary;
        }
    }

    public CompatibilityDiagnosticsReport GetDiagnosticsReport()
    {
        lock (sync)
        {
            if (!summary.HasCompletedInitialization)
            {
                return CompatibilityDiagnosticsReport.NotStarted;
            }

            var analysis = cache?.Analysis;
            if (analysis is null)
            {
                return new CompatibilityDiagnosticsReport(
                    IsReady: false,
                    HasCompletedInitialization: true,
                    InitializationError: summary.InitializationError,
                    Summary: new CompatibilityDiagnosticsSummary(0, 0, 0, 0),
                    Operations: []);
            }

            return CompatibilityDiagnosticsReport.FromAnalysis(analysis, summary.IsReady, summary.InitializationError);
        }
    }

    public void MarkReady(ApiMappingCache mappingCache)
    {
        ArgumentNullException.ThrowIfNull(mappingCache);

        lock (sync)
        {
            cache = mappingCache;
            summary = CompatibilityStartupSummary.FromAnalysis(mappingCache.Analysis, initializationError: null);
        }
    }

    public void MarkFailure(string message, ApiCompatibilityAnalysis? analysis = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        lock (sync)
        {
            cache = analysis is null ? null : new ApiMappingCache(
                analysis,
                new Dictionary<string, ApiMappedOperation>(StringComparer.Ordinal),
                new Dictionary<string, ApiMappedOperation>(StringComparer.Ordinal));
            summary = CompatibilityStartupSummary.FromAnalysis(analysis, initializationError: message);
        }
    }
}

public sealed record CompatibilityStartupSummary(
    bool HasCompletedInitialization,
    bool IsReady,
    int ExactMatches,
    int ObviousNearMatches,
    int HardIncompatibilities,
    string? InitializationError)
{
    public static readonly CompatibilityStartupSummary NotStarted =
        new(false, false, 0, 0, 0, null);

    public static CompatibilityStartupSummary FromAnalysis(ApiCompatibilityAnalysis? analysis, string? initializationError)
    {
        var exactMatches = analysis?.OperationResults.Values.Count(static result => result.Outcome == ApiCompatibilityOutcome.ExactMatch) ?? 0;
        var nearMatches = analysis?.OperationResults.Values.Count(static result => result.Outcome == ApiCompatibilityOutcome.ObviousNearMatch) ?? 0;
        var hardIncompatibilities = analysis?.OperationResults.Values.Count(static result => result.Outcome == ApiCompatibilityOutcome.HardIncompatibility) ?? 0;
        var isReady = string.IsNullOrWhiteSpace(initializationError) && (analysis?.IsReady ?? false);

        return new CompatibilityStartupSummary(
            HasCompletedInitialization: true,
            IsReady: isReady,
            ExactMatches: exactMatches,
            ObviousNearMatches: nearMatches,
            HardIncompatibilities: hardIncompatibilities,
            InitializationError: initializationError);
    }
}
