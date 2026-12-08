using System;

namespace RevitLintelsManager.Enum;

/// <summary>Концы существующего семейства, подтверждённые в примыкающей стене вне перечня ЖБ.</summary>
[Flags]
internal enum RetainedLintelEnds {
    None = 0,
    Left = 1,
    Right = 2
}
