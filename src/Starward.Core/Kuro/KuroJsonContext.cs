using System.Text.Json.Serialization;

namespace Starward.Core.Kuro;

[JsonSerializable(typeof(KuroGameIndexResponse))]
[JsonSerializable(typeof(KuroBackgroundResponse))]
[JsonSerializable(typeof(KuroInformationResponse))]
public partial class KuroJsonContext : JsonSerializerContext
{
}
