
using Autodesk.Revit.DB;

using dosymep.Revit;


namespace RevitClashDetective.Models.Value;
internal class StringParamValue : ParamValue<string> {
    public StringParamValue() {

    }

    public StringParamValue(string value, string stringValue) : base(value, stringValue) {

    }

    public StringParamValue(string value) : base(value) {

    }

    public override void SetParamValue(Element element, string paramName) {
        if(element.IsExistsParam(paramName)) {
            element.SetParamValue(paramName, TValue);
        }
    }
}
