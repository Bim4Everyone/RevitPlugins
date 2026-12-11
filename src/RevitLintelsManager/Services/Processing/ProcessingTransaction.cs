using System;
using System.Threading;

using Autodesk.Revit.DB;
using Autodesk.Revit.Exceptions;

using dosymep.Revit;
using dosymep.SimpleServices;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Struct;

using InvalidOperationException = System.InvalidOperationException;
using OperationCanceledException = System.OperationCanceledException;

namespace RevitLintelsManager.Services.Processing;

/// <summary>Владеет транзакцией одного назначения до известного конечного статуса.</summary>
internal sealed class ProcessingTransaction(
    ProcessingOperation operation,
    Transaction transaction,
    ILocalizationService localization) {
    private readonly ManagerFailuresPreprocessor _failures = new(localization);
    private string _installedLintelUniqueId;
    private bool _rollbackRequested;
    private ProcessingStatus _rollbackStatus = ProcessingStatus.Failed;

    /// <summary>Откладывает закрытие внешней группы до окончания failure processing.</summary>
    public void AfterFinalization(Action finish) {
        _failures.AfterFinalization(finish);
    }

    /// <summary>Выполняет изменение, регенерацию и проверку до единственного Commit.</summary>
    public ProcessingResult Run(
        ProcessingTarget target,
        ProcessingAction action,
        CancellationToken token,
        Func<bool> isCurrent) {
        ProcessingResult result;
        try {
            var start = transaction.BIMStart(localization.GetLocalizedString("Processing.Transaction"));
            if(start != TransactionStatus.Started) {
                result = End(start, ProcessingStatus.Fatal);
            } else {
                if(action.ChangesFixation) {
                    _failures.FixationGroupMessage = localization.GetLocalizedString("Processing.FixationGroup");
                }

                var options = transaction.GetFailureHandlingOptions();
                options.SetClearAfterRollback(true)
                    .SetForcedModalHandling(true)
                    .SetFailuresPreprocessor(_failures)
                    .SetTransactionFinalizer(_failures);
                transaction.SetFailureHandlingOptions(options);
                if(!target.Document.IsModifiable) {
                    throw new InvalidOperationException(localization.GetLocalizedString("Processing.DocumentReadOnly"));
                }

                token.ThrowIfCancellationRequested();
                if(!isCurrent()) {
                    throw new OperationCanceledException(localization.GetLocalizedString("Processing.StaleOrCanceled"));
                }

                if(!action.ChangesFixation
                   && target.Lintel is { Pinned: true } lintel) {
                    lintel.Pinned = false;
                }

                action.Apply(target, token);
                token.ThrowIfCancellationRequested();
                target.Document.Regenerate();
                action.Verify(target);
                _installedLintelUniqueId = target.InstalledLintel?.UniqueId;
                token.ThrowIfCancellationRequested();
                result = isCurrent()
                    ? End(transaction.Commit(), ProcessingStatus.Failed)
                    : Abort(ProcessingStatus.Canceled, localization.GetLocalizedString("Processing.StaleOrCanceled"));
            }
        } catch(Exception error) {
            var status = error switch {
                RegenerationFailedException or InternalException or ModificationForbiddenException => ProcessingStatus
                    .Fatal,
                OperationCanceledException or Autodesk.Revit.Exceptions.OperationCanceledException => ProcessingStatus
                    .Canceled,
                _ => ProcessingStatus.Failed
            };
            _failures.UserMessage ??= error.Message;
            result = Abort(status, error.ToString());
        }

        return Release(result);
    }

    /// <summary>Проверяет состояние после возврата finalizer в следующем разрешённом контексте.</summary>
    public ProcessingResult FinishPending() {
        if(!_failures.FinalStatus.HasValue) {
            return new ProcessingResult(operation, ProcessingStatus.Pending, _failures.Diagnostics);
        }

        try {
            return Release(End(_failures.FinalStatus.Value, _rollbackStatus));
        } catch(Exception error) {
            _failures.Diagnostics.Add(error.ToString());
            return Release(
                new ProcessingResult(
                    operation,
                    ProcessingStatus.Fatal,
                    _failures.Diagnostics,
                    userMessage: error.Message));
        }
    }

    // При неопределённом исходе освобождения закрывает дальнейшую запись этой сессии.
    private ProcessingResult Release(ProcessingResult result) {
        if(result.Status != ProcessingStatus.Pending) {
            try {
                transaction.Dispose();
            } catch(Exception error) {
                _failures.Diagnostics.Add(error.ToString());
                return new ProcessingResult(
                    operation,
                    ProcessingStatus.Fatal,
                    _failures.Diagnostics,
                    userMessage: error.Message);
            }
        }

        return result;
    }

    // Сохраняет обе причины, если после ошибки не удалось завершить и сам откат.
    private ProcessingResult Abort(ProcessingStatus status, string reason) {
        _rollbackRequested = true;
        _failures.Diagnostics.Add(reason);
        try {
            var current = transaction.GetStatus();
            if(current == TransactionStatus.Committed) {
                return End(current, ProcessingStatus.Fatal);
            }

            if(current == TransactionStatus.Started) {
                current = transaction.RollBack();
            }

            return End(current, status);
        } catch(Exception rollbackError) {
            _failures.Diagnostics.Add(rollbackError.ToString());
            return new ProcessingResult(
                operation,
                ProcessingStatus.Fatal,
                _failures.Diagnostics,
                userMessage: rollbackError.Message);
        }
    }

    // До терминального статуса ресурсы остаются у объекта операции. Pending останавливает весь запуск.
    private ProcessingResult End(TransactionStatus reported, ProcessingStatus rollbackStatus) {
        _rollbackStatus = rollbackStatus;
        var actual = transaction.GetStatus();
        ProcessingStatus status;
        if(reported == TransactionStatus.Pending
           || actual == TransactionStatus.Pending) {
            status = ProcessingStatus.Pending;
        } else if(_failures.IsFatal
                  || rollbackStatus == ProcessingStatus.Fatal
                  || actual != reported
                  || (_rollbackRequested
                      && actual == TransactionStatus.Committed)) {
            status = ProcessingStatus.Fatal;
        } else {
            status = actual switch {
                TransactionStatus.Committed => ProcessingStatus.Succeeded,
                TransactionStatus.RolledBack => rollbackStatus,
                _ => ProcessingStatus.Fatal
            };
        }

        if(status != ProcessingStatus.Succeeded) {
            _failures.Diagnostics.Add(
                localization.GetLocalizedString(
                    "Processing.TransactionStatus",
                    localization.GetLocalizedString($"Processing.TransactionStatus.{reported}"),
                    localization.GetLocalizedString($"Processing.TransactionStatus.{actual}")));
        }

        return new ProcessingResult(
            operation,
            status,
            _failures.Diagnostics,
            status == ProcessingStatus.Succeeded
                ? _installedLintelUniqueId
                : null,
            _failures.UserMessage);
    }
}
