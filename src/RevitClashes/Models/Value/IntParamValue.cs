
using Autodesk.Revit.DB;

using dosymep.Revit;


namespace RevitClashDetective.Models.Value;
internal class IntParamValue : ParamValue<int> {
    public IntParamValue() {

    }

    public IntParamValue(int value, string stringValue) : base(value, stringValue) {

    }

    public IntParamValue(int value) : base(value) {

    }

    public override void SetParamValue(Element element, string paramName) {
        if(element.IsExistsParam(paramName)) {
            element.SetParamValue(paramName, TValue);
        }
    }
}
