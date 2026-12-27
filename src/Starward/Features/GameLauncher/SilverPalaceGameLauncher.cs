using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;

namespace Starward.Features.GameLauncher;

/// <summary>
/// 复现乐元素官方启动器（SilverPalaceLauncherCN）的本地启动握手：
/// 创建 0x800 字节共享内存 SilverPalace_&lt;32位hex&gt; 写入 AES-192-CBC + PKCS7 + Base64 加密的启动 JSON
/// （含 5 段式 Ticket），并通过命令行 -Key=&lt;加密后的共享内存名&gt; 拉起 SilverPalaceClient-Win64-Shipping.exe，
/// 以通过游戏 LuaBoot/LuaApp.lua 中的 UWindowsLauncherExt:VerifyLaunchToken() 校验。
/// </summary>
internal static class SilverPalaceGameLauncher
{
    internal const int SectionSize = 0x800;
    private const int MaxJsonBytes = 1535;
    internal const string KeyBase64 = "dnMwVTlKbzFJejNUcEVmblRPUkhtN0Vo";
    internal const string IvBase64 = "MWFPUkZnNXRDMkFUNU1CTQ==";
    internal const string TicketTail = KeyBase64;

    private static readonly byte[] AesKey = Convert.FromBase64String(KeyBase64); // 24 bytes -> AES-192-CBC
    private static readonly byte[] AesIv = Convert.FromBase64String(IvBase64);   // 16 bytes

    private static readonly string ShippingRelativeSuffix = Path.Combine("SilverPalace", "Binaries", "Win64", "SilverPalaceClient-Win64-Shipping.exe");

