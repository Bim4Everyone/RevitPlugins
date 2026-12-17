using System;
using System.Collections.Generic;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;

using RevitSpatialDiagnostics.Models;

using Point = System.Windows.Point;

namespace RevitSpatialDiagnostics.Services.Graphics;

/// <summary>Одна порция геометрии DirectContext3D с локальными индексами и цветом в вершинах.</summary>
internal sealed class PlanBatch : IDisposable {
    public const int Limit = 4096;
    private const VertexFormatBits Format = VertexFormatBits.PositionColored;
    private readonly VertexBuffer _vertices;
    private readonly IndexBuffer _indices;
    private readonly VertexFormat _format;
    private readonly EffectInstance _effect;
    private readonly int _count;

    /// <summary>Создаёт ресурсы только в контексте вызова RenderScene.</summary>
    public PlanBatch(IReadOnlyList<PlanTriangle> triangles, int start, Point origin) {
        _count = Math.Min(Limit, triangles.Count - start);
        int floats = _count * 3 * VertexPositionColored.GetSizeInFloats();
        int shorts = _count * IndexTriangle.GetSizeInShortInts();
        try {
            _vertices = new VertexBuffer(floats);
            _indices = new IndexBuffer(shorts);
            _format = new VertexFormat(Format);
            _effect = new EffectInstance(Format);
            WriteVertices(triangles, start, origin, floats);
            WriteIndices(shorts);
        } catch {
            Dispose();
            throw;
        }
    }

    /// <summary>После сброса графического устройства буферы нужно заполнить заново.</summary>
    public bool IsValid() {
        return _vertices.IsValid() && _indices.IsValid() && _format.IsValid() && _effect.IsValid();
    }

    /// <summary>Передаёт треугольники Revit без повторного чтения или пересчёта границы.</summary>
    public void Submit() {
        DrawContext.FlushBuffer(
            _vertices,
            _count * 3,
            _indices,
            _count * 3,
            _format,
            _effect,
            PrimitiveType.TriangleList,
            0,
            _count);
    }

    /// <inheritdoc />
    public void Dispose() {
        _effect?.Dispose();
        _format?.Dispose();
        _indices?.Dispose();
        _vertices?.Dispose();
    }

    // Приводит координаты к началу комнаты до преобразования double в float в графическом буфере.
    private void WriteVertices(IReadOnlyList<PlanTriangle> triangles, int start, Point origin, int size) {
        _vertices.Map(size);
        try {
            using var stream = _vertices.GetVertexStreamPositionColored();
            using var palette = new PlanPalette();
            for(int i = start; i < start + _count; i++) {
                var triangle = triangles[i];
                var color = palette.GetColor(triangle.Ink);
                double height = (int) triangle.Ink * PlanScene.LayerStep;
                AddVertex(stream, triangle.A - origin, height, color);
                AddVertex(stream, triangle.B - origin, height, color);
                AddVertex(stream, triangle.C - origin, height, color);
            }
        } finally {
            _vertices.Unmap();
        }
    }

    // Записывает одну вершину, не удерживая обёртку Revit после копирования.
    private static void AddVertex(
        VertexStreamPositionColored stream,
        System.Windows.Vector xy,
        double height,
        ColorWithTransparency color) {
        var point = new XYZ(xy.X, xy.Y, height);
        using var vertex = new VertexPositionColored(point, color);
        stream.AddVertex(vertex);
    }

    // В каждой порции индексы начинаются с нуля и умещаются в короткое целое.
    private void WriteIndices(int size) {
        _indices.Map(size);
        try {
            using var stream = _indices.GetIndexStreamTriangle();
            for(int i = 0; i < _count * 3; i += 3) {
                using var triangle = new IndexTriangle(i, i + 1, i + 2);
                stream.AddTriangle(triangle);
            }
        } finally {
            _indices.Unmap();
        }
    }
}
