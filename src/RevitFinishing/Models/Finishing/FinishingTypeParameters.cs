using System.Collections.Generic;

using dosymep.Bim4Everyone.SharedParams;

namespace RevitFinishing.Models.Finishing;

/// <summary>Общий перечень для проверки, переноса параметров и сверки с ключевой спецификацией.</summary>
internal static class FinishingTypeParameters {
    public static IReadOnlyList<SharedParam> Floors { get; } = [
        SharedParamsConfig.Instance.FloorFinishingType1,
        SharedParamsConfig.Instance.FloorFinishingType2,
        SharedParamsConfig.Instance.FloorFinishingType3,
        SharedParamsConfig.Instance.FloorFinishingType4,
        SharedParamsConfig.Instance.FloorFinishingType5
    ];

    public static IReadOnlyList<SharedParam> Ceilings { get; } = [
        SharedParamsConfig.Instance.CeilingFinishingType1,
        SharedParamsConfig.Instance.CeilingFinishingType2,
        SharedParamsConfig.Instance.CeilingFinishingType3,
        SharedParamsConfig.Instance.CeilingFinishingType4,
        SharedParamsConfig.Instance.CeilingFinishingType5
    ];

    public static IReadOnlyList<SharedParam> Walls { get; } = [
        SharedParamsConfig.Instance.WallFinishingType1,
        SharedParamsConfig.Instance.WallFinishingType2,
        SharedParamsConfig.Instance.WallFinishingType3,
        SharedParamsConfig.Instance.WallFinishingType4,
        SharedParamsConfig.Instance.WallFinishingType5,
        SharedParamsConfig.Instance.WallFinishingType6,
        SharedParamsConfig.Instance.WallFinishingType7,
        SharedParamsConfig.Instance.WallFinishingType8,
        SharedParamsConfig.Instance.WallFinishingType9,
        SharedParamsConfig.Instance.WallFinishingType10
    ];

    public static IReadOnlyList<SharedParam> Baseboards { get; } = [
        SharedParamsConfig.Instance.BaseboardFinishingType1,
        SharedParamsConfig.Instance.BaseboardFinishingType2,
        SharedParamsConfig.Instance.BaseboardFinishingType3,
        SharedParamsConfig.Instance.BaseboardFinishingType4,
        SharedParamsConfig.Instance.BaseboardFinishingType5
    ];

    public static IReadOnlyList<SharedParam> All { get; } = [.. Floors, .. Ceilings, .. Walls, .. Baseboards];
}
