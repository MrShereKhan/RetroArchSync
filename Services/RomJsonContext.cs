using System.Text.Json.Serialization;

namespace RetroArchSync;

[JsonSerializable(typeof(string[]))]
internal partial class RomJsonContext : JsonSerializerContext;
