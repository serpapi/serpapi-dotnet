using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace SerpApi;

/// <summary>
/// Builds the <c>User-Agent</c> header that reports library usage to SerpApi:
/// <c>serpapi-dotnet/&lt;version&gt; &lt;runtime&gt;/&lt;runtime version&gt; (&lt;os&gt;; &lt;arch&gt;)</c>.
/// </summary>
internal static class SerpApiUserAgent
{
    // Most specific first: mobile and browser runtimes may also report LINUX or OSX.
    private static readonly OSPlatform[] KnownPlatforms =
    {
        OSPlatform.Create("ANDROID"),
        OSPlatform.Create("MACCATALYST"), // before IOS: Mac Catalyst also reports IOS
        OSPlatform.Create("IOS"),
        OSPlatform.Create("TVOS"),
        OSPlatform.Create("BROWSER"),
        OSPlatform.Create("FREEBSD"),
        OSPlatform.Windows,
        OSPlatform.Linux,
        OSPlatform.OSX,
    };

    /// <summary>The header value for the running process, computed once.</summary>
    internal static readonly string Value = Format(
        LibraryVersion(typeof(SerpApiUserAgent).Assembly),
        RuntimeInformation.FrameworkDescription,
        OperatingSystemName(),
        RuntimeInformation.OSArchitecture.ToString());

    /// <summary>
    /// Formats the header from its inputs, so every platform can be tested from any machine.
    /// </summary>
    /// <param name="libraryVersion">Package version, e.g. <c>1.1.0</c>.</param>
    /// <param name="frameworkDescription">A <see cref="RuntimeInformation.FrameworkDescription"/> value, e.g. <c>.NET 10.0.0</c>.</param>
    /// <param name="os">An <see cref="OSPlatform"/> name, e.g. <c>OSX</c>.</param>
    /// <param name="arch">An <see cref="Architecture"/> name, e.g. <c>Arm64</c>.</param>
    internal static string Format(string libraryVersion, string? frameworkDescription, string os, string arch)
        => $"serpapi-dotnet/{Token(libraryVersion)} {Runtime(frameworkDescription)} ({Token(os.ToLowerInvariant())}; {Token(arch.ToLowerInvariant())})";

    /// <summary>
    /// Maps a framework description to <c>name/version</c>: <c>.NET 10.0.0</c> → <c>dotnet/10.0.0</c>,
    /// <c>.NET Framework 4.8.9032.0</c> → <c>netframework/4.8.9032.0</c>, <c>Mono 6.12.0.182 (...)</c> → <c>mono/6.12.0.182</c>.
    /// </summary>
    internal static string Runtime(string? frameworkDescription)
    {
        var words = (frameworkDescription ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var versionAt = Array.FindIndex(words, word => char.IsDigit(word[0]));
        var name = string.Join(" ", words, 0, versionAt < 0 ? words.Length : versionAt);
        var version = versionAt < 0 ? "unknown" : Token(words[versionAt]);

        var runtime = name switch
        {
            "" or ".NET" or ".NET Core" => "dotnet",
            ".NET Framework" => "netframework",
            "Mono" => "mono",
            _ => Alphanumeric(name.ToLowerInvariant()),
        };
        return $"{runtime}/{version}";
    }

    /// <summary>
    /// The package version: the informational version without build metadata (<c>1.1.0+sha</c> → <c>1.1.0</c>),
    /// falling back to the three-part assembly version.
    /// </summary>
    internal static string LibraryVersion(Assembly assembly)
        => LibraryVersion(
            assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            assembly.GetName().Version);

    internal static string LibraryVersion(string? informationalVersion, Version? assemblyVersion)
    {
        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            var plus = informationalVersion!.IndexOf('+');
            return plus < 0 ? informationalVersion : informationalVersion.Substring(0, plus);
        }
        return assemblyVersion?.ToString(3) ?? "unknown";
    }

    private static string OperatingSystemName()
    {
        foreach (var platform in KnownPlatforms)
        {
            if (RuntimeInformation.IsOSPlatform(platform))
                return platform.ToString();
        }
        return "unknown";
    }

    // Keeps a header token free of spaces and of the separators "/", "(", ")" and ";".
    private static string Token(string value)
    {
        var token = new StringBuilder(value.Length);
        foreach (var c in value)
            token.Append(IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '+' ? c : '-');
        return token.Length == 0 ? "unknown" : token.ToString();
    }

    private static string Alphanumeric(string value)
    {
        var name = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (IsAsciiLetterOrDigit(c))
                name.Append(c);
        }
        return name.Length == 0 ? "dotnet" : name.ToString();
    }

    private static bool IsAsciiLetterOrDigit(char c)
        => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9';
}
