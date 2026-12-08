using System;
using System.Collections.Generic;
using System.Linq;

using dosymep.SimpleServices;

namespace RevitClashDetective.ViewModels.Navigator.ClashList;

/// <summary>
/// Создает список свойств коллизий для столбцов, фильтра и группировки
/// </summary>
internal class ClashPropertiesProvider {
    private readonly ILocalizationService _localization;

    public ClashPropertiesProvider(ILocalizationService localization) {
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
    }

    /// <param name="paramNames">Названия дополнительных параметров элементов</param>
    public IReadOnlyList<ClashPropertyViewModel> GetProperties(string[] paramNames) {
        if(paramNames is null) {
            throw new ArgumentNullException(nameof(paramNames));
        }

        var properties = GetBuiltInProperties();
        for(int index = 0; index < paramNames.Length; index++) {
            properties.Add(CreateParam(ClashPropertyGroup.FirstElement, paramNames[index], index));
            properties.Add(CreateParam(ClashPropertyGroup.SecondElement, paramNames[index], index));
        }

        return properties;
    }

    private List<ClashPropertyViewModel> GetBuiltInProperties() {
        List<ClashPropertyViewModel> properties = [
            new(nameof(IClashViewModel.ClashName), clash => clash.ClashName),
            new(nameof(IClashViewModel.ClashStatus), clash => clash.ClashStatusName) {
                PropertyPath = nameof(IClashViewModel.ClashStatusName)
            },
            new(nameof(IClashViewModel.Comments), clash => string.Join("; ", clash.Comments.Select(c => c.Body))) {
                PropertyPath = $"{nameof(IClashViewModel.Comments)}.Count",
                CanGroup = false
            },
            new(nameof(IClashViewModel.IntersectionVolume), clash => clash.IntersectionVolume) {
                CanGroup = false
            },
            new(
                nameof(IClashViewModel.FirstElementIntersectionPercentage),
                clash => clash.FirstElementIntersectionPercentage) {
                CanGroup = false
            },
            new(
                nameof(IClashViewModel.SecondElementIntersectionPercentage),
                clash => clash.SecondElementIntersectionPercentage) {
                CanGroup = false
            },

            new(nameof(IClashViewModel.FirstId), clash => clash.FirstIdValue) {
                Group = ClashPropertyGroup.FirstElement,
                PropertyPath = nameof(IClashViewModel.FirstIdValue)
            },
            new(nameof(IClashViewModel.SecondId), clash => clash.SecondIdValue) {
                Group = ClashPropertyGroup.SecondElement,
                PropertyPath = nameof(IClashViewModel.SecondIdValue)
            },

            new(nameof(IClashViewModel.FirstCategory), clash => clash.FirstCategory) {
                Group = ClashPropertyGroup.FirstElement
            },
            new(nameof(IClashViewModel.SecondCategory), clash => clash.SecondCategory) {
                Group = ClashPropertyGroup.SecondElement
            },

            new(nameof(IClashViewModel.FirstFamilyName), clash => clash.FirstFamilyName) {
                Group = ClashPropertyGroup.FirstElement
            },
            new(nameof(IClashViewModel.SecondFamilyName), clash => clash.SecondFamilyName) {
                Group = ClashPropertyGroup.SecondElement
            },

            new(nameof(IClashViewModel.FirstTypeName), clash => clash.FirstTypeName) {
                Group = ClashPropertyGroup.FirstElement
            },
            new(nameof(IClashViewModel.SecondTypeName), clash => clash.SecondTypeName) {
                Group = ClashPropertyGroup.SecondElement
            },

            new(nameof(IClashViewModel.FirstLevel), clash => clash.FirstLevel) {
                Group = ClashPropertyGroup.FirstElement
            },
            new(nameof(IClashViewModel.SecondLevel), clash => clash.SecondLevel) {
                Group = ClashPropertyGroup.SecondElement
            },

            new(nameof(IClashViewModel.FirstDocumentName), clash => clash.FirstDocumentName) {
                Group = ClashPropertyGroup.FirstElement
            },
            new(nameof(IClashViewModel.SecondDocumentName), clash => clash.SecondDocumentName) {
                Group = ClashPropertyGroup.SecondElement
            },

            new(nameof(IClashViewModel.FirstElementVolume), clash => clash.FirstElementVolume) {
                Group = ClashPropertyGroup.FirstElement,
                CanGroup = false
            },
            new(nameof(IClashViewModel.SecondElementVolume), clash => clash.SecondElementVolume) {
                Group = ClashPropertyGroup.SecondElement,
                CanGroup = false
            }
        ];

        foreach(var property in properties) {
            property.DisplayName = _localization.GetLocalizedString($"ClashProperty.{property.Key}");
            property.ColumnHeader = _localization.GetLocalizedString($"NavigatorPage.Header.{property.Key}");
        }

        return properties;
    }

    private ClashPropertyViewModel CreateParam(ClashPropertyGroup group, string name, int index) {
        bool first = group == ClashPropertyGroup.FirstElement;
        string valuesName = first
            ? nameof(IClashViewModel.FirstElementParamValues)
            : nameof(IClashViewModel.SecondElementParamValues);
        string path = $"{valuesName}[{index}]";
        string key = $"{(first ? "FirstParam" : "SecondParam")}:{name}";
        return new ClashPropertyViewModel(
            key,
            clash => GetValueAt(first ? clash.FirstElementParamValues : clash.SecondElementParamValues, index)) {
            Group = group,
            DisplayName = $"{name} {(first ? 1 : 2)}",
            PropertyPath = path,
            IsElementParam = true
        };
    }

    private string GetValueAt(IReadOnlyList<string> values, int index) {
        return index < values.Count ? values[index] : string.Empty;
    }
}
