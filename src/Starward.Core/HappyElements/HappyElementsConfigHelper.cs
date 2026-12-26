using System.Text.Json;

namespace Starward.Core.HappyElements;

/// <summary>
/// 读取乐元素游戏本地版本信息（支持游戏目录内 version.json / config.ini）。
/// </summary>
public static class HappyElementsConfigHelper
{
    public static async Task<Version?> GetLocalGameVersionAsync(string installPath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(installPath) || !Directory.Exists(installPath))
        {
            return null;
        }

        foreach (string candidate in new[]
        {
            Path.Join(installPath, "version.json"),
            Path.Join(installPath, "SilverPalace", "version.json"),
        })
        {
            if (!File.Exists(candidate))
            {
                continue;
            }
            try
            {
                string json = await File.ReadAllTextAsync(candidate, cancellationToken).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (string prop in new[] { "version", "gameVersion", "clientVersion" })
                    {
                        if (doc.RootElement.TryGetProperty(prop, out JsonElement val)
                            && val.ValueKind == JsonValueKind.String
                            && Version.TryParse(val.GetString(), out Version? parsed))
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
                        if (Version.TryParse(line[(idx + 1)..].Trim(), out Version? parsed))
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
}
