using System.Text;

namespace AITokenBar.Core.Updates;

internal sealed record UpdateJournal(string Previous, string Candidate, UpdateTransactionStage Stage)
{
    public const int MaximumBytes = 320;
    private const string Header = "AITokenBar.UpdateJournal/1";

    public byte[] Encode()
    {
        if (!IsValid(Previous, Candidate, Stage))
            throw new IOException("Invalid update journal.");

        return Encoding.ASCII.GetBytes($"{Header}\n{Previous}\n{Candidate}\n{Stage}\n");
    }

    public static UpdateJournal Decode(byte[] contents)
    {
        var fields = Encoding.ASCII.GetString(contents).Split('\n');
        if (fields is not [Header, var previous, var candidate, var encodedStage, ""] ||
            !Enum.TryParse<UpdateTransactionStage>(encodedStage, out var stage) ||
            encodedStage != stage.ToString() || !IsValid(previous, candidate, stage))
            throw new IOException("Invalid update journal.");

        return new(previous, candidate, stage);
    }

    private static bool IsValid(string previous, string candidate, UpdateTransactionStage stage) =>
        Enum.IsDefined(stage) && UpdateVersion.Parse(previous) is { IsStable: true } oldVersion &&
        UpdateVersion.Parse(candidate) is { IsStable: true } newVersion &&
        newVersion.CompareStableCandidateTo(oldVersion) > 0;
}
