using System.IO.Pipes;
using System.Reflection;
using System.Text;

if (args is not ["--update-health", var pipe] ||
    !pipe.StartsWith("AITokenBar.UpdateHealth.", StringComparison.Ordinal) ||
    !Guid.TryParseExact(pipe.AsSpan("AITokenBar.UpdateHealth.".Length), "N", out _))
    return 64;

var version = Assembly.GetExecutingAssembly().GetName().Version!;
if (version.Major == 3)
    return 17;
if (version.Major == 4)
    await Task.Delay(Timeout.InfiniteTimeSpan);

using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
using var channel = new NamedPipeClientStream(".", pipe, PipeDirection.Out, PipeOptions.Asynchronous);
await channel.ConnectAsync(deadline.Token);
await channel.WriteAsync(Encoding.ASCII.GetBytes(version.ToString(3) + "\n"), deadline.Token);
await channel.FlushAsync(deadline.Token);
return 0;
