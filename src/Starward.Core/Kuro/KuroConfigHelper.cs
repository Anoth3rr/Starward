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
                if (TryExtractVersionFromJson(doc.RootElement, out Version? ver))
                {
                    return ver;
                }
            }
            catch
            {
            }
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

    private static bool TryExtractVersionFromJson(JsonElement element, out Version? version)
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
