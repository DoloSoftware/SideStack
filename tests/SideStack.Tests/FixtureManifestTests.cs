using System.Text.Json;

namespace SideStack.Tests;

public sealed class FixtureManifestTests
{
    private static readonly string FixturesDirectory =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures"));

    [Fact]
    public void Fixture_manifest_covers_every_required_pattern()
    {
        var manifest = LoadJson("fixture-manifest.json");
        var requiredCoverage = manifest.RootElement
            .GetProperty("requiredCoverage")
            .EnumerateArray()
            .Select(static item => item.GetString())
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        var coveredPatterns = manifest.RootElement
            .GetProperty("scenarios")
            .EnumerateArray()
            .SelectMany(static scenario => scenario.GetProperty("covers").EnumerateArray())
            .Select(static item => item.GetString())
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        var missing = requiredCoverage.Except(coveredPatterns).OrderBy(static item => item).ToArray();

        Assert.True(
            missing.Length == 0,
            $"Fixture coverage is incomplete. Missing patterns: {string.Join(", ", missing)}");
    }

    [Fact]
    public void Referenced_fixture_files_exist_and_are_valid_json()
    {
        var manifest = LoadJson("fixture-manifest.json");

        foreach (var scenario in manifest.RootElement.GetProperty("scenarios").EnumerateArray())
        {
            foreach (var fileProperty in scenario.GetProperty("files").EnumerateObject())
            {
                var relativePath = fileProperty.Value.GetString();
                Assert.False(string.IsNullOrWhiteSpace(relativePath));

                using var document = LoadJson(relativePath!);
                var root = document.RootElement;

                if (relativePath!.Contains("serviceStack/swagger12", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.Equal("1.2", root.GetProperty("swaggerVersion").GetString());
                }

                if (relativePath.Contains("serviceStack/openapi20", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.Equal("2.0", root.GetProperty("swagger").GetString());
                }

                if (relativePath.Contains("targets", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.StartsWith("3.", root.GetProperty("openapi").GetString(), StringComparison.Ordinal);
                }

                if (relativePath.Contains("overrides", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.True(root.TryGetProperty("operations", out _));
                }
            }
        }
    }

    [Fact]
    public void Scenario_expectations_match_manifest_outcomes()
    {
        var manifest = LoadJson("fixture-manifest.json");

        foreach (var scenario in manifest.RootElement.GetProperty("scenarios").EnumerateArray())
        {
            var expectedOutcome = scenario.GetProperty("expectedCompatibilityOutcome").GetString();
            var expectationsPath = scenario.GetProperty("files").GetProperty("expectations").GetString();

            using var expectations = LoadJson(expectationsPath!);
            var actualOutcome = expectations.RootElement
                .GetProperty("compatibility")
                .GetProperty("outcome")
                .GetString();

            Assert.Equal(expectedOutcome, actualOutcome);
        }
    }

    private static JsonDocument LoadJson(string relativePath)
    {
        var normalizedRelativePath = relativePath.Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.Combine(FixturesDirectory, normalizedRelativePath);
        var content = File.ReadAllText(fullPath);
        return JsonDocument.Parse(content);
    }
}
