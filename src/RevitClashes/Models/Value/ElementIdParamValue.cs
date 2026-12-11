using System;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Revit;

using pyRevitLabs.Json;


namespace RevitClashDetective.Models.Value;
/// <summary>
/// Параметр с типом значений ElementId. Например: "Уровень", "Типоразмер из семейства" и т.п.
/// </summary>
internal class ElementIdParamValue : ParamValue<string> {

    public ElementIdParamValue() : base() {

    }

    [JsonConstructor]
    public ElementIdParamValue(string value, string stringValue) : base(value, stringValue) { }



    public override void SetParamValue(Element element, string paramName) {
        if(element.IsExistsParam(paramName)) {
            element.SetParamValue(paramName, TValue);
        }
    }
}
