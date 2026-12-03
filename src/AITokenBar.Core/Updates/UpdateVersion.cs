using System.Text.RegularExpressions;

namespace AITokenBar.Core.Updates;

internal sealed class UpdateVersion
{
    private const int MaximumLength = 128;
    private static readonly Regex Syntax = new(
        @"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private readonly string[] _core;

    private UpdateVersion(string text, Match match)
    {
        Text = text;
        _core = [match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value];
        IsStable = !match.Groups[4].Success;
    }

    public string Text { get; }
    public bool IsStable { get; }
    public string PrecedenceKey => string.Join('.', _core);

    public static UpdateVersion? Parse(string? value)
    {
        if (value is null || value.Length > MaximumLength)
            return null;

        var match = Syntax.Match(value);
        if (!match.Success || match.Groups[4].Value.Split('.').Any(HasLeadingZero))
            return null;

        return new(value, match);
    }

    // The candidate is always stable. Installed versions can be prereleases.
    public int CompareStableCandidateTo(UpdateVersion other)
    {
        for (var i = 0; i < _core.Length; i++)
        {
            var first = _core[i];
            var second = other._core[i];
            var comparison = first.Length.CompareTo(second.Length);
            if (comparison == 0)
                comparison = string.CompareOrdinal(first, second);
            if (comparison != 0)
                return comparison;
        }

        return other.IsStable ? 0 : 1;
    }

    private static bool HasLeadingZero(string label) =>
        label.Length > 1 && label[0] == '0' && label.All(char.IsAsciiDigit);
}
