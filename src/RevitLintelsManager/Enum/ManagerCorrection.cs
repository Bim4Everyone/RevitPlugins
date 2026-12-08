using System;

namespace RevitLintelsManager.Enum;

/// <summary>Состав исправления для подписи одного действия.</summary>
[Flags]
internal enum ManagerCorrection {
    None = 0,
    Width = 1 << 0,
    Thickness = 1 << 1,
    Bearing = 1 << 2,
    Position = 1 << 3,
    Attachments = 1 << 4,
    Dimensions = Width | Thickness | Bearing
}
