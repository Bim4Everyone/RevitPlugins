using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Autodesk.Revit.DB;

using dosymep.SimpleServices;

using RevitClashDetective.Models;
using RevitClashDetective.Models.ClashDetection;
using RevitClashDetective.Models.Clashes;
using RevitClashDetective.Models.Extensions;
using RevitClashDetective.Models.Interfaces;

namespace RevitClashDetective.Services;

internal sealed class ProgressClashDetector {
    private const int _progressBarStep = 100;
    private readonly RevitRepository _revitRepository;
    private readonly IEnumerable<IProvider> _mainDocProviders;
    private readonly IEnumerable<IProvider> _otherProviders;
    private readonly IProgressDialogFactory _progressDialogFactory;

    public ProgressClashDetector(
        RevitRepository revitRepository,
        IEnumerable<IProvider> mainDocProviders,
        IEnumerable<IProvider> otherProviders,
        IProgressDialogFactory progressDialogFactory) {
        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        _mainDocProviders = mainDocProviders ?? throw new ArgumentNullException(nameof(mainDocProviders));
        _otherProviders = otherProviders ?? throw new ArgumentNullException(nameof(otherProviders));
        _progressDialogFactory = progressDialogFactory
            ?? throw new ArgumentNullException(nameof(progressDialogFactory));
    }

    public List<ClashModel> FindClashes() {
        List<ClashModel> clashes = [];
        foreach(var mainProvider in _mainDocProviders) {
            foreach(var provider in _otherProviders) {
                clashes.AddRange(GetClashes(mainProvider, provider));
            }
        }

        clashes = clashes.Distinct().ToList();
        for(int i = 0; i < clashes.Count; i++) {
            clashes[i].Name = $"{ClashDetector.DefaultNamePrefix}{i + 1}";
        }
        return clashes;
    }

    private List<ClashModel> GetClashes(IProvider firstProvider, IProvider secondProvider) {
        List<Element> mainElements = firstProvider.GetElements();
        List<Element> secondElements = secondProvider.GetElements();
        if(mainElements.Count == 0) {
            return [];
        }

        using var progressDialog = _progressDialogFactory.CreateDialog();
        progressDialog.StepValue = _progressBarStep;
        progressDialog.DisplayTitleFormat = "Идёт расчёт... [{0}\\{1}]";
        var progress = progressDialog.CreateProgress();
        progressDialog.MaxValue = secondElements.Count;
        var cancellationToken = progressDialog.CreateCancellationToken();
        progressDialog.Show();

        List<ElementId> ids = mainElements.Select(item => item.Id).ToList();
        return GetClashes(firstProvider, secondProvider, ids, secondElements, progress, cancellationToken)
            .Distinct()
            .ToList();
    }

    private List<ClashModel> GetClashes(
        IProvider firstProvider,
        IProvider secondProvider,
        List<ElementId> ids,
        List<Element> secondElements,
        IProgress<int> progress,
        CancellationToken cancellationToken) {
        List<ClashModel> clashes = [];
        var resultTransform = firstProvider.MainTransform.GetTransitionMatrix(secondProvider.MainTransform);
        int count = 0;
        foreach(var element in secondElements) {
            cancellationToken.ThrowIfCancellationRequested();
            progress.Report(count);
            count++;

            var solids = secondProvider.GetSolids(element).ToArray();
            var notNullSolids = solids.Where(solid => solid != null);
            var closedSolids = notNullSolids.Where(item => !item.IsNotClosed())
                .Select(item => SolidUtils.CreateTransformed(item, resultTransform));
            var openSolids = notNullSolids.Where(item => item.IsNotClosed())
                .Select(item => SolidUtils.CreateTransformed(item, resultTransform));

            foreach(var solid in openSolids) {
                clashes.AddRange(GetElementClashesWithFilter(
                    firstProvider, secondProvider.MainTransform, ids, element, solid));
            }
            foreach(var solid in closedSolids) {
                clashes.AddRange(GetElementClashesWithIntersection(
                    firstProvider, secondProvider.MainTransform, ids, element, solid));
            }
        }
        return clashes;
    }

    private IEnumerable<ClashModel> GetElementClashesWithFilter(
        IProvider firstProvider,
        Transform secondTransform,
        List<ElementId> ids,
        Element element,
        Solid solid) {
        return new FilteredElementCollector(firstProvider.Doc, ids)
            .Excluding(new[] { element.Id })
            .WherePasses(new BoundingBoxIntersectsFilter(solid.GetOutline()))
            .WherePasses(new ElementIntersectsSolidFilter(solid))
            .Select(item => new ClashModel(
                _revitRepository,
                item,
                firstProvider.MainTransform,
                element,
                secondTransform));
    }

    private IEnumerable<ClashModel> GetElementClashesWithIntersection(
        IProvider firstProvider,
        Transform secondTransform,
        List<ElementId> ids,
        Element element,
        Solid solid) {
        return new FilteredElementCollector(firstProvider.Doc, ids)
            .Excluding(new[] { element.Id })
            .WherePasses(new BoundingBoxIntersectsFilter(solid.GetOutline()))
            .Where(item => HasSolidsIntersection(firstProvider, item, solid))
            .Select(item => new ClashModel(
                _revitRepository,
                item,
                firstProvider.MainTransform,
                element,
                secondTransform));
    }

    private bool HasSolidsIntersection(IProvider firstProvider, Element element, Solid solid) {
        foreach(var otherSolid in firstProvider.GetSolids(element)) {
            if(otherSolid != null && otherSolid.IsNotClosed()) {
                return new ElementIntersectsSolidFilter(solid).PassesFilter(element);
            }
            if(HasSolidIntersection(element, otherSolid, solid)) {
                return true;
            }
        }
        return false;
    }

    private bool HasSolidIntersection(Element element, Solid firstSolid, Solid secondSolid) {
        try {
            var intersection = BooleanOperationsUtils.ExecuteBooleanOperation(
                firstSolid,
                secondSolid,
                BooleanOperationsType.Intersect);
            return intersection.Volume > 0;
        } catch(Autodesk.Revit.Exceptions.InvalidOperationException) {
            return true;
        }
    }
}
