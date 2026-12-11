using System;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Геометрическая привязка и направление стороны, обозначенной левой в семействе.</summary>
internal sealed class LintelTarget(AlignmentPlanes planes, int familyLeftSign) {
    public AlignmentPlanes Planes { get; } = planes;
    public int FamilyLeftSign { get; } = familyLeftSign;

    public BearingSide FamilyLeftAtTarget =>
        FamilyLeftSign < 0
            ? BearingSide.Left
            : BearingSide.Right;

    /// <summary>Разрешает физическую сторону для левого параметра при известном преобразовании экземпляра.</summary>
    public BearingSide? GetPhysicalLeft(AlignmentPlanes placement) {
        if(placement is null) {
            return null;
        }

        double x = Dot(placement.CenterNormal, Planes.CenterNormal);
        double z = Dot(placement.HeightNormal, Planes.HeightNormal);
        double limit = Math.Cos(PluginConfig.SystemPluginConfig.MatchAngleToleranceDegrees * Math.PI / 180)
                       - PluginConfig.SystemPluginConfig.CoordinateRoundoffFactor;
        if(!IsParallel(Math.Abs(x), limit)
           || !IsParallel(z, limit)) {
            return null;
        }

        // BasisX включает результат отражения и flips. Повторное применение флагов поменяло бы стороны дважды.
        return x * FamilyLeftSign < 0
            ? BearingSide.Left
            : BearingSide.Right;
    }

    // Проверяет сопоставимость направлений с учётом машинной погрешности скалярного произведения.
    private static bool IsParallel(double dot, double limit) {
        return dot >= limit && dot <= 1 + PluginConfig.SystemPluginConfig.CoordinateRoundoffFactor;
    }

    // Возвращает косинус угла между единичными направлениями.
    private static double Dot(GeometryPoint a, GeometryPoint b) {
        return a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    }
}
