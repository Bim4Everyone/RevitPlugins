using System;

using Autodesk.Revit.DB;

using dosymep.Revit;

using RevitFinishing.Services;

namespace RevitFinishing.Models.Finishing;
internal class FinishingWallFactory(
    ParamCalculationService paramService,
    FinishingBaseboardFactory baseboardFactory,
    FinishingCeilingFactory ceilingFactory) : IFinishingFactory {
    private readonly ParamCalculationService _paramService = paramService;
    private readonly FinishingBaseboardFactory _baseboardFactory = baseboardFactory;
    private readonly FinishingCeilingFactory _ceilingFactory = ceilingFactory;

    /// <summary>Назначает стене одну роль в расчёте по имени её типоразмера.</summary>
    public FinishingElement Create(Element element) {
        string typeName = element.HasElementType() ? element.GetElementType().Name : string.Empty;
        if(typeName.IndexOf("плинтус", StringComparison.OrdinalIgnoreCase) >= 0) {
            return _baseboardFactory.Create(element);
        }

        if(typeName.IndexOf("потолок", StringComparison.OrdinalIgnoreCase) >= 0) {
            return _ceilingFactory.Create(element);
        }

        return new FinishingWall(element, _paramService);
    }
}
