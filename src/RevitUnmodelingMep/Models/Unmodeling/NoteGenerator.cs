using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

using RevitUnmodelingMep.Models.Entities;

namespace RevitUnmodelingMep.Models.Unmodeling;

internal sealed class NoteGenerator {
    public string Create(
        string noteTemplate,
        IReadOnlyCollection<CalculationElementBase> calculationElements,
        double noteValue,
        RoundingPrecision precision) {

        string template = noteTemplate ?? string.Empty;
        if(string.IsNullOrEmpty(template)) {
            return string.Empty;
        }
        
        string FormatValue(double value) {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        NoteElement noteElement = BuildNoteElement(calculationElements, noteValue, precision);
        IReadOnlyList<string> tokenNames = NoteElement.GetTokenNames();
        Dictionary<string, string> tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach(string tokenName in tokenNames) {
            if(string.IsNullOrWhiteSpace(tokenName)) {
                continue;
            }

            double? value = GetDoublePropertyValue(noteElement, tokenName);
            tokens[tokenName] = FormatValue(value ?? 0);
        }
        string result = template;
        foreach(var token in tokens) {
            string placeholder = "{" + token.Key + "}";
            if(result.Contains(placeholder)) {
                result = result.Replace(placeholder, token.Value);
            }
        }

        return result;
    }

    private static NoteElement BuildNoteElement(
        IReadOnlyCollection<CalculationElementBase> calculationElements,
        double noteValue,
        RoundingPrecision precision) {

        double stock = ResolveProjectStock(calculationElements);
        var areas = calculationElements.Select(r => GetDoublePropertyValue(r, "Area_m2") ?? 0).ToList();
        var lengthsMm = calculationElements.Select(r => GetDoublePropertyValue(r, "Length_mm") ?? 0).ToList();
        var lengthsM = calculationElements.Select(r => GetDoublePropertyValue(r, "Length_m") ?? 0).ToList();

        return new NoteElement {
            SumArea_m2 = CalculationTotals.SumAndRoundUp(areas, precision),
            SumLength_mm = CalculationTotals.SumAndRoundUp(lengthsMm, precision),
            SumLength_m = CalculationTotals.SumAndRoundUp(lengthsM, precision),
            Count = calculationElements.Count,
            SumAreaWithStock_m2 = CalculationTotals.SumAndRoundUp(areas.Select(value => value * stock), precision),
            SumLengthWithStock_mm = CalculationTotals.SumAndRoundUp(lengthsMm.Select(value => value * stock), precision),
            SumLengthWithStock_m = CalculationTotals.SumAndRoundUp(lengthsM.Select(value => value * stock), precision),
            NoteValue = noteValue
        };
    }

    private static double ResolveProjectStock(IReadOnlyCollection<CalculationElementBase> calculationElements) {
        if(calculationElements == null || calculationElements.Count == 0) {
            return 1;
        }

        CalculationElementBase first = calculationElements.FirstOrDefault();
        double? stock = GetDoublePropertyValue(first, "ProjectStock");
        if(!stock.HasValue || stock.Value <= 0) {
            return 1;
        }

        return stock.Value;
    }

    private static double? GetDoublePropertyValue(object instance, string propertyName) {
        if(instance == null || string.IsNullOrWhiteSpace(propertyName)) {
            return null;
        }

        var property = instance.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
        if(property == null || !property.CanRead) {
            return null;
        }

        object value = property.GetValue(instance);
        return value switch {
            null => null,
            double d => d,
            float f => f,
            int i => i,
            long l => l,
            _ => null
        };
    }
}

