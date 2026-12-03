using AITokenBar.Core.Providers;
using AITokenBar.Providers.Statusline;

if (args.Length != 2 || !Guid.TryParseExact(args[1], "N", out var channel) || channel == Guid.Empty)
    return;

ProviderId? provider = args[0] switch
{
    "claude" => ProviderId.ClaudeCode,
    "antigravity" => ProviderId.Antigravity,
    _ => null
};
if (provider is { } passiveProvider)
{
    // Some Windows stdin reads cannot be cancelled after they reach the console driver.
    var forward = Task.Run(async () =>
    {
        using var input = Console.OpenStandardInput();
        await StatuslineCallback.ForwardAsync(passiveProvider, channel, input, TimeProvider.System, CancellationToken.None);
    });
    try
    {
        await forward.WaitAsync(TimeSpan.FromSeconds(2));
    }
    catch (TimeoutException)
    {
    }
}
