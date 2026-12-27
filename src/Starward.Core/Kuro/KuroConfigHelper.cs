using System.Text.Json;

namespace Starward.Core.Kuro;

/// <summary>
/// 读取库洛游戏本地目录中的版本配置（支持 launcherDownloadConfig.json / kr_starter_game_config.json / config.ini）。
/// </summary>
public static class KuroConfigHelper
{
    private static readonly string[] JsonConfigCandidates =
    [
        "launcherDownloadConfig.json",
        "kr_starter_game_config.json",
        "version.json",
    ];

    public static async Task<Version?> GetLocalGameVersionAsync(string installPath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(installPath) || !Directory.Exists(installPath))
        {
            return null;
        }

        Version? fallbackTopLevelVersion = null;
        foreach (string fileName in JsonConfigCandidates)
        {
            string filePath = Path.Join(installPath, fileName);
            if (!File.Exists(filePath))
            {
                continue;
            }
            try
            {
                string json = await File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                if (TryExtractBundleVersionFromJson(doc.RootElement, out Version? bundleVer))
                {
                    return bundleVer;
                }
                if (fallbackTopLevelVersion is null && TryExtractTopLevelVersionFromJson(doc.RootElement, out Version? topVer))
                {
                    fallbackTopLevelVersion = topVer;
                }
            }
            catch
            {
            }
        }

        Version? packDirVersion = await TryReadResourcePackDirVersionAsync(installPath, cancellationToken).ConfigureAwait(false);
        if (packDirVersion is not null)
        {
            return packDirVersion;
        }

        if (fallbackTopLevelVersion is not null)
        {
            return fallbackTopLevelVersion;
        }

        string iniPath = Path.Join(installPath, "config.ini");
        if (File.Exists(iniPath))
        {
            try
            {
                string content = await File.ReadAllTextAsync(iniPath, cancellationToken).ConfigureAwait(false);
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
                        string val = line[(idx + 1)..].Trim();
                        if (Version.TryParse(val, out Version? parsed))
                        {
                            return parsed;
                        }
                    }
                }
            }
            catch
            {
            }
        }

        return null;
    }

    private static bool TryExtractBundleVersionFromJson(JsonElement element, out Version? version)
    {
        version = null;
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (!element.TryGetProperty("bundles", out JsonElement bundles) || bundles.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        Version? best = null;
        foreach (JsonProperty prop in bundles.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            if (prop.Value.TryGetProperty("version", out JsonElement val)
                && val.ValueKind == JsonValueKind.String
                && Version.TryParse(val.GetString(), out Version? parsed))
            {
                if (best is null || parsed > best)
                {
                    best = parsed;
                }
            }
        }

        if (best is not null)
        {
            version = best;
            return true;
        }
        return false;
    }

    private static async Task<Version?> TryReadResourcePackDirVersionAsync(string installPath, CancellationToken cancellationToken)
    {
        string packDir = Path.Join(installPath, "launcherDownloadConfig");
        if (!Directory.Exists(packDir))
        {
            return null;
        }

        Version? best = null;
        try
        {
            foreach (string file in Directory.EnumerateFiles(packDir, "*.json", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    string json = await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(json);
                    if (TryExtractTopLevelVersionFromJson(doc.RootElement, out Version? parsed) && parsed is not null)
                    {
                        if (best is null || parsed > best)
                        {
                            best = parsed;
                        }
                    }
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
        return best;
    }

    private static bool TryExtractTopLevelVersionFromJson(JsonElement element, out Version? version)
    {
        version = null;
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (string propName in new[] { "version", "gameVersion", "localVersion", "currentVersion" })
        {
            if (element.TryGetProperty(propName, out JsonElement val) && val.ValueKind == JsonValueKind.String)
            {
                if (Version.TryParse(val.GetString(), out Version? parsed))
                {
                    version = parsed;
                    return true;
                }
            }
        }

        return false;
    }
}
