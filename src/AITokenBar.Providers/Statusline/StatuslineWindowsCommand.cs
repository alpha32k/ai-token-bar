using AITokenBar.Core.Providers;

namespace AITokenBar.Providers.Statusline;

public enum StatuslineShell
{
    GitBash,
    PowerShell,
    CommandPrompt
}

public static class StatuslineWindowsCommand
{
    private const string BridgeName = "AITokenBar.StatuslineBridge.exe";

    // The caller must independently verify that the location and binary belong to the application installation.
    public static string? Create(ProviderId provider, StatuslineShell shell, string bridgePath, Guid channel)
    {
        if (channel == Guid.Empty || !IsSupportedPath(bridgePath))
            return null;

        var forwardSlashes = bridgePath.Replace('\\', '/');
        return (provider, shell) switch
        {
            (ProviderId.ClaudeCode, StatuslineShell.GitBash) => $"\"{forwardSlashes}\" claude {channel:N}",
            (ProviderId.ClaudeCode, StatuslineShell.PowerShell) => $"& '{forwardSlashes}' claude {channel:N}",
            (ProviderId.Antigravity, StatuslineShell.CommandPrompt) => $"\"{bridgePath}\" antigravity {channel:N}",
            _ => null
        };
    }

    private static bool IsSupportedPath(string path)
    {
        if (path is null || path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\')
            return false;

        var components = path[3..].Split('\\');
        return components[^1].Equals(BridgeName, StringComparison.OrdinalIgnoreCase) &&
            components.All(IsSafeComponent);
    }

    private static bool IsSafeComponent(string part) =>
        part.Length > 0 && part[0] != ' ' && part[^1] is not (' ' or '.') &&
        part.All(character => char.IsLetterOrDigit(character) || character is ' ' or '-' or '_' or '.');
}
