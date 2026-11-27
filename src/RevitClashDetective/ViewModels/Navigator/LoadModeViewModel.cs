using System;
using System.Collections.Generic;
using System.Linq;

using dosymep.SimpleServices;
using dosymep.WPF.ViewModels;

namespace RevitClashDetective.ViewModels.Navigator;

/// <summary>
/// Вью модель выбора способа загрузки отчетов, которые уже открыты в навигаторе
/// </summary>
internal class LoadModeViewModel : BaseViewModel {
    public LoadModeViewModel(ILocalizationService localization, string reportNames) {
        if(localization is null) {
            throw new ArgumentNullException(nameof(localization));
        }

        Description = localization.GetLocalizedString("ReportsResolver.Body", reportNames);
        Options = [
            new LoadModeOptionViewModel(
                ReportsLoadMode.Merge,
                localization.GetLocalizedString("ReportsResolver.Merge")) { IsSelected = true },
            new LoadModeOptionViewModel(
                ReportsLoadMode.Replace,
                localization.GetLocalizedString("ReportsResolver.Replace")),
            new LoadModeOptionViewModel(
                ReportsLoadMode.CopyAndRename,
                localization.GetLocalizedString("ReportsResolver.CopyAndRename"))
        ];
    }

    public string Description { get; }

    public IReadOnlyList<LoadModeOptionViewModel> Options { get; }

    public ReportsLoadMode GetSelectedMode() {
        return Options.First(o => o.IsSelected).Mode;
    }
}
