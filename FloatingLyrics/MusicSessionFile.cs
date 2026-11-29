using System.Security.Cryptography;
using System.Text;

namespace FloatingLyrics;

internal sealed class MusicSessionFile
{
    private readonly string path;
    private readonly byte[] purpose;
    private readonly string provider;
    private readonly Action<string> warn;

    public MusicSessionFile(string path, string provider, Action<string> warn)
    {
        this.path = path;
        this.provider = provider;
        this.warn = warn;
        purpose = Encoding.UTF8.GetBytes($"LHM music {provider} session v1");
    }

    public string? Read()
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 32_768)
                return null;
            byte[] bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), purpose, DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(bytes); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception error) when (IsStorageError(error))
        {
            warn($"Could not restore {provider} sign-in ({error.GetType().Name}).");
            return null;
        }
    }

    public bool Write(string session)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(session);
        try
        {
            byte[] encrypted = ProtectedData.Protect(bytes, purpose, DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string staging = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(staging, encrypted);
                File.Move(staging, path, overwrite: true);
            }
            finally { File.Delete(staging); }
            return true;
        }
        catch (Exception error) when (IsStorageError(error))
        {
            warn($"Could not save {provider} sign-in ({error.GetType().Name}).");
            return false;
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public bool Delete()
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception error) when (IsStorageError(error))
        {
            warn($"Could not clear {provider} sign-in ({error.GetType().Name}).");
            return false;
        }
    }

    private static bool IsStorageError(Exception error) =>
        error is IOException or UnauthorizedAccessException or CryptographicException;
}
