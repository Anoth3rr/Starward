using System.Buffers.Binary;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Starward.Core.Gacha.SilverPalace;

/// <summary>
/// 白银之城（国服）HeSDK 本地只读登录态解析与 passport/authorize 短效 ticket 换取客户端。
/// </summary>
public partial class SilverPalaceAuthClient
{
    private const string SdkBaseUrl = "https://loginapi.leyuansu.com/v3/";
    private const string SdkDcAppId = "silver_pccn_prod";
    private const string SdkServerPubBase64 =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEkd8yy112w3su3dipez5r14KmsZ1U7Yz4lWB6KOwQgbSg5i2/c6c1qwPaVvNngZq5TNw6itYAlIn7U5MrLcT5GQ==";

    private readonly HttpClient _httpClient;

    public SilverPalaceAuthClient(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient();
    }

    #region Game Root & Local HeSDK Session Discovery

    /// <summary>
    /// 自动定位国服游戏根路径（包含 Content/Paks 与 Saved 的 SilverPalace 目录）。
    /// </summary>
    public static string? FindGameRoot(string? configuredInstallPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredInstallPath))
        {
            string? normalized = NormalizeGameRoot(configuredInstallPath);
            if (!string.IsNullOrWhiteSpace(normalized))
            {
                return normalized;
            }
        }

        // 1. 启动器绑定配置：%APPDATA%\SilverPalaceLauncherCN\game_install_binding.conf.dat
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
        {
            string bindFile = Path.Combine(appData, "SilverPalaceLauncherCN", "game_install_binding.conf.dat");
            if (File.Exists(bindFile))
            {
                try
                {
                    string raw = ReadAllTextShared(bindFile);
                    foreach (Match match in QuotedPathRegex().Matches(raw))
                    {
                        string candidate = match.Groups[1].Value.Replace("\\\\", "\\").Replace('/', '\\');
                        string? normalized = NormalizeGameRoot(candidate);
                        if (!string.IsNullOrWhiteSpace(normalized))
                        {
                            return normalized;
                        }
                    }
                }
                catch { }
            }
        }

        // 2. 常见安装路径扫描
        foreach (string drive in new[] { "C:", "D:", "E:", "F:", "G:" })
        {
            foreach (string rel in new[]
            {
                @"SilverPalaceGames\Silver Palace\SilverPalace",
                @"Game\SilverPalaceGames\Silver Palace\SilverPalace",
                @"SilverPalaceLauncherCN\Silver Palace\SilverPalace",
                @"Game\SilverPalaceLauncherCN\Silver Palace\SilverPalace",
                @"downloads\SilverPalaceLauncherCN\Silver Palace\SilverPalace",
            })
            {
                string candidate = Path.Combine(drive + "\\", rel);
                if (LooksLikeGameRoot(candidate))
                {
                    return candidate;
                }
            }
        }

        // 3. 卸载注册表扫描
        if (OperatingSystem.IsWindows())
        {
            foreach (string? loc in EnumerateUninstallInstallLocations())
            {
                string? normalized = NormalizeGameRoot(loc);
                if (!string.IsNullOrWhiteSpace(normalized))
                {
                    return normalized;
                }
            }
        }

        return null;
    }

    private static bool LooksLikeGameRoot(string path)
    {
        return Directory.Exists(Path.Combine(path, "Content", "Paks"))
            && Directory.Exists(Path.Combine(path, "Saved"));
    }

    private static string? NormalizeGameRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }
        try
        {
            string full = Path.GetFullPath(path.Trim().Trim('"'));
            if (File.Exists(full))
            {
                full = Path.GetDirectoryName(full) ?? full;
            }
            string[] candidates =
            [
                full,
                Path.Combine(full, "SilverPalace"),
                Path.Combine(full, "Silver Palace", "SilverPalace"),
                Path.Combine(full, "SilverPalaceGames", "Silver Palace", "SilverPalace"),
            ];
            foreach (string cand in candidates)
            {
                if (LooksLikeGameRoot(cand))
                {
                    return cand;
                }
            }
            string? cur = full;
            for (int i = 0; i < 3 && !string.IsNullOrWhiteSpace(cur); i++)
            {
                cur = Path.GetDirectoryName(cur);
                if (!string.IsNullOrWhiteSpace(cur) && LooksLikeGameRoot(cur))
                {
                    return cur;
                }
            }
        }
        catch { }
        return null;
    }

    private static string? FindHeSdkDataDir(string? gameRoot)
    {
        if (string.IsNullOrWhiteSpace(gameRoot))
        {
            return null;
        }
        foreach (string rel in new[] { Path.Combine("Saved", "HeSDK", "Data"), Path.Combine("Saved", "HeSDKGlobal", "Data") })
        {
            string dir = Path.Combine(gameRoot, rel);
            if (File.Exists(Path.Combine(dir, "HeSDK")) && File.Exists(Path.Combine(dir, "HeSDK.crc")))
            {
                return dir;
            }
        }
        return null;
    }

    /// <summary>
    /// 只读加载本地 HeSDK 登录会话与启动器 DeviceUDID。
    /// </summary>
    public static SilverPalaceLocalSession LoadLocalSession(string? configuredInstallPath = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("仅支持在 Windows 环境下读取白银之城本地登录会话。");
        }

        string? gameRoot = FindGameRoot(configuredInstallPath);
        string? dataDir = FindHeSdkDataDir(gameRoot);
        if (string.IsNullOrWhiteSpace(dataDir))
        {
            throw new FileNotFoundException("未找到《白银之城》本地登录数据（Saved\\HeSDK\\Data）。请先启动游戏并登录一次，或检查 Starward 中的游戏安装路径。");
        }

        var items = ReadHeKv(dataDir);
        if (!items.TryGetValue("HeSDKAccount.HeSDKUserInfo_onekey", out byte[]? oneKeyRaw))
        {
            throw new SilverPalaceApiException(-1, "本地未检测到 HeSDK 登录会话，请先启动《白银之城》并登录一次。");
        }

        using var userDoc = DecryptOneKeyJson(dataDir, oneKeyRaw);
        var root = userDoc.RootElement;
        string channelToken = GetJsonString(root, "ChannelToken");
        string heiToken = GetJsonString(root, "HeiToken");
        if (string.IsNullOrWhiteSpace(channelToken) || string.IsNullOrWhiteSpace(heiToken))
        {
            throw new SilverPalaceApiException(-1, "本地登录会话缺少有效令牌，请重新启动游戏登录后再试。");
        }

        string? udid = GetDeviceUdid();
        if (string.IsNullOrWhiteSpace(udid))
        {
            throw new SilverPalaceApiException(-1, "未在注册表中找到启动器 DeviceUDID（Software\\Happyelements\\SilverPalaceLauncherCN）。请先通过官方启动器启动一次游戏。");
        }

        string serverId = KvString(items.GetValueOrDefault("HeSDKUserInfo.HeSDKGameServerId"));
        if (string.IsNullOrWhiteSpace(serverId))
        {
            serverId = GetJsonString(root, "ServerId");
        }
        string roleId = KvString(items.GetValueOrDefault("HeSDKUserInfo.HeSDKGameRoleId"));
        string userId = KvString(items.GetValueOrDefault("HeSDKUserInfo.HeSDKGameUserId"));
        if (string.IsNullOrWhiteSpace(userId))
        {
            userId = GetJsonString(root, "SdkUid");
        }
        if (string.IsNullOrWhiteSpace(serverId) || string.IsNullOrWhiteSpace(roleId) || string.IsNullOrWhiteSpace(userId))
        {
            throw new SilverPalaceApiException(-1, "本地登录数据中缺少角色或区服信息，请进入游戏主界面后再试。");
        }

        string channelName = GetJsonString(root, "ChannelName");
        if (string.IsNullOrWhiteSpace(channelName))
        {
            channelName = "mobile";
        }
        string gameVersion = KvString(items.GetValueOrDefault("HeSDKMetaInfo.LastVersion"));
        if (string.IsNullOrWhiteSpace(gameVersion))
        {
            gameVersion = "1.0.0.0";
        }
        string hotfixVersion = KvString(items.GetValueOrDefault("HeSDKMetaInfo.LastGameHotfixVersion"));
        string nickname = GetJsonString(root, "Nickname");

        return new SilverPalaceLocalSession
        {
            ServerId = serverId,
            RoleId = roleId,
            UserId = userId,
            ChannelName = channelName,
            ChannelToken = channelToken,
            HeiToken = heiToken,
            DeviceUdid = udid,
            GameVersion = gameVersion,
            HotfixVersion = hotfixVersion,
            Nickname = nickname,
        };
    }

    /// <summary>
    /// 调用官方国服 HeSDK passport/authorize（ECDH P-256 + SHA-256 + AES-256-GCM）换取一次性 ticket。
    /// </summary>
    public async Task<string> AuthorizeTicketAsync(SilverPalaceLocalSession session, CancellationToken cancellationToken = default)
    {
        using var serverEcdh = ECDiffieHellman.Create();
        serverEcdh.ImportSubjectPublicKeyInfo(Convert.FromBase64String(SdkServerPubBase64), out _);

        using var clientEcdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        byte[] symKey = clientEcdh.DeriveKeyFromHash(serverEcdh.PublicKey, HashAlgorithmName.SHA256);
        string clientPubB64 = Convert.ToBase64String(clientEcdh.ExportSubjectPublicKeyInfo());

        var payloadObj = new SilverPalaceAuthorizeRequest
        {
            ChannelToken = session.ChannelToken,
            HeiToken = session.HeiToken,
            Udid = session.DeviceUdid,
            ChannelName = string.IsNullOrWhiteSpace(session.ChannelName) ? "email" : session.ChannelName,
        };
        byte[] plainBytes = JsonSerializer.SerializeToUtf8Bytes(payloadObj, SilverPalaceJsonContext.Default.SilverPalaceAuthorizeRequest);
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] cipherBytes = new byte[plainBytes.Length];
        byte[] tag = new byte[16];
        using (var aesGcm = new AesGcm(symKey, 16))
        {
            aesGcm.Encrypt(nonce, plainBytes, cipherBytes, tag);
        }

        byte[] combined = new byte[nonce.Length + cipherBytes.Length + tag.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, nonce.Length);
        Buffer.BlockCopy(cipherBytes, 0, combined, nonce.Length, cipherBytes.Length);
        Buffer.BlockCopy(tag, 0, combined, nonce.Length + cipherBytes.Length, tag.Length);

        using var request = new HttpRequestMessage(HttpMethod.Post, SdkBaseUrl + "api/v3/passport/authorize");
        request.Content = new StringContent(Convert.ToBase64String(combined), Encoding.UTF8, "application/json");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.TryAddWithoutValidation("Lys-Service", "app");
        request.Headers.TryAddWithoutValidation("Lys-Client-Pub", clientPubB64);
        request.Headers.TryAddWithoutValidation("lys-request-base64encoded", "true");
        request.Headers.TryAddWithoutValidation("sdk-udid", session.DeviceUdid);
        request.Headers.TryAddWithoutValidation("sdk-appid", "silver");
        request.Headers.TryAddWithoutValidation("sdk-channelname", string.IsNullOrWhiteSpace(session.ChannelName) ? "mobile" : session.ChannelName);
        request.Headers.TryAddWithoutValidation("sdk-gameversion", session.GameVersion);
        request.Headers.TryAddWithoutValidation("sdk-platform", "windows");
        request.Headers.TryAddWithoutValidation("Lys-TraceId", Guid.NewGuid().ToString("N"));
        request.Headers.TryAddWithoutValidation("Lys-DcAppId", SdkDcAppId);
        request.Headers.TryAddWithoutValidation("Lys-SessionId", Guid.NewGuid().ToString("N").ToUpperInvariant());
        request.Headers.TryAddWithoutValidation("Lys-PageSource", "login");

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new SilverPalaceApiException(-1, "无法连接乐元素 HeSDK 登录服务，请检查网络。", ex);
        }

        using (response)
        {
            string respText = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(respText);
            }
            catch (Exception ex)
            {
                throw new SilverPalaceApiException((int)response.StatusCode, $"HeSDK 返回异常（HTTP {(int)response.StatusCode}）。", ex);
            }

            using (doc)
            {
                int code = doc.RootElement.TryGetProperty("code", out var codeEl) && codeEl.TryGetInt32(out int c) ? c : -1;
                if (code != 0)
                {
                    throw new SilverPalaceApiException(code, "本地登录态已失效或验证失败，请重新启动《白银之城》登录后再试。");
                }

                string dataB64 = GetJsonString(doc.RootElement, "data");
                if (string.IsNullOrWhiteSpace(dataB64))
                {
                    throw new SilverPalaceApiException(-1, "HeSDK 响应缺少加密数据。");
                }

                byte[] raw;
                try
                {
                    raw = Convert.FromBase64String(dataB64);
                }
                catch (Exception ex)
                {
                    throw new SilverPalaceApiException(-1, "无法解码 HeSDK 登录响应。", ex);
                }

                if (raw.Length < 12 + 16)
                {
                    throw new SilverPalaceApiException(-1, "HeSDK 登录响应长度异常。");
                }

                byte[] respNonce = raw[..12];
                byte[] respCipher = raw[12..^16];
                byte[] respTag = raw[^16..];
                byte[] respPlain = new byte[respCipher.Length];
                try
                {
                    using var aesGcm = new AesGcm(symKey, 16);
                    aesGcm.Decrypt(respNonce, respCipher, respTag, respPlain);
                }
                catch (Exception ex)
                {
                    throw new SilverPalaceApiException(-1, "无法解密 HeSDK 登录响应。", ex);
                }

                using var innerDoc = JsonDocument.Parse(respPlain);
                string ticket = GetJsonString(innerDoc.RootElement, "ticket");
                if (string.IsNullOrWhiteSpace(ticket))
                {
                    throw new SilverPalaceApiException(-1, "HeSDK 未返回有效 ticket，请重新启动游戏登录后再试。");
                }
                return ticket;
            }
        }
    }

    #endregion

    #region MMKV & DPAPI Helpers

    private static Dictionary<string, byte[]> ReadHeKv(string dataDir)
    {
        byte[] kv = ReadAllBytesShared(Path.Combine(dataDir, "HeSDK"));
        byte[] crc = ReadAllBytesShared(Path.Combine(dataDir, "HeSDK.crc"));
        var items = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (kv.Length < 8 || crc.Length < 8)
        {
            return items;
        }

        uint ver = BinaryPrimitives.ReadUInt32LittleEndian(crc.AsSpan(4, 4));
        uint size;
        if (ver >= 4 && crc.Length >= 36)
        {
            uint sz28 = BinaryPrimitives.ReadUInt32LittleEndian(crc.AsSpan(28, 4));
            uint sz32 = BinaryPrimitives.ReadUInt32LittleEndian(crc.AsSpan(32, 4));
            size = (sz28 > 0 && 4L + sz28 <= kv.Length) ? sz28 : sz32;
        }
        else
        {
            size = BinaryPrimitives.ReadUInt32LittleEndian(kv.AsSpan(0, 4));
        }

        if (size == 0)
        {
            size = (uint)(kv.Length - 4);
        }

        int end = (int)Math.Min(kv.Length, 4L + size);
        int pos = 4;
        _ = ReadVarint(kv, ref pos); // skip header count / metadata varint

        while (pos < end)
        {
            int kl = ReadVarint(kv, ref pos);
            if (kl <= 0 || kl > 300 || pos + kl > end)
            {
                break;
            }
            string key = Encoding.UTF8.GetString(kv, pos, kl);
            pos += kl;

            int vl = ReadVarint(kv, ref pos);
            if (vl < 0 || pos + vl > end)
            {
                break;
            }
            byte[] val = new byte[vl];
            Buffer.BlockCopy(kv, pos, val, 0, vl);
            items[key] = val;
            pos += vl;
        }
        return items;
    }

    private static int ReadVarint(byte[] data, ref int pos)
    {
        long res = 0;
        int shift = 0;
        while (pos < data.Length && shift < 35)
        {
            byte b = data[pos++];
            res |= (long)(b & 0x7F) << shift;
            shift += 7;
            if ((b & 0x80) == 0)
            {
                break;
            }
        }
        return (int)res;
    }

    private static string KvString(byte[]? val)
    {
        if (val is null || val.Length == 0)
        {
            return string.Empty;
        }
        int pos = 0;
        int len = ReadVarint(val, ref pos);
        if (len <= 0 || pos + len > val.Length)
        {
            return string.Empty;
        }
        return Encoding.UTF8.GetString(val, pos, len);
    }

    private static JsonDocument DecryptOneKeyJson(string dataDir, byte[] oneKeyRaw)
    {
        string mkPath = Path.Combine(dataDir, ".kv_mk.bin");
        if (!File.Exists(mkPath))
        {
            throw new SilverPalaceApiException(-1, "找不到 .kv_mk.bin，请先启动游戏并登录一次。");
        }
        try
        {
            byte[] encryptedMk = ReadAllBytesShared(mkPath);
            byte[] mk = DpapiUnprotect(encryptedMk);
            string hexd = Convert.ToHexStringLower(SHA256.HashData(mk));
            byte[] key = Encoding.ASCII.GetBytes(hexd[..24]);
            byte[] iv = Encoding.ASCII.GetBytes(hexd[24..40]);
            byte[] ct = Convert.FromBase64String(KvString(oneKeyRaw));

            using var aes = Aes.Create();
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = key;
            aes.IV = iv;

            using var decryptor = aes.CreateDecryptor();
            byte[] plain = decryptor.TransformFinalBlock(ct, 0, ct.Length);
            return JsonDocument.Parse(plain);
        }
        catch (SilverPalaceApiException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new SilverPalaceApiException(-1, "读取本地 HeSDK 登录态失败（可能登录数据损坏、非当前系统用户或已过期）。", ex);
        }
    }

    private static byte[] ReadAllBytesShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream((int)Math.Min(fs.Length, int.MaxValue));
        fs.CopyTo(ms);
        return ms.ToArray();
    }

    private static string ReadAllTextShared(string path)
    {
        return Encoding.UTF8.GetString(ReadAllBytesShared(path));
    }

    private static string GetJsonString(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(propertyName, out var prop))
        {
            return string.Empty;
        }
        return prop.ValueKind switch
        {
            JsonValueKind.String => prop.GetString() ?? string.Empty,
            JsonValueKind.Number => prop.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty,
        };
    }

    #endregion

    #region Win32 DPAPI & Registry P/Invoke

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public nint pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        nint ppszDataDescr,
        nint pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint LocalFree(nint hMem);

    private static byte[] DpapiUnprotect(byte[] protectedBytes)
    {
        nint inPtr = Marshal.AllocHGlobal(protectedBytes.Length);
        try
        {
            Marshal.Copy(protectedBytes, 0, inPtr, protectedBytes.Length);
            var inBlob = new DATA_BLOB { cbData = protectedBytes.Length, pbData = inPtr };
            if (!CryptUnprotectData(ref inBlob, nint.Zero, nint.Zero, nint.Zero, nint.Zero, 0, out var outBlob))
            {
                throw new InvalidOperationException($"CryptUnprotectData failed (WinError {Marshal.GetLastWin32Error()})");
            }
            try
            {
                byte[] output = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, output, 0, outBlob.cbData);
                return output;
            }
            finally
            {
                if (outBlob.pbData != nint.Zero)
                {
                    LocalFree(outBlob.pbData);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(inPtr);
        }
    }

    private static readonly nint HKEY_CURRENT_USER = unchecked((nint)0x80000001);
    private static readonly nint HKEY_LOCAL_MACHINE = unchecked((nint)0x80000002);
    private const uint KEY_READ = 0x20019;
    private const uint KEY_WOW64_64KEY = 0x0100;
    private const uint KEY_WOW64_32KEY = 0x0200;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegOpenKeyExW(nint hKey, string lpSubKey, uint ulOptions, uint samDesired, out nint phkResult);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegQueryValueExW(nint hKey, string lpValueName, nint lpReserved, out uint lpType, byte[]? lpData, ref uint lpcbData);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegEnumKeyExW(nint hKey, uint dwIndex, char[] lpName, ref uint lpcchName, nint lpReserved, nint lpClass, nint lpcchClass, nint lpftLastWriteTime);

    [DllImport("advapi32.dll")]
    private static extern int RegCloseKey(nint hKey);

    public static string? GetDeviceUdid()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }
        foreach (var (root, sub, flags) in new (nint, string, uint)[]
        {
            (HKEY_LOCAL_MACHINE, @"Software\Happyelements\SilverPalaceLauncherCN", KEY_READ | KEY_WOW64_64KEY),
            (HKEY_LOCAL_MACHINE, @"Software\Happyelements\SilverPalaceLauncherCN", KEY_READ | KEY_WOW64_32KEY),
            (HKEY_LOCAL_MACHINE, @"Software\WOW6432Node\Happyelements\SilverPalaceLauncherCN", KEY_READ),
            (HKEY_CURRENT_USER, @"Software\happyelements\SilverPalaceLauncherCN", KEY_READ),
        })
        {
            string? value = ReadRegString(root, sub, "DeviceUDID", flags);
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }
        return null;
    }

    private static string? ReadRegString(nint rootKey, string subKey, string valueName, uint samDesired)
    {
        if (RegOpenKeyExW(rootKey, subKey, 0, samDesired, out nint hKey) != 0)
        {
            return null;
        }
        try
        {
            uint size = 0;
            if (RegQueryValueExW(hKey, valueName, nint.Zero, out uint type, null, ref size) != 0 || size == 0)
            {
                return null;
            }
            byte[] buf = new byte[size];
            if (RegQueryValueExW(hKey, valueName, nint.Zero, out type, buf, ref size) != 0)
            {
                return null;
            }
            if (type is 1 or 2) // REG_SZ or REG_EXPAND_SZ
            {
                return Encoding.Unicode.GetString(buf, 0, (int)size).TrimEnd('\0');
            }
            return null;
        }
        finally
        {
            RegCloseKey(hKey);
        }
    }

    private static IEnumerable<string> EnumerateUninstallInstallLocations()
    {
        foreach (var (root, sub, flags) in new (nint, string, uint)[]
        {
            (HKEY_LOCAL_MACHINE, @"Software\Microsoft\Windows\CurrentVersion\Uninstall", KEY_READ | KEY_WOW64_64KEY),
            (HKEY_LOCAL_MACHINE, @"Software\Microsoft\Windows\CurrentVersion\Uninstall", KEY_READ | KEY_WOW64_32KEY),
            (HKEY_CURRENT_USER, @"Software\Microsoft\Windows\CurrentVersion\Uninstall", KEY_READ),
        })
        {
            if (RegOpenKeyExW(root, sub, 0, flags, out nint hParent) != 0)
            {
                continue;
            }
            try
            {
                char[] nameBuf = new char[256];
                for (uint i = 0; ; i++)
                {
                    uint nameLen = (uint)nameBuf.Length;
                    int status = RegEnumKeyExW(hParent, i, nameBuf, ref nameLen, nint.Zero, nint.Zero, nint.Zero, nint.Zero);
                    if (status != 0)
                    {
                        break;
                    }
                    string childName = new(nameBuf, 0, (int)nameLen);
                    string childPath = $@"{sub}\{childName}";
                    string? disp = ReadRegString(root, childPath, "DisplayName", flags);
                    if (string.IsNullOrWhiteSpace(disp)
                        || (!disp.Contains("白银之城", StringComparison.OrdinalIgnoreCase)
                            && !disp.Contains("Silver Palace", StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                    string? loc = ReadRegString(root, childPath, "InstallLocation", flags);
                    if (!string.IsNullOrWhiteSpace(loc))
                    {
                        yield return loc;
                    }
                }
            }
            finally
            {
                RegCloseKey(hParent);
            }
        }
    }

    [GeneratedRegex("\"([^\"]*(?:SilverPalace|Silver Palace)[^\"]*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex QuotedPathRegex();

    #endregion
}
