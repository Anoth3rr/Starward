using System.Text.Json.Serialization;

namespace Starward.Core.Hypergryph;

[JsonSerializable(typeof(HypergryphBatchProxyRequest))]
[JsonSerializable(typeof(HypergryphBatchProxyResponse))]
[JsonSerializable(typeof(HypergryphGetLatestGameRsp))]
internal partial class HypergryphJsonContext : JsonSerializerContext
{
}
