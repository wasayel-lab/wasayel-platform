using System.Text.RegularExpressions;
using Xunit;

namespace ACommerce.Platform.Tests;

public class ProductionHardeningTests
{
    private static string RepoRoot => ThemeZeroEquivalenceTests.RepoRoot;

    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([RepoRoot, .. parts]));

    private static string DockerCode(string dockerfile)
        => Regex.Replace(dockerfile, @"(?m)^[ \t]*#.*$", "");

    [Fact]
    public void Runtime_image_runs_as_non_root_with_writable_uploads()
    {
        var code = DockerCode(Read("Dockerfile"));
        var runtime = code[code.LastIndexOf("FROM ", StringComparison.Ordinal)..];

        Assert.Contains("WORKDIR /app", runtime, StringComparison.Ordinal);
        Assert.Contains("COPY --from=build /publish ./", runtime, StringComparison.Ordinal);
        Assert.Contains("RUN mkdir -p /app/wwwroot/uploads", runtime, StringComparison.Ordinal);
        Assert.Contains("chown -R app:app /app", runtime, StringComparison.Ordinal);
        Assert.Matches(new Regex(@"(?m)^USER\s+app\s*$"), runtime);
        Assert.DoesNotMatch(new Regex(@"(?m)^USER\s+(root|0)\b"), runtime);
        Assert.True(
            runtime.IndexOf("chown -R app:app /app", StringComparison.Ordinal)
                < runtime.IndexOf("USER app", StringComparison.Ordinal),
            "USER app must come after /app ownership is assigned.");
    }

    [Fact]
    public void Container_smoke_builds_boots_and_stops_the_production_image()
    {
        var wf = Read(".github", "workflows", "container-smoke.yml");

        Assert.Contains("pull_request:", wf, StringComparison.Ordinal);
        Assert.Contains("push:", wf, StringComparison.Ordinal);
        Assert.Contains("image: postgres:16.13", wf, StringComparison.Ordinal);
        Assert.Contains("docker build", wf, StringComparison.Ordinal);
        Assert.Contains("printf '%s\\n' \"$rev\" > .source-revision", wf, StringComparison.Ordinal);
        Assert.Contains("id -u", wf, StringComparison.Ordinal);
        Assert.Contains("/health/ready", wf, StringComparison.Ordinal);
        Assert.Contains("\\\"commit\\\":\\\"${GITHUB_SHA}\\\"", wf, StringComparison.Ordinal);
        Assert.Contains("'\"ready\":true'", wf, StringComparison.Ordinal);
        Assert.Contains("docker stop --time 30 wasayel-smoke", wf, StringComparison.Ordinal);
        Assert.Contains("'{{.State.ExitCode}}'", wf, StringComparison.Ordinal);
        Assert.Contains("Application is shutting down", wf, StringComparison.Ordinal);
    }

    [Fact]
    public void Secret_scan_uses_full_history_and_narrow_fixture_allowlist()
    {
        var wf = Read(".github", "workflows", "secret-scan.yml");
        var cfg = Read(".gitleaks.toml");

        Assert.Contains("fetch-depth: 0", wf, StringComparison.Ordinal);
        Assert.Contains("--config .gitleaks.toml", wf, StringComparison.Ordinal);
        Assert.Contains("--redact", wf, StringComparison.Ordinal);
        Assert.Contains("git . --config", wf, StringComparison.Ordinal);

        Assert.Contains("useDefault = true", cfg, StringComparison.Ordinal);
        Assert.Contains("regexTarget = \"secret\"", cfg, StringComparison.Ordinal);
        Assert.Contains("sk_test_5cD409HqwpoOIDjqOPJPd", cfg, StringComparison.Ordinal);
        Assert.Contains("AKIACHARACTERIZATION", cfg, StringComparison.Ordinal);
        Assert.DoesNotContain("tests/", cfg, StringComparison.Ordinal);
        Assert.DoesNotContain("useDefault = false", cfg, StringComparison.Ordinal);
    }

    [Fact]
    public void Android_compile_is_debug_unsigned_and_secret_free()
    {
        var wf = Read(".github", "workflows", "android-compile.yml");

        Assert.Contains("'android/**'", wf, StringComparison.Ordinal);
        Assert.Contains("java-version: '17'", wf, StringComparison.Ordinal);
        Assert.Contains(":app:assembleDebug", wf, StringComparison.Ordinal);
        Assert.Contains("WASAYEL_KEYSTORE_PATH: \"\"", wf, StringComparison.Ordinal);
        Assert.Contains("git ls-files android", wf, StringComparison.Ordinal);
        Assert.DoesNotContain("secrets.", wf, StringComparison.Ordinal);
        Assert.DoesNotContain("assembleRelease", wf, StringComparison.Ordinal);
        Assert.DoesNotContain("bundleRelease", wf, StringComparison.Ordinal);
    }
}
