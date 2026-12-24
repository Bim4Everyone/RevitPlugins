using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.SharedParams;

using RevitFinishing.Models.Finishing;

namespace RevitFinishing.Models;

internal class KeyFinishingType(Element keyScheduleValue) {
    public string Name { get; } = keyScheduleValue.Name;
    public Element Element { get; } = keyScheduleValue;
    public int NumberOfFloors { get; } = CountValues(keyScheduleValue, FinishingTypeParameters.Floors);
    public int NumberOfCeilings { get; } = CountValues(keyScheduleValue, FinishingTypeParameters.Ceilings);
    public int NumberOfWalls { get; } = CountValues(keyScheduleValue, FinishingTypeParameters.Walls);
    public int NumberOfBaseboards { get; } = CountValues(keyScheduleValue, FinishingTypeParameters.Baseboards);

    // Для сверки количества учитывает только заполненные параметры уже проверенной строки.
    private static int CountValues(Element row, IEnumerable<SharedParam> parameters) {
        return parameters.Count(parameter => row.GetParam(parameter).HasValue);
    }
}
