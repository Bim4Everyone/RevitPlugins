using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using RevitClashDetective.Models.Extensions;

namespace RevitClashDetective.ViewModels.Navigator;

/// <summary>
/// Значения дополнительных параметров обоих элементов коллизии
/// </summary>
internal class ClashElementParams {
    /// <param name="paramNames">Названия параметров</param>
    /// <param name="firstElement">Первый элемент или null, если его нет</param>
    /// <param name="secondElement">Второй элемент или null, если его нет</param>
    public ClashElementParams(string[] paramNames, Element firstElement, Element secondElement) {
        if(paramNames is null) {
            throw new ArgumentNullException(nameof(paramNames));
        }

        FirstValues = GetValues(paramNames, firstElement);
        SecondValues = GetValues(paramNames, secondElement);
        Rows = paramNames
            .Select((name, i) => new ElementParamViewModel(name, FirstValues[i], SecondValues[i]))
            .ToArray();
    }

    public IReadOnlyList<string> FirstValues { get; }

    public IReadOnlyList<string> SecondValues { get; }

    public IReadOnlyList<ElementParamViewModel> Rows { get; }

    private string[] GetValues(string[] paramNames, Element element) {
        return paramNames
            .Select(name => element is null ? string.Empty : GetValue(element, name))
            .ToArray();
    }

    private string GetValue(Element element, string name) {
        var parameter = element.GetParameters(name).FirstOrDefault();
        if(parameter?.StorageType == StorageType.Double) {
            return parameter.AsValueString() ?? string.Empty;
        }
        return Convert.ToString(element.GetParamValueAsString(name)) ?? string.Empty;
    }
}
