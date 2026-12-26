using System.Security.Cryptography;
using System.Text;

namespace Starward.Core.Hypergryph;

/// <summary>
/// 读取鹰角官方启动器写入本地游戏目录的 config.ini（支持 AES-256-CBC 加密与明文回退）。
/// </summary>
public static class HypergryphConfigHelper
{
    private static readonly byte[] AesKey =
    [
        0xC0, 0xF3, 0x0E, 0x1C, 0xE7, 0x63, 0xBB, 0xC2, 0x1C, 0xC3, 0x55, 0xA3, 0x43, 0x03, 0xAC, 0x50,
        0x39, 0x94, 0x44, 0xBF, 0xF6, 0x8C, 0x4A, 0x22, 0xAF, 0x39, 0x8C, 0x0A, 0x16, 0x6E, 0xE1, 0x43
    ];

    private static readonly byte[] AesIv =
    [
        0x33, 0x46, 0x78, 0x61, 0x19, 0x27, 0x50, 0x64, 0x95, 0x01, 0x93, 0x72, 0x64, 0x60, 0x84, 0x00
    ];

    public static async Task<Version?> GetLocalGameVersionAsync(string installPath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(installPath))
        {
            return null;
        }

        string configPath = Path.Join(installPath, "config.ini");
        if (!File.Exists(configPath))
        {
            return null;
        }

        byte[] rawBytes = await File.ReadAllBytesAsync(configPath, cancellationToken).ConfigureAwait(false);
        if (rawBytes.Length == 0)
        {
            return null;
        }

        string? content = TryDecryptToString(rawBytes);
        if (TryParseVersion(content, out Version? decryptedVersion))
        {
            return decryptedVersion;
        }

        string plainText = Encoding.UTF8.GetString(rawBytes);
        if (TryParseVersion(plainText, out Version? plainVersion))
        {
            return plainVersion;
        }

        return null;
    }

    private static string? TryDecryptToString(byte[] encryptedBytes)
    {
        try
        {
            using var aes = Aes.Create();
            aes.Key = AesKey;
            aes.IV = AesIv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            using var decryptor = aes.CreateDecryptor();
            byte[] decrypted = decryptor.TransformFinalBlock(encryptedBytes, 0, encryptedBytes.Length);
            return Encoding.UTF8.GetString(decrypted);
        }
        catch
        {
            return null;
        }
    }

    private static bool TryParseVersion(string? content, out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(content))
        {
            return false;
        }

        using var reader = new StringReader(content);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            int idx = line.IndexOf('=');
            if (idx <= 0)
            {
                continue;
            }
            string key = line[..idx].Trim();
            if (key.Equals("version", StringComparison.OrdinalIgnoreCase)
                || key.Equals("game_version", StringComparison.OrdinalIgnoreCase))
            {
                string value = line[(idx + 1)..].Trim();
                if (Version.TryParse(value, out Version? parsed))
                {
                    version = parsed;
                    return true;
                }
            }
        }
        return false;
    }
}
