using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Ai;
using WoollyDesk.Infrastructure.Storage;

namespace WoollyDesk.Infrastructure.Ai;

/// <summary>
/// 使用 Windows DPAPI（CurrentUser）加密保存 API Key。
/// 密钥文件只存在于当前用户配置目录，明文不落盘、不写日志。
/// </summary>
public sealed class DpapiCredentialStore : ICredentialStore
{
    private readonly string _directory;
    private readonly ILogger<DpapiCredentialStore> _logger;
    private readonly object _gate = new();

    public DpapiCredentialStore(AppPaths paths, ILogger<DpapiCredentialStore> logger)
    {
        _directory = Path.Combine(paths.Root, "Secrets");
        _logger = logger;
    }

    public bool HasSecret(string key)
    {
        if (!IsValidKey(key))
        {
            return false;
        }

        return File.Exists(PathFor(key));
    }

    public string? GetSecret(string key)
    {
        if (!IsValidKey(key))
        {
            return null;
        }

        var path = PathFor(key);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            lock (_gate)
            {
                var encrypted = File.ReadAllBytes(path);
                var plain = ProtectedData.Unprotect(encrypted, optionalEntropy: null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plain);
            }
        }
        catch (Exception ex) when (ex is IOException or CryptographicException or UnauthorizedAccessException)
        {
            _logger.LogWarning("读取 AI 凭据失败：{Key}", key);
            return null;
        }
    }

    public void SetSecret(string key, string? secret)
    {
        if (!IsValidKey(key))
        {
            throw new ArgumentException("凭据键格式非法。", nameof(key));
        }

        var path = PathFor(key);

        try
        {
            lock (_gate)
            {
                if (string.IsNullOrEmpty(secret))
                {
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }

                    return;
                }

                Directory.CreateDirectory(_directory);

                var encrypted = ProtectedData.Protect(
                    Encoding.UTF8.GetBytes(secret),
                    optionalEntropy: null,
                    DataProtectionScope.CurrentUser);

                var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(temp, encrypted);

                try
                {
                    File.Move(temp, path, overwrite: true);
                }
                finally
                {
                    if (File.Exists(temp))
                    {
                        File.Delete(temp);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or CryptographicException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "保存 AI 凭据失败：{Key}", key);
            throw;
        }
    }

    private string PathFor(string key) => Path.Combine(_directory, key.ToLowerInvariant() + ".bin");

    private static bool IsValidKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 32)
        {
            return false;
        }

        foreach (var ch in key)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch != '-' && ch != '_')
            {
                return false;
            }
        }

        return true;
    }
}