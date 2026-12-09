using System;
using System.Collections.Generic;

using Autodesk.Revit.DB;

using dosymep.SimpleServices;

namespace RevitLintelsManager.Services.Processing;

/// <summary>Собирает причины сбоев Revit и требует отката при неразрешённой ошибке.</summary>
internal sealed class ManagerFailuresPreprocessor(ILocalizationService localization)
    : IFailuresPreprocessor, ITransactionFinalizer {
    private Action _afterFinalization;

    public List<string> Diagnostics { get; } = [];
    public bool IsFatal { get; private set; }
    public string UserMessage { get; set; }
    public string FixationGroupMessage { get; set; }
    public TransactionStatus? FinalStatus { get; private set; }

    /// <inheritdoc />
    public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor) {
        var severity = accessor.GetSeverity();
        IsFatal |= severity >= FailureSeverity.DocumentCorruption;
        bool groupRestriction = false;
        foreach(var failure in accessor.GetFailureMessages()) {
            var failureId = failure.GetFailureDefinitionId().Guid;
            var failureSeverity = failure.GetSeverity();
            string description = failure.GetDescriptionText();
            if(FixationGroupMessage is not null
               && (failureId == BuiltInFailures.GroupFailures.AtomViolationWhenOnePlaceInstance.Guid
                   || failureId == BuiltInFailures.GroupFailures.AtomViolationWhenMultiPlacedInstances.Guid)) {
                groupRestriction = true;
                UserMessage ??= FixationGroupMessage;
            } else if(failureSeverity >= FailureSeverity.Error) {
                UserMessage ??= description;
            }

            string severityText = localization.GetLocalizedString($"Processing.FailureSeverity.{failureSeverity}");
            Diagnostics.Add(
                localization.GetLocalizedString(
                    "Processing.NativeFailureLog",
                    severityText,
                    failureId,
                    description));
        }

        return groupRestriction || severity >= FailureSeverity.Error
            ? FailureProcessingResult.ProceedWithRollBack
            : FailureProcessingResult.Continue;
    }

    /// <inheritdoc />
    public void OnCommitted(Document document, string name) {
        Finish(TransactionStatus.Committed);
    }

    /// <inheritdoc />
    public void OnRolledBack(Document document, string name) {
        Finish(TransactionStatus.RolledBack);
    }

    /// <summary>Передаёт аварийное завершение группы нативному finalizer ожидающей транзакции.</summary>
    public void AfterFinalization(Action finish) {
        if(FinalStatus.HasValue) {
            finish();
        } else {
            _afterFinalization = finish;
        }
    }

    // Освобождает ссылку на владельца до вызова, исключая повторное завершение.
    private void Finish(TransactionStatus status) {
        FinalStatus = status;
        var finish = _afterFinalization;
        _afterFinalization = null;
        finish?.Invoke();
    }
}
