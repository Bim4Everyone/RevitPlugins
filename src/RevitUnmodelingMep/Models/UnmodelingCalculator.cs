using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.SimpleServices;

using RevitUnmodelingMep.Models.Entities;
using RevitUnmodelingMep.Models.Unmodeling;
using RevitUnmodelingMep.ViewModels;

namespace RevitUnmodelingMep.Models;

internal class UnmodelingCalculator {
    private readonly DraftRowsBuilder _draftRowsBuilder;
    private readonly VisSettingsStorage _settingsStorage;
    private readonly CalculationElementFactory _calculationElementFactory;
    private readonly FormulaEvaluator _formulaEvaluator;
    private readonly NoteGenerator _noteGenerator;

    public UnmodelingCalculator(
        Document doc,
        VisSettingsStorage settingsStorage,
        ILocalizationService localizationService,
        IMessageBoxService messageBoxService) {
        _settingsStorage = settingsStorage;
        var projectStockProvider = new ProjectStockProvider(doc);
        _calculationElementFactory = new CalculationElementFactory(doc, projectStockProvider);
        _draftRowsBuilder = new DraftRowsBuilder(
            doc,
            _calculationElementFactory,
            new PlaceholderReplacer(),
            new FormulaEvaluator(localizationService, messageBoxService));
        _formulaEvaluator = new FormulaEvaluator(localizationService, messageBoxService);
        _noteGenerator = new NoteGenerator();
    }

    public List<NewRowElement> GetElementsToGenerate(ConsumableTypeItem config) {
        Dictionary<string, List<NewRowElement>> rowsByKey = _draftRowsBuilder.Build(
            config,
            null,
            _settingsStorage.GetUnmodelingSettings()?.UnmodelingSettings?.IncludeSmr ?? true);
        return rowsByKey.Values
            .Select(rows => CreateFinalRow(rows, config))
            .ToList();
    }

    public List<NewRowElement> GetElementsToGenerate(ConsumableTypeItem config, UnmodelingCalcCache cache) {
        Dictionary<string, List<NewRowElement>> rowsByKey = _draftRowsBuilder.Build(
            config,
            cache,
            _settingsStorage.GetUnmodelingSettings()?.UnmodelingSettings?.IncludeSmr ?? true);
        return rowsByKey.Values
            .Select(rows => CreateFinalRow(rows, config))
            .ToList();
    }

    private NewRowElement CreateFinalRow(IReadOnlyList<NewRowElement> draftRows, ConsumableTypeItem config) {
        if(draftRows == null || draftRows.Count == 0) {
            return new NewRowElement();
        }

        List<CalculationElementBase> calculationElements = new List<CalculationElementBase>(draftRows.Count);
        foreach(NewRowElement draftRow in draftRows) {
            CalculationElementBase calcElement =
                draftRow.CalculationElement ?? _calculationElementFactory.Create(draftRow.Element);

            draftRow.CalculationElement = calcElement;
            draftRow.Number = Math.Round(_formulaEvaluator.Evaluate(config.Formula, calcElement), 2);
            draftRow.NoteValue = string.IsNullOrWhiteSpace(config.NoteValue)
                ? 0
                : Math.Round(_formulaEvaluator.Evaluate(config.NoteValue, calcElement), 2);
            calculationElements.Add(calcElement);
        }

        NewRowElement baseRow = draftRows[0];
        double totalNumber = draftRows.Sum(r => r.Number);
        double totalNoteValue = draftRows.Sum(r => r.NoteValue);

        totalNumber = Math.Round(totalNumber, 2);
        totalNoteValue = Math.Round(totalNoteValue, 2);
        if(config.RoundUpTotal) {
            totalNumber = System.Math.Ceiling(totalNumber);
        }
        if(config.RoundUpNoteTotal) {
            totalNoteValue = System.Math.Ceiling(totalNoteValue);
        }

        string finalDescription = $"{baseRow.Description}_{baseRow.Element.Id.ToString()}";

        return new NewRowElement {
            Element = baseRow.Element,
            CreatedPhaseId = baseRow.CreatedPhaseId,
            DemolishedPhaseId = baseRow.DemolishedPhaseId,
            Group = baseRow.Group,
            SmrBlock = baseRow.SmrBlock,
            SmrSection = baseRow.SmrSection,
            SmrFloor = baseRow.SmrFloor,
            SmrFloorCurrency = baseRow.SmrFloorCurrency,
            Name = baseRow.Name,
            Code = baseRow.Code,
            Mark = baseRow.Mark,
            Maker = baseRow.Maker,
            Unit = baseRow.Unit,
            Number = totalNumber,
            NoteValue = totalNoteValue,
            System = baseRow.System,
            Function = baseRow.Function,
            Description = baseRow.Description,
            Mass = baseRow.Mass,
            Note = _noteGenerator.Create(config.Note, calculationElements, totalNoteValue)
        };
    }
}
