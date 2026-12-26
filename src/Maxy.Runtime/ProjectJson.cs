using System.Text.Json.Serialization;

namespace Maxy.Runtime;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata, PropertyNameCaseInsensitive = true, WriteIndented = true)]
[JsonSerializable(typeof(GameProject.Metadata))]
[JsonSerializable(typeof(Document))]
[JsonSerializable(typeof(BuildSettings))]
[JsonSerializable(typeof(UiDocument))]
internal partial class ProjectJson : JsonSerializerContext { }
