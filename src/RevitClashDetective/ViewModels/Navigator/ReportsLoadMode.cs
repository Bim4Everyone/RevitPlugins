namespace RevitClashDetective.ViewModels.Navigator;

/// <summary>
/// Способ загрузки отчетов, названия которых совпадают с уже открытыми
/// </summary>
internal enum ReportsLoadMode {
    Merge,
    Replace,
    CopyAndRename
}
