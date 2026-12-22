using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

namespace RevitFinishing.Models.Finishing;
internal class FinishingInProject {
    private readonly FinishingWallFactory _wallFactory;
    private readonly FinishingFloorFactory _floorFactory;
    private readonly FinishingCeilingFactory _ceilingFactory;
    private readonly FinishingBaseboardFactory _baseboardFactory;

    private IReadOnlyCollection<FinishingElement> _phaseFinishing = [];

    public FinishingInProject(FinishingWallFactory wallFactory,
                              FinishingFloorFactory floorFactory,
                              FinishingCeilingFactory ceilingFactory,
                              FinishingBaseboardFactory baseboardFactory) {
        _wallFactory = wallFactory;
        _floorFactory = floorFactory;
        _ceilingFactory = ceilingFactory;
        _baseboardFactory = baseboardFactory;
    }

    public IReadOnlyCollection<FinishingElement> AllFinishing { get; private set; } = [];

    /// <summary>Загружает экземпляры стадии один раз и возвращает их уникальные типоразмеры.</summary>
    public IReadOnlyCollection<ElementType> LoadFinishingTypes(RevitRepository revitRepository, Phase phase) {
        IEnumerable<FinishingElement> walls = revitRepository
            .GetFinishingElementsOnPhase(FinishingCategory.Walls, _wallFactory, phase);
        IEnumerable<FinishingElement> floors = revitRepository
            .GetFinishingElementsOnPhase(FinishingCategory.Floors, _floorFactory, phase);
        IEnumerable<FinishingElement> ceilings = revitRepository
            .GetFinishingElementsOnPhase(FinishingCategory.Ceilings, _ceilingFactory, phase);
        IEnumerable<FinishingElement> baseboards = revitRepository
            .GetFinishingElementsOnPhase(FinishingCategory.Baseboards, _baseboardFactory, phase);

        _phaseFinishing = walls
            .Concat(baseboards)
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
