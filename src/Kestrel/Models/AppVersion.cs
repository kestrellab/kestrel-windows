using System.Reflection;

namespace Kestrel.Models;

/// This copy's version: the release number (Kestrel.csproj's Version), the CI build number that goes up with every
/// build, and the source commit. "0.3.0 (build 412)"; a build made on a PC without CI says "local build".
public static class AppVersion
{
    private static readonly Assembly App = typeof(AppVersion).Assembly;

    /// "0.3.0".
    public static string Number => App.GetName().Version?.ToString(3) ?? "0.0.0";

    /// The CI run number, or null for a local build.
    /// A test script can pretend to be an older build (KESTREL_TEST_BUILD) to try updating; only with a test script.
    public static string? Build => Environment.GetEnvironmentVariable("KESTREL_TEST_SCRIPT") != null && Environment.GetEnvironmentVariable("KESTREL_TEST_BUILD") is { Length: > 0 } test
        ? test : Metadata("KestrelBuild");

    /// The commit it was built from (short), or null.
    public static string? Commit => Metadata("KestrelCommit") is string c ? c[..Math.Min(7, c.Length)] : null;

    /// "0.3.0 (build 412)".
    public static string Display => Build != null ? $"{Number} (build {Build})" : $"{Number} (local build)";

    /// "0.3.0 (build 412, 1a2b3c4)", for the About page and logs.
    public static string Full => Build != null && Commit != null ? $"{Number} (build {Build}, {Commit})" : Display;

    /// The SteamGridDB API key the release was built with (null in builds without it).
    public static string? SteamGridDBKey => Metadata("SteamGridDBKey");

    public static string? Metadata(string key) =>
        App.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value is { Length: > 0 } value ? value : null;
}
