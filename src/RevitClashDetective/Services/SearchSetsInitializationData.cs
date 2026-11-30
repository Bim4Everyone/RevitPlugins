using System;

using Bim4Everyone.RevitFiltration.Controls;

using RevitClashDetective.Models.FilterModel;

namespace RevitClashDetective.Services;

internal sealed class SearchSetsInitializationData {
    public SearchSetsInitializationData(FiltersConfig config, DataProvider dataProvider) {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        DataProvider = dataProvider ?? throw new ArgumentNullException(nameof(dataProvider));
    }

    public FiltersConfig Config { get; }
    public DataProvider DataProvider { get; }
}
