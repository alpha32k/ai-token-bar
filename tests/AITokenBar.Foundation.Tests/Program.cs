namespace AITokenBar.Foundation.Tests;

internal static class Program
{
    private static async Task<int> Main()
    {
        var cases = SettingsTests.Cases.Concat(FoundationViewModelTests.Cases)
            .Concat(ProviderTests.Cases).Concat(NotchInteractionTests.Cases)
            .Concat(DisplayTopologyTests.Cases).Concat(SingleInstanceTests.Cases)
            .Concat(NotchPresentationTests.Cases).Concat(PhaseTwoRegressionTests.Cases)
            .Concat(ProviderContractTests.Cases).Concat(StatuslinePipeTests.Cases)
            .Concat(StatuslineCallbackTests.Cases).Concat(StatuslineConnectionTests.Cases).Concat(CodexStdioTests.Cases)
            .Concat(UpdateTests.Cases).Concat(UpdateRecoveryTests.Cases).Concat(RuntimeTests.Cases).Concat(DiagnosticTests.Cases)
            .Concat(RuntimeWindowsTests.Cases).ToArray();
        var failures = 0;
        foreach (var (name, test) in cases)
        {
            try
            {
                await test();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception exception)
            {
                failures++;
                Console.Error.WriteLine($"FAIL {name}: {exception}");
            }
        }

        Console.WriteLine($"{cases.Length - failures}/{cases.Length} passed");
        return failures == 0 ? 0 : 1;
    }
}
