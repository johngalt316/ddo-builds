using System.Text.RegularExpressions;
using VoK.Sdk.Ddo;

namespace DdoMeter;

internal static class GameVersion
{
    // Keep the client's zero-padded build components, omit channel suffixes.
    internal static string? Normalize(string? value)
    {
        if(string.IsNullOrWhiteSpace(value)) return null;
        var match=Regex.Match(value.Trim(),@"^(?:[vV])?([0-9]{1,6}(?:\.[0-9]{1,6}){2,3})(?=\s|$)");
        return match.Success ? match.Groups[1].Value : null;
    }

    internal static string? Read(IDdoGameDataProvider provider)
    {
        try {
            if(Normalize(provider.ClientVersion) is string version) return version;
        } catch { /* Some hosts initialize the client after the plugin. */ }
        try {
            return Normalize(provider.GameProcess?.MainModule?.FileVersionInfo.FileVersion);
        } catch { return null; }
    }
}