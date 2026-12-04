using System.Security.Cryptography;
using AITokenBar.Core.Updates;

try
{
    if (args is ["prepare", var version, var assets])
    {
        ReleaseFiles.Prepare(version, assets);
        return 0;
    }

    if (args is ["verify", var expected, var installed, var folder, var publicKey])
    {
        await ReleaseFiles.VerifyAsync(expected, installed, folder, publicKey);
        return 0;
    }

    if (args is ["generate", var keyFolder])
    {
        keyFolder = ReleaseFiles.PrivateKeyDirectory(keyFolder);
        using var password = ReadPassword("New passphrase (at least 16 characters): ");
        using var confirmation = ReadPassword("Repeat passphrase: ");
        if (!password.Value.SequenceEqual(confirmation.Value) || password.Value.Length < 16)
            throw new InvalidOperationException("Passphrases must match and contain at least 16 characters.");

        ReleaseFiles.Generate(keyFolder, password.Value);
        return 0;
    }

    if (args is ["self-test"])
    {
        await ReleaseFiles.TestInMemoryAsync();
        Console.WriteLine("PASS ephemeral encrypted key and signed manifest round trip");
        return 0;
    }

    if (args is ["sign", var candidate, var previous, var directory, var privateKey, var pin])
    {
        using var password = ReadPassword("Signing passphrase: ");
        await ReleaseFiles.SignAsync(candidate, previous, directory, privateKey, pin, password.Buffer);
        return 0;
    }

    Console.Error.WriteLine("""
        Usage:
          prepare <version> <asset-directory>
          generate <existing-private-directory-outside-version-control>
          sign <version> <installed-version> <asset-directory> <encrypted-key.p8> <public-key.spki>
          verify <version> <installed-version> <asset-directory> <public-key.spki>
          self-test
        """);
    return 2;
}
catch (InvalidOperationException error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException
    or CryptographicException)
{
    Console.Error.WriteLine("Release operation failed. Check the inputs, permissions and passphrase.");
    return 1;
}

static Password ReadPassword(string prompt)
{
    if (Console.IsInputRedirected || Console.IsOutputRedirected)
        throw new InvalidOperationException("An interactive local console is required.");

    Console.Write(prompt);
    var password = new Password();
    try
    {
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
                return password;
            if (key.Key == ConsoleKey.Backspace)
                password.Backspace();
            else if (!char.IsControl(key.KeyChar) && !password.TryAdd(key.KeyChar))
                throw new InvalidOperationException("Passphrase exceeds the input limit.");
        }
    }
    catch
    {
        password.Dispose();
        throw;
    }
    finally
    {
        Console.WriteLine();
    }
}

internal sealed class Password : IDisposable
{
    private readonly char[] data = new char[1024];
    private int length;

    internal ReadOnlySpan<char> Value => data.AsSpan(0, length);
    internal ReadOnlyMemory<char> Buffer => data.AsMemory(0, length);

    internal bool TryAdd(char character)
    {
        if (length == data.Length)
            return false;
        data[length++] = character;
        return true;
    }

    internal void Backspace()
    {
        if (length > 0)
            data[--length] = '\0';
    }

    public void Dispose() => Array.Clear(data);
}
