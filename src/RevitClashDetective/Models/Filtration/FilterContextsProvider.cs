using System;
using System.Collections.Generic;
using System.Linq;

using Bim4Everyone.RevitFiltration.Controls;

using RevitClashDetective.Models.FilterModel;

namespace RevitClashDetective.Models.Filtration;

/// <summary>
/// Предоставляет контексты фильтров поисковых наборов из конфига.
/// </summary>
internal class FilterContextsProvider {
    private FiltersConfig _config;
    private readonly IFilterContextParser _filterContextParser;

    public FilterContextsProvider(
        FiltersConfig config,
        IFilterContextParser filterContextParser) {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _filterContextParser = filterContextParser ?? throw new ArgumentNullException(nameof(filterContextParser));
    }

    public void Reload(FiltersConfig config) {
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    /// <summary>
    /// Возвращает названия поисковых наборов и их контексты фильтров.
    /// Наборы, которые не удалось прочитать, пропускаются.
    /// </summary>
    public ICollection<NamedFilterContext> GetFilterContexts() {
        return GetFilterContexts(_config.FilterSettings).ToArray();
    }

    private IEnumerable<NamedFilterContext> GetFilterContexts(ICollection<FilterSettings> filterSettings) {
        foreach(var settings in filterSettings) {
            if(_filterContextParser.TryParse(settings.FilterContext, out var context)) {
                yield return new NamedFilterContext(settings.Name, context);
            }
        }
    }

}
