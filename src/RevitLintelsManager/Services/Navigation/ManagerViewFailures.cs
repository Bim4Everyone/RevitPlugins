using Autodesk.Revit.DB;

namespace RevitLintelsManager.Services.Navigation;

// Ошибки создания или настройки вида откатываются без диалога исправления модели.
internal sealed class ManagerViewFailures : IFailuresPreprocessor {
    /// <inheritdoc />
    public FailureProcessingResult PreprocessFailures(FailuresAccessor failures) {
        return failures.GetSeverity() >= FailureSeverity.Error
            ? FailureProcessingResult.ProceedWithRollBack
            : FailureProcessingResult.Continue;
    }
}
