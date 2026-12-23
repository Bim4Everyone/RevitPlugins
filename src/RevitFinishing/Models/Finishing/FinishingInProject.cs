using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

namespace RevitFinishing.Models.Finishing;
internal class FinishingInProject {
    private readonly FinishingWallFactory _wallFactory;
    private readonly FinishingFloorFactory _floorFactory;
    private readonly FinishingCeilingFactory _ceilingFactory;

    private IReadOnlyCollection<FinishingElement> _phaseFinishing = [];

    public FinishingInProject(
        FinishingWallFactory wallFactory,
        FinishingFloorFactory floorFactory,
        FinishingCeilingFactory ceilingFactory) {
        _wallFactory = wallFactory;
        _floorFactory = floorFactory;
        _ceilingFactory = ceilingFactory;
    }

    public IReadOnlyCollection<FinishingElement> AllFinishing { get; private set; } = [];

    /// <summary>Загружает экземпляры стадии один раз и возвращает их уникальные типоразмеры.</summary>
    public IReadOnlyCollection<ElementType> LoadFinishingTypes(RevitRepository revitRepository, Phase phase) {
        var walls = revitRepository.GetFinishingElementsOnPhase(FinishingCategory.Walls, _wallFactory, phase);
        var floors = revitRepository.GetFinishingElementsOnPhase(FinishingCategory.Floors, _floorFactory, phase);
        var ceilings = revitRepository.GetFinishingElementsOnPhase(FinishingCategory.Ceilings, _ceilingFactory, phase);

        _phaseFinishing = walls
            .Concat(ceilings)
            .Concat(floors)
            .Where(item => item.RevitElementType != null)
            .ToList();
        AllFinishing = _phaseFinishing;
        return _phaseFinishing
            .Select(item => item.RevitElementType)
            .GroupBy(type => type.Id)
            .Select(group => group.First())
            .ToList();
    }

    /// <summary>Ограничивает проверки и расчёт экземплярами отмеченных типоразмеров.</summary>
    public void SelectTypes(IEnumerable<ElementId> typeIds) {
        var selectedIds = new HashSet<ElementId>(typeIds);
        AllFinishing = _phaseFinishing
            .Where(item => selectedIds.Contains(item.RevitElementType.Id))
            .ToList();
    }
}
