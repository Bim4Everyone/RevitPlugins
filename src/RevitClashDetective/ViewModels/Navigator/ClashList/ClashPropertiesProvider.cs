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

        List<ClashPropertyViewModel> properties = [
            Create(ClashPropertyGroup.Clash, nameof(IClashViewModel.ClashName), c => c.ClashName, true),
            Create(ClashPropertyGroup.Clash,
                nameof(IClashViewModel.ClashStatus),
                c => c.ClashStatusName,
                true,
                nameof(IClashViewModel.ClashStatusName)),
            Create(ClashPropertyGroup.Clash,
                nameof(IClashViewModel.Comments),
                c => c.Comments.Count,
                false,
                $"{nameof(IClashViewModel.Comments)}.Count"),
            Create(ClashPropertyGroup.Clash,
                nameof(IClashViewModel.IntersectionVolume),
                c => c.IntersectionVolume,
                false),
            Create(ClashPropertyGroup.Clash,
                nameof(IClashViewModel.FirstElementIntersectionPercentage),
                c => c.FirstElementIntersectionPercentage,
                false),
            Create(ClashPropertyGroup.Clash,
                nameof(IClashViewModel.SecondElementIntersectionPercentage),
                c => c.SecondElementIntersectionPercentage,
                false)
        ];

        List<ClashPropertyViewModel> firstElement = [
            Create(ClashPropertyGroup.FirstElement,
                nameof(IClashViewModel.FirstId),
                c => c.FirstIdValue,
                true,
                nameof(IClashViewModel.FirstIdValue)),
            Create(ClashPropertyGroup.FirstElement, nameof(IClashViewModel.FirstCategory), c => c.FirstCategory, true),
            Create(ClashPropertyGroup.FirstElement,
                nameof(IClashViewModel.FirstFamilyName),
                c => c.FirstFamilyName,
                true),
            Create(ClashPropertyGroup.FirstElement, nameof(IClashViewModel.FirstTypeName), c => c.FirstTypeName, true),
            Create(ClashPropertyGroup.FirstElement, nameof(IClashViewModel.FirstLevel), c => c.FirstLevel, true),
            Create(ClashPropertyGroup.FirstElement,
                nameof(IClashViewModel.FirstDocumentName),
                c => c.FirstDocumentName,
                true),
            Create(ClashPropertyGroup.FirstElement,
                nameof(IClashViewModel.FirstElementVolume),
                c => c.FirstElementVolume,
                false)
        ];
        firstElement.AddRange(CreateParams(ClashPropertyGroup.FirstElement, paramNames));
        List<ClashPropertyViewModel> secondElement = [
            Create(ClashPropertyGroup.SecondElement,
                nameof(IClashViewModel.SecondId),
                c => c.SecondIdValue,
                true,
                nameof(IClashViewModel.SecondIdValue)),
            Create(ClashPropertyGroup.SecondElement,
                nameof(IClashViewModel.SecondCategory),
                c => c.SecondCategory,
                true),
            Create(ClashPropertyGroup.SecondElement,
                nameof(IClashViewModel.SecondFamilyName),
                c => c.SecondFamilyName,
                true),
            Create(ClashPropertyGroup.SecondElement,
                nameof(IClashViewModel.SecondTypeName),
                c => c.SecondTypeName,
                true),
            Create(ClashPropertyGroup.SecondElement, nameof(IClashViewModel.SecondLevel), c => c.SecondLevel, true),
            Create(ClashPropertyGroup.SecondElement,
                nameof(IClashViewModel.SecondDocumentName),
                c => c.SecondDocumentName,
                true),
            Create(ClashPropertyGroup.SecondElement,
                nameof(IClashViewModel.SecondElementVolume),
                c => c.SecondElementVolume,
                false)
        ];
        secondElement.AddRange(CreateParams(ClashPropertyGroup.SecondElement, paramNames));
        foreach(var pair in firstElement.Zip(secondElement, (first, second) => (First: first, Second: second))) {
            properties.Add(pair.First);
            properties.Add(pair.Second);
        }
        return properties;
    }

    private ClashPropertyViewModel Create(
        ClashPropertyGroup group,
        string key,
        Func<IClashViewModel, object> getValue,
        bool canGroup,
        string propertyPath = null) {
        return new ClashPropertyViewModel(
            key,
            _localization.GetLocalizedString($"ClashProperty.{key}"),
            GetGroupName(group),
            group,
            propertyPath ?? key,
            getValue,
            canGroup,
            false);
    }

    private IEnumerable<ClashPropertyViewModel> CreateParams(ClashPropertyGroup group, string[] paramNames) {
        bool first = group == ClashPropertyGroup.FirstElement;
        string valuesName = first
            ? nameof(IClashViewModel.FirstElementParamValues)
            : nameof(IClashViewModel.SecondElementParamValues);
        for(int i = 0; i < paramNames.Length; i++) {
            int index = i;
            yield return new ClashPropertyViewModel(
                $"{(first ? "FirstParam" : "SecondParam")}:{paramNames[i]}",
                $"{paramNames[i]} {(first ? 1 : 2)}",
                GetGroupName(group),
                group,
                $"{valuesName}[{index}]",
                c => GetValueAt(first ? c.FirstElementParamValues : c.SecondElementParamValues, index),
                true,
                true);
        }
    }

    private string GetValueAt(IReadOnlyList<string> values, int index) {
        return index < values.Count ? values[index] : string.Empty;
    }

    private string GetGroupName(ClashPropertyGroup group) {
        return _localization.GetLocalizedString($"{nameof(ClashPropertyGroup)}.{group}");
    }
}