    private static readonly JsonWriterOptions CompactWriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = false,
    };

    public sealed class LaunchSession : IDisposable
    {
        public Process Process { get; }
        public string SectionName { get; }
        public string KeyArgument { get; }
        private MemoryMappedFile? _mmf;
        private bool _disposed;

        internal LaunchSession(Process process, MemoryMappedFile mmf, string sectionName, string keyArgument)
        {
            Process = process;
            _mmf = mmf;
            SectionName = sectionName;
            KeyArgument = keyArgument;
        }

        /// <summary>
        /// 异步等待游戏退出后释放共享内存句柄（确保游戏初始化期间共享内存持续可读）。
        /// </summary>
        public void AttachCleanupOnExit()
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await Process.WaitForExitAsync().ConfigureAwait(false);
                }
                catch
                {
                }
                finally
                {
                    Dispose();
                }
            });
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _mmf?.Dispose();
            _mmf = null;
        }
    }

    /// <summary>
    /// 启动《白银之城》主程序并建立对应的共享内存握手会话。
    /// </summary>
    public static LaunchSession Launch(string shippingExePath, string? userArguments = null)
    {
        if (string.IsNullOrWhiteSpace(shippingExePath) || !File.Exists(shippingExePath))
        {
            throw new FileNotFoundException("Silver Palace executable not found.", shippingExePath);
        }

        string fullExe = Path.GetFullPath(shippingExePath);
        string workingDir = Path.GetDirectoryName(fullExe) ?? Environment.CurrentDirectory;
        string gameRoot = DeriveGameRoot(fullExe);
        string deviceUdid = GetOrCreateDeviceUdid();
        string ticket = BuildTicket();
        string clickId = Guid.NewGuid().ToString("N");

        byte[] encryptedPayload = BuildEncryptedPayload(gameRoot, ticket, clickId, deviceUdid);
        (MemoryMappedFile mmf, string sectionName) = CreateSharedMemory(encryptedPayload);

        try
        {
            string keyArg = EncryptToBase64(Encoding.ASCII.GetBytes(sectionName));
            string finalArgs = BuildLaunchArguments(keyArg, userArguments);

            Process? process = StartProcess(fullExe, finalArgs, workingDir);
            if (process is null)
            {
                mmf.Dispose();
                throw new InvalidOperationException("Failed to start SilverPalaceClient-Win64-Shipping.exe.");
            }

            return new LaunchSession(process, mmf, sectionName, keyArg);
        }
        catch
        {
            mmf.Dispose();
            throw;
        }
    }

    internal static string BuildTicket()
    {
        long unixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return $"{unixSeconds}|{Guid.NewGuid():N}|{Guid.NewGuid():N}|{Guid.NewGuid():N}|{TicketTail}";
    }

    internal static string BuildLaunchArguments(string keyArg, string? userArguments)
    {
        string trimmed = userArguments?.Trim() ?? string.Empty;
        var parts = new List<string>(3);

        if (!trimmed.StartsWith("SilverPalace", StringComparison.OrdinalIgnoreCase))
        {
            parts.Add("SilverPalace");
        }
        if (!trimmed.Contains("-Key=", StringComparison.OrdinalIgnoreCase))
        {
            parts.Add($"-Key={keyArg}");
        }
        if (!string.IsNullOrWhiteSpace(trimmed))
        {
            parts.Add(trimmed);
        }

        return string.Join(' ', parts);
    }

    internal static byte[] BuildEncryptedPayload(string gameRoot, string ticket, string clickId, string deviceUdid)
    {
        using var ms = new MemoryStream(512);
        using (var writer = new Utf8JsonWriter(ms, CompactWriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("InstallDir", gameRoot);
            writer.WriteString("Ticket", ticket);
            writer.WriteString("env", "official_cn_release");
            writer.WriteString("account", "");
            writer.WriteString("SubPlatform", "windows_release");
            writer.WriteString("TrackId", "");
            writer.WriteString("DeviceUDID", deviceUdid);
            writer.WriteString("IpcPipeName", "");
            writer.WriteString("ClickId", clickId);
            writer.WriteString("heEpicEnv", "");
            writer.WriteEndObject();
        }

        byte[] jsonBytes = ms.ToArray();
        if (jsonBytes.Length > MaxJsonBytes)
        {
            throw new InvalidOperationException($"Silver Palace handshake JSON payload too large: {jsonBytes.Length} bytes (max {MaxJsonBytes}).");
        }

        string b64 = EncryptToBase64(jsonBytes);
        byte[] asciiBytes = Encoding.ASCII.GetBytes(b64);
        if (asciiBytes.Length > SectionSize)
        {
            throw new InvalidOperationException($"Silver Palace encrypted payload too large: {asciiBytes.Length} bytes (max {SectionSize}).");
        }

        return asciiBytes;
    }

    internal static string EncryptToBase64(byte[] plainBytes)
    {
        using var aes = Aes.Create();
        aes.Key = AesKey;
        aes.IV = AesIv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var encryptor = aes.CreateEncryptor();
        byte[] encrypted = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);
        return Convert.ToBase64String(encrypted);
    }

    internal static byte[] DecryptFromBase64(string base64Cipher)
    {
        byte[] cipher = Convert.FromBase64String(base64Cipher);
        using var aes = Aes.Create();
        aes.Key = AesKey;
        aes.IV = AesIv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var decryptor = aes.CreateDecryptor();
        return decryptor.TransformFinalBlock(cipher, 0, cipher.Length);
    }

    internal static (MemoryMappedFile Mmf, string SectionName) CreateSharedMemory(byte[] payload, int maxAttempts = 16)
    {
        for (int i = 0; i < maxAttempts; i++)
        {
            string sectionName = $"SilverPalace_{Guid.NewGuid():N}";
            try
            {
                var mmf = MemoryMappedFile.CreateNew(sectionName, SectionSize, MemoryMappedFileAccess.ReadWrite);
                try
                {
                    using var accessor = mmf.CreateViewAccessor(0, SectionSize, MemoryMappedFileAccess.ReadWrite);
                    byte[] buffer = new byte[SectionSize];
                    Buffer.BlockCopy(payload, 0, buffer, 0, payload.Length);
                    accessor.WriteArray(0, buffer, 0, buffer.Length);
                    return (mmf, sectionName);
                }
                catch
                {
                    mmf.Dispose();
                    throw;
                }
            }
            catch (IOException)
            {
                // 极小概率名称冲突，重试生成新的共享内存名
            }
        }
        throw new IOException("Failed to create a unique Silver Palace shared memory section.");
    }

    internal static string DeriveGameRoot(string shippingExePath)
    {
        string full = Path.GetFullPath(shippingExePath);
        string marker = Path.DirectorySeparatorChar + ShippingRelativeSuffix;
        int idx = full.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            string root = full[..idx];
            if (root.Length == 2 && root[1] == ':')
            {
                root += Path.DirectorySeparatorChar;
            }
            if (!string.IsNullOrWhiteSpace(root))
            {
                return root;
            }
        }

        string? dir = full;
        for (int i = 0; i < 4 && !string.IsNullOrWhiteSpace(dir); i++)
        {
            dir = Path.GetDirectoryName(dir);
        }
        return !string.IsNullOrWhiteSpace(dir) ? dir : (Path.GetDirectoryName(full) ?? Environment.CurrentDirectory);
    }

    private static Process? StartProcess(string exePath, string arguments, string workingDir)
    {
        const int ERROR_ELEVATION_REQUIRED = 740;
        try
        {
            return Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = arguments,
                WorkingDirectory = workingDir,
                UseShellExecute = false,
            });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_ELEVATION_REQUIRED)
        {
            return Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = arguments,
                WorkingDirectory = workingDir,
                UseShellExecute = true,
                Verb = "runas",
            });
        }
    }

    private static string GetOrCreateDeviceUdid()
    {
        // 基于当前机器与用户生成稳定的 32 位小写十六进制设备标识，避免每次启动变化
        string seed = $"{Environment.MachineName}|{Environment.UserName}|Starward.SilverPalace";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        return Convert.ToHexStringLower(hash.AsSpan(0, 16));
    }
}
