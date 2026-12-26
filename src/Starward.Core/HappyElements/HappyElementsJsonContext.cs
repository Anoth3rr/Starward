using System.Text.Json.Serialization;

namespace Starward.Core.HappyElements;

[JsonSerializable(typeof(SilverPalaceManifest))]
public partial class HappyElementsJsonContext : JsonSerializerContext
{
}
