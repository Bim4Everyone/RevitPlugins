using System;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone.ProjectConfigs;

using pyRevitLabs.Json;
using pyRevitLabs.Json.Linq;

namespace RevitClashDetective.Models.FilterModel;

internal sealed class FiltersConfigSerializer : IConfigSerializer {
    private readonly IConfigSerializer _serializer;
    private readonly string _legacyFormatMessage;

    public FiltersConfigSerializer(Document document, string legacyFormatMessage) {
        _serializer = new RevitClashConfigSerializer(new RevitClashesSerializationBinder(), document);
        _legacyFormatMessage = legacyFormatMessage;
    }

    public T Deserialize<T>(string text) {
        var config = JObject.Parse(text);
        var filterSettings = config.GetValue(nameof(FiltersConfig.FilterSettings), StringComparison.OrdinalIgnoreCase);
        var legacySettings = config.Property("Filters", StringComparison.OrdinalIgnoreCase);
        if(filterSettings is null && legacySettings is not null) {
            throw new InvalidOperationException(_legacyFormatMessage);
        }
        if(filterSettings is not JArray) {
            throw new JsonSerializationException("FilterSettings must be an array.");
        }

        // skip the compatibility marker in files already saved with RevitFiltration
        legacySettings?.Remove();
        return _serializer.Deserialize<T>(config.ToString(Formatting.None));
    }

    public string Serialize<T>(T value) {
        return _serializer.Serialize(value);
    }
}
