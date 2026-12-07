using System;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone.ProjectConfigs;

using pyRevitLabs.Json;
using pyRevitLabs.Json.Linq;

namespace RevitClashDetective.Models.FilterModel;

internal sealed class FiltersConfigSerializer : IConfigSerializer {
    private readonly IConfigSerializer _serializer;
    private readonly string _legacyFormatMessage;
    private readonly bool _allowRetiredProject;

    public FiltersConfigSerializer(
        Document document, string legacyFormatMessage, bool allowRetiredProject = false) {
        _serializer = new RevitClashConfigSerializer(new RevitClashesSerializationBinder(), document);
        _legacyFormatMessage = legacyFormatMessage;
        _allowRetiredProject = allowRetiredProject;
    }

    public T Deserialize<T>(string text) {
        var config = JObject.Parse(text);
        var filterSettings = config.GetValue(
            nameof(FiltersConfig.FilterSettings),
            StringComparison.CurrentCultureIgnoreCase);
        var legacySettings = config.Property("Filters", StringComparison.CurrentCultureIgnoreCase);
        bool retired = filterSettings is null && legacySettings is not null;
        if(retired) {
            if(!_allowRetiredProject) {
                throw new RetiredSearchSetsException(_legacyFormatMessage);
            }
            config[nameof(FiltersConfig.FilterSettings)] = new JArray();
        } else if(filterSettings is not JArray) {
            throw new JsonSerializationException("FilterSettings must be an array.");
        }

        // skip the compatibility marker in files already saved with RevitFiltration
        legacySettings?.Remove();
        var result = _serializer.Deserialize<T>(config.ToString(Formatting.None));
        if(result is FiltersConfig filtersConfig) {
            filtersConfig.HasRetiredSearchSets = retired;
        }
        return result;
    }

    public string Serialize<T>(T value) {
        return _serializer.Serialize(value);
    }
}
