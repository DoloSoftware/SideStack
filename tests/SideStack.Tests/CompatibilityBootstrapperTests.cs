using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SideStack.Configuration;
using SideStack.Runtime;

namespace SideStack.Tests;

public sealed class CompatibilityBootstrapperTests
{
    private static readonly string FixturesDirectory =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures"));

    [Fact]
    public async Task Bootstrapper_marks_state_ready_for_compatible_fixture_pairs()
    {
        var startupState = new CompatibilityStartupState();
        var bootstrapper = CreateBootstrapper(
            "serviceStack/swagger12/order-detail/orders.api.json",
            "targets/order-detail.openapi3.json");

        await bootstrapper.InitializeAsync(startupState, CancellationToken.None);

        var summary = startupState.GetSummary();
        Assert.True(summary.HasCompletedInitialization);
        Assert.True(summary.IsReady);
        Assert.Equal(0, summary.HardIncompatibilities);
        Assert.NotNull(startupState.Cache);
        Assert.Equal("Orders_GetDetail", startupState.Cache!.OperationsByLegacyOperationId["GetOrderDetail"].TargetOperationId);
    }

    [Fact]
    public async Task Bootstrapper_marks_state_not_ready_for_hard_incompatibilities()
    {
        var startupState = new CompatibilityStartupState();
        var bootstrapper = CreateBootstrapper(
            "serviceStack/openapi20/inventory-detail/openapi.json",
            "targets/inventory-detail.openapi3.json");

        await bootstrapper.InitializeAsync(startupState, CancellationToken.None);

        var summary = startupState.GetSummary();
        Assert.True(summary.HasCompletedInitialization);
        Assert.False(summary.IsReady);
        Assert.Equal(1, summary.HardIncompatibilities);
        Assert.Equal("Compatibility mapping could not be built safely.", summary.InitializationError);
    }

    [Fact]
    public async Task Bootstrapper_uses_explicit_overrides_for_edge_case_operations()
    {
        var startupState = new CompatibilityStartupState();
        var bootstrapper = CreateBootstrapper(
            "serviceStack/openapi20/report-sync/openapi.json",
            "targets/report-sync.openapi3.json",
            overrides:
            [
                new OperationOverrideOptions
                {
                    LegacyOperationId = "SyncReport",
                    TargetOperationId = "Reports_Sync",
                    RequestParameterMappings = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["include_archived"] = "historyMode"
                    },
                    RequestBodyPropertyMappings = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["payload_name"] = "displayLabel"
                    },
                    ResponseBodyPropertyMappings = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["order_total"] = "grandTotal"
                    }
                }
            ]);

        await bootstrapper.InitializeAsync(startupState, CancellationToken.None);

        Assert.True(startupState.IsReady);
        Assert.NotNull(startupState.Cache);
        Assert.Equal("Reports_Sync", startupState.Cache!.OperationsByLegacyOperationId["SyncReport"].TargetOperationId);
    }

    private static CompatibilityBootstrapper CreateBootstrapper(
        string legacyPath,
        string targetPath,
        IReadOnlyList<OperationOverrideOptions>? overrides = null)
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
            },
            Overrides = overrides?.ToList() ?? []
        });

        return new CompatibilityBootstrapper(
            new ApiDocumentSourceReader(new StubHttpClientFactory()),
            options,
            NullLogger<CompatibilityBootstrapper>.Instance);
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            return new HttpClient();
        }
    }
}
