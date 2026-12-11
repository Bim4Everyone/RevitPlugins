
using Autodesk.Revit.DB;

using dosymep.Revit;


namespace RevitClashDetective.Models.Value;
internal class DoubleParamValue : ParamValue<double> {
    public DoubleParamValue() {

    }
    public DoubleParamValue(double value, string stringValue) : base(value, stringValue) { }

    public DoubleParamValue(double value) : base(value) { }

    public override void SetParamValue(Element element, string paramName) {
        if(element.IsExistsParam(paramName)) {
            element.SetParamValue(paramName, TValue);
        }
    }
}
