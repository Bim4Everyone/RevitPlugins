using System;
using System.Collections.Generic;

using Autodesk.Revit.DB;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.Services.Graphics;

/// <summary>Кэш цветов Revit на время записи вершин одного буфера.</summary>
internal sealed class PlanPalette : IDisposable {
    private readonly Dictionary<PlanInk, ColorWithTransparency> _colors = [];

    /// <summary>Возвращает непрозрачный цвет из общей палитры.</summary>
    public ColorWithTransparency GetColor(PlanInk ink) {
        if(!_colors.TryGetValue(ink, out var color)) {
            var rgb = PlanColors.GetColor(ink);
            color = new ColorWithTransparency(rgb.R, rgb.G, rgb.B, 0);
            _colors.Add(ink, color);
        }

        return color;
    }

    /// <inheritdoc />
    public void Dispose() {
        foreach(var color in _colors.Values) {
            color.Dispose();
        }
    }
}
