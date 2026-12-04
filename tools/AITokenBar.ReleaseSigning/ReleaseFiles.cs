using System.Security.Cryptography;
using AITokenBar.Core.Updates;

internal static class ReleaseFiles
{
    private const string PrivateName = "ai-token-bar-release.p8";
    private const string PublicName = "ai-token-bar-release.spki";
    private const int KeyBits = 3072;
    private static readonly PbeParameters Encryption = new(PbeEncryptionAlgorithm.Aes256Cbc,
        HashAlgorithmName.SHA256, 600_000);

    internal static string PrivateKeyDirectory(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!OperatingSystem.IsWindows() || fullPath.Length < 3 || !char.IsAsciiLetter(fullPath[0]) ||
            fullPath[1] != ':' || new DriveInfo(Path.GetPathRoot(fullPath)!).DriveType != DriveType.Fixed)
            throw new InvalidOperationException("Store the encrypted key on a private local fixed drive.");

        for (var current = new DirectoryInfo(fullPath); current is not null; current = current.Parent)
        {
            if (!current.Exists || current.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                Path.Exists(Path.Combine(current.FullName, ".git")))
                throw new InvalidOperationException("Use an existing private directory outside version control.");
        }

        return fullPath;
    }

    internal static void Generate(string directory, ReadOnlySpan<char> password)
    {
        var privatePath = Path.Combine(directory, PrivateName);
        var publicPath = Path.Combine(directory, PublicName);
        if (Path.Exists(privatePath) || Path.Exists(publicPath))
            throw new InvalidOperationException("A signing key file already exists in that directory.");

        using var key = RSA.Create(KeyBits);
        var encrypted = key.ExportEncryptedPkcs8PrivateKey(password, Encryption);
        try
        {
            WriteNew(privatePath, encrypted);
            WriteNew(publicPath, key.ExportSubjectPublicKeyInfo());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encrypted);
        }
    }

    internal static void Prepare(string version, string directory)
    {
        using var setup = OpenSetup(directory);
        var manifest = UpdateManifestVerifier.CreateUnsigned(version, setup.Length, SHA256.HashData(setup));
        WriteNew(Path.Combine(directory, "manifest.json"), manifest);
    }

    internal static async Task SignAsync(string version, string installed, string directory, string privateKey,
        string publicKey, ReadOnlyMemory<char> password)
    {
        var keyPath = Path.GetFullPath(privateKey);
        PrivateKeyDirectory(Path.GetDirectoryName(keyPath)!);
        var encrypted = ReadBounded(keyPath, 8192);
        var pin = ReadBounded(publicKey, 1024);
        var manifest = ReadBounded(Path.Combine(directory, "manifest.json"), 4096);
        using var key = RSA.Create();
        try
        {
            key.ImportEncryptedPkcs8PrivateKey(password.Span, encrypted, out var consumed);
            if (consumed != encrypted.Length || key.KeySize != KeyBits ||
                !CryptographicOperations.FixedTimeEquals(key.ExportSubjectPublicKeyInfo(), pin))
                throw new InvalidOperationException("The encrypted key and expected public key do not match.");

            var signature = key.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
            await VerifyAssetAsync(version, installed, directory, manifest, signature, pin);
            WriteNew(Path.Combine(directory, "manifest.sig"), signature);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encrypted);
        }
    }

    internal static Task VerifyAsync(string version, string installed, string directory, string publicKey) =>
        VerifyAssetAsync(version, installed, directory, ReadBounded(Path.Combine(directory, "manifest.json"), 4096),
            ReadBounded(Path.Combine(directory, "manifest.sig"), 384), ReadBounded(publicKey, 1024));

    internal static async Task TestInMemoryAsync()
    {
        using var original = RSA.Create(KeyBits);
        using var imported = RSA.Create();
        var password = new char[32];
        for (var index = 0; index < password.Length; index++)
            password[index] = (char)RandomNumberGenerator.GetInt32('!', '~' + 1);
        try
        {
            var encrypted = original.ExportEncryptedPkcs8PrivateKey(password, Encryption);
            try
            {
                imported.ImportEncryptedPkcs8PrivateKey(password, encrypted, out var consumed);
                if (consumed != encrypted.Length)
                    throw new InvalidOperationException("Encrypted key decoding failed.");

                var payload = "AI Token Bar signing fixture"u8.ToArray();
                var manifest = UpdateManifestVerifier.CreateUnsigned("2.0.0", payload.Length, SHA256.HashData(payload));
                var signature = imported.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
                var pin = original.ExportSubjectPublicKeyInfo();
                var verified = UpdateManifestVerifier.Verify(manifest, signature, pin, "2.0.0", "1.0.0");
                using var stream = new MemoryStream(payload);
                if (verified is null || !await verified.VerifySetupAsync(stream))
                    throw new InvalidOperationException("Ephemeral signature or asset verification failed.");

                signature[0] ^= 1;
                if (UpdateManifestVerifier.Verify(manifest, signature, pin, "2.0.0", "1.0.0") is not null)
                    throw new InvalidOperationException("A modified signature was accepted.");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(encrypted);
            }
        }
        finally
        {
            Array.Clear(password);
        }
    }

    private static async Task VerifyAssetAsync(string version, string installed, string directory,
        byte[] manifest, byte[] signature, byte[] pin)
    {
        var verified = UpdateManifestVerifier.Verify(manifest, signature, pin, version, installed);
        using var setup = OpenSetup(directory);
        if (verified is null || !await verified.VerifySetupAsync(setup))
            throw new InvalidOperationException("The signed manifest, requested version or Setup.exe failed verification.");
    }

    private static FileStream OpenSetup(string directory)
    {
        var file = OpenRegular(Path.Combine(directory, "Setup.exe"));
        if (file.Length is > 0 and <= 1024L * 1024 * 1024)
            return file;
        file.Dispose();
        throw new InvalidOperationException("Setup.exe has an invalid size.");
    }

    private static FileStream OpenRegular(string path)
    {
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new IOException("Regular file required.");
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    private static byte[] ReadBounded(string path, int maximum)
    {
        using var file = OpenRegular(path);
        if (file.Length is <= 0 || file.Length > maximum)
            throw new IOException("Invalid input size.");
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }

    private static void WriteNew(string path, ReadOnlySpan<byte> data)
    {
        var destination = Path.GetFullPath(path);
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".release-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                file.Write(data);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, destination);
        }
        finally
        {
            if (created)
                File.Delete(temporary);
        }
    }
}
