using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SideStack.Configuration;
using SideStack.Contracts;
using SideStack.Runtime;

namespace SideStack.Tests;

public sealed class CompatibilityDiagnosticsTests
{
    private static readonly string FixturesDirectory =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures"));

    [Fact]
    public void Diagnostics_report_is_not_started_before_initialization()
    {
        var startupState = new CompatibilityStartupState();

        var report = startupState.GetDiagnosticsReport();

        Assert.False(report.HasCompletedInitialization);
        Assert.False(report.IsReady);
        Assert.Null(report.InitializationError);
        Assert.Empty(report.Operations);
        Assert.Equal(0, report.Summary.TotalOperations);
    }

    [Fact]
    public async Task Diagnostics_report_includes_per_operation_details_after_successful_initialization()
    {
        var startupState = new CompatibilityStartupState();
        var bootstrapper = CreateBootstrapper(
            "serviceStack/swagger12/order-detail/orders.api.json",
            "targets/order-detail.openapi3.json");

        await bootstrapper.InitializeAsync(startupState, CancellationToken.None);

        var report = startupState.GetDiagnosticsReport();

        Assert.True(report.HasCompletedInitialization);
        Assert.True(report.IsReady);
        Assert.Null(report.InitializationError);
        Assert.NotEmpty(report.Operations);
        Assert.Equal(report.Summary.TotalOperations, report.Operations.Count);

        var operation = Assert.Single(report.Operations);
        Assert.Equal("GetOrderDetail", operation.LegacyOperationId);
        Assert.Equal("Orders_GetDetail", operation.TargetOperationId);
        Assert.Equal("GET", operation.Method);
        Assert.NotEmpty(operation.LegacyRoutes);
        Assert.NotNull(operation.TargetRoute);
        Assert.Equal(nameof(ApiCompatibilityOutcome.ObviousNearMatch), operation.Outcome);
    }

    [Fact]
    public async Task Diagnostics_summary_counts_match_per_operation_outcomes()
    {
        var startupState = new CompatibilityStartupState();
        var bootstrapper = CreateBootstrapper(
            "serviceStack/swagger12/order-detail/orders.api.json",
            "targets/order-detail.openapi3.json");

        await bootstrapper.InitializeAsync(startupState, CancellationToken.None);

        var report = startupState.GetDiagnosticsReport();

        var exactCount = report.Operations.Count(static op => op.Outcome == nameof(ApiCompatibilityOutcome.ExactMatch));
        var nearCount = report.Operations.Count(static op => op.Outcome == nameof(ApiCompatibilityOutcome.ObviousNearMatch));
        var hardCount = report.Operations.Count(static op => op.Outcome == nameof(ApiCompatibilityOutcome.HardIncompatibility));

        Assert.Equal(exactCount, report.Summary.ExactMatches);
        Assert.Equal(nearCount, report.Summary.NearMatches);
        Assert.Equal(hardCount, report.Summary.HardIncompatibilities);
        Assert.Equal(report.Operations.Count, report.Summary.TotalOperations);
    }

    [Fact]
    public async Task Diagnostics_report_exposes_issues_when_hard_incompatibilities_exist()
    {
        var startupState = new CompatibilityStartupState();
        var bootstrapper = CreateBootstrapper(
            "serviceStack/openapi20/inventory-detail/openapi.json",
            "targets/inventory-detail.openapi3.json");

        await bootstrapper.InitializeAsync(startupState, CancellationToken.None);

        var report = startupState.GetDiagnosticsReport();

        Assert.True(report.HasCompletedInitialization);
        Assert.False(report.IsReady);
        Assert.NotNull(report.InitializationError);
        Assert.Equal(1, report.Summary.HardIncompatibilities);

        var incompatibleOperation = report.Operations.Single(static op =>
            op.Outcome == nameof(ApiCompatibilityOutcome.HardIncompatibility));
        Assert.NotEmpty(incompatibleOperation.Issues);

        var blockingIssue = incompatibleOperation.Issues.First(static issue =>
            issue.Severity == ApiCompatibilityIssueSeverity.Blocking);
        Assert.NotEmpty(blockingIssue.Code);
        Assert.NotEmpty(blockingIssue.Message);
    }

    [Fact]
    public async Task Diagnostics_report_includes_warning_issues_for_near_match_operations()
    {
        var startupState = new CompatibilityStartupState();
        var bootstrapper = CreateBootstrapper(
            "serviceStack/swagger12/order-detail/orders.api.json",
            "targets/order-detail.openapi3.json");

        await bootstrapper.InitializeAsync(startupState, CancellationToken.None);

        var report = startupState.GetDiagnosticsReport();

        var nearMatchOperations = report.Operations
            .Where(static op => op.Outcome == nameof(ApiCompatibilityOutcome.ObviousNearMatch))
            .ToList();

        Assert.NotEmpty(nearMatchOperations);
        Assert.All(nearMatchOperations, op => Assert.NotEmpty(op.Issues));
        Assert.All(
            nearMatchOperations.SelectMany(static op => op.Issues),
            issue => Assert.Equal(ApiCompatibilityIssueSeverity.Warning, issue.Severity));
    }

    private static CompatibilityBootstrapper CreateBootstrapper(
        string legacyPath,
        string targetPath)
    {
        var options = Options.Create(new SideStackOptions
        {
            ServiceStackDocument = new ApiDocumentSourceOptions
            {
                FilePath = Path.Combine(FixturesDirectory, legacyPath.Replace('/', Path.DirectorySeparatorChar))
            },
            TargetWebApiDocument = new ApiDocumentSourceOptions
            {
                FilePath = Path.Combine(FixturesDirectory, targetPath.Replace('/', Path.DirectorySeparatorChar))
            }
        });

        return new CompatibilityBootstrapper(
            new ApiDocumentSourceReader(new StubHttpClientFactory()),
            options,
            NullLogger<CompatibilityBootstrapper>.Instance);
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
