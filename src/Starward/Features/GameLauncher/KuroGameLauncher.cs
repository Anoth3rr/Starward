using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Starward.Features.GameLauncher;

/// <summary>
/// 针对库洛游戏《鸣潮》启动方式检测的命令行构建器：
/// 对照官方 KRLauncher 行为，自动探测本地资源画质档位（-krqlv=uhd|hd|sd）与精简包状态（-krpkg=min）。
/// </summary>
internal static class KuroGameLauncher
{
    private static readonly string[] ConfigFileCandidates =
    [
        "launcherDownloadConfig.json",
        "kr_starter_game_config.json",
    ];

    /// <summary>
    /// 为《鸣潮》构建与库洛官方启动器一致的启动参数，同时保留用户自定义参数覆盖。
    /// </summary>
    public static string BuildWutheringWavesArguments(string? installPath, string? existingArgs)
    {
        string trimmed = existingArgs?.Trim() ?? string.Empty;
        var parts = new List<string>(3);

        if (!trimmed.Contains("-krqlv", StringComparison.OrdinalIgnoreCase))
        {
            string quality = ResolveQualityLevel(installPath);
            parts.Add($"-krqlv={quality}");
        }

        if (!trimmed.Contains("-krpkg", StringComparison.OrdinalIgnoreCase))
        {
            string? pkgType = ResolvePackageType(installPath);
            if (!string.IsNullOrWhiteSpace(pkgType))
            {
                parts.Add($"-krpkg={pkgType}");
            }
        }

        if (!string.IsNullOrWhiteSpace(trimmed))
        {
            parts.Add(trimmed);
        }

        return string.Join(' ', parts);
    }

    /// <summary>
    /// 自动探测本地安装的资源画质档位（uhd / hd / sd），无法判定时默认回退为 hd。
    /// </summary>
    internal static string ResolveQualityLevel(string? installPath)
    {
        if (string.IsNullOrWhiteSpace(installPath) || !Directory.Exists(installPath))
        {
            return "hd";
        }

        // 1. 优先读取 launcherDownloadConfig.json 中的 bundles（库洛启动器 v3 权威配置）
        foreach (string fileName in ConfigFileCandidates)
        {
            string path = Path.Combine(installPath, fileName);
            if (!File.Exists(path))
            {
                continue;
            }
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (doc.RootElement.TryGetProperty("bundles", out JsonElement bundles) && bundles.ValueKind == JsonValueKind.Object)
                    {
                        foreach (JsonProperty prop in bundles.EnumerateObject())
                        {
                            string? bundleTier = NormalizeTier(prop.Name);
                            if (bundleTier is not null)
                            {
                                return bundleTier;
                            }
                            if (prop.Value.ValueKind == JsonValueKind.Object
                                && prop.Value.TryGetProperty("resourcePacks", out JsonElement packs)
                                && packs.ValueKind == JsonValueKind.Array)
                            {
                                foreach (JsonElement pack in packs.EnumerateArray())
                                {
                                    if (pack.ValueKind == JsonValueKind.String)
                                    {
                                        string? packTier = NormalizeTier(pack.GetString());
                                        if (packTier is not null)
                                        {
                                            return packTier;
                                        }
                                    }
                                }
                            }
                        }
                    }
                    foreach (string prop in new[] { "bundleName", "qualityLevel", "resourceLevel", "krqlv" })
                    {
                        if (doc.RootElement.TryGetProperty(prop, out JsonElement val) && val.ValueKind == JsonValueKind.String)
                        {
                            string? normalized = NormalizeTier(val.GetString());
                            if (normalized is not null)
                            {
                                return normalized;
                            }
                        }
                    }
                }
            }
            catch
            {
            }
        }

        // 2. 次优检查 Client/Content/{UHD|HD|SD} 下的资源 pak 文件
        foreach ((string folder, string tier) in new[] { ("UHD", "uhd"), ("HD", "hd"), ("SD", "sd") })
        {
            string pakDir = Path.Combine(installPath, "Client", "Content", folder);
            if (HasAnyFile(pakDir, "*.pak"))
            {
                return tier;
            }
        }

        // 3. 兜底检查 Client/Saved/Resources/Video/{uhd|hd|sd}
        foreach (string tier in new[] { "uhd", "hd", "sd" })
        {
            string videoDir = Path.Combine(installPath, "Client", "Saved", "Resources", "Video", tier);
            if (Directory.Exists(videoDir) && Directory.EnumerateFileSystemEntries(videoDir).Any())
            {
                return tier;
            }
        }

        return "hd";
    }

    /// <summary>
    /// 对照官方 KRPackageStateHelper.ResolvePackageTypeForCommandLine：
    /// 若存在 Client/Saved/LauncherBridge/PackageState.json，则传递 -krpkg=min。
    /// </summary>
    internal static string? ResolvePackageType(string? installPath)
    {
        if (string.IsNullOrWhiteSpace(installPath))
        {
            return null;
        }
        string stateFile = Path.Combine(installPath, "Client", "Saved", "LauncherBridge", "PackageState.json");
        return File.Exists(stateFile) ? "min" : null;
    }

    private static bool HasAnyFile(string dir, string pattern)
    {
        if (!Directory.Exists(dir))
        {
            return false;
        }
        try
        {
            return Directory.EnumerateFiles(dir, pattern, SearchOption.AllDirectories).Any();
        }
        catch
        {
            return false;
        }
    }

    private static string? NormalizeTier(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }
        return raw.Trim().ToLowerInvariant() switch
        {
            "uhd" => "uhd",
            "hd" => "hd",
            "sd" => "sd",
            _ => null,
        };
    }
}
