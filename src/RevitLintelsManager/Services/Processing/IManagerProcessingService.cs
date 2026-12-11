using System;
using System.Threading;

using RevitLintelsManager.Models;

namespace RevitLintelsManager.Services.Processing;

internal interface IManagerProcessingService {
    /// <summary>В одном Execute обрабатывает подтверждённые назначения и объединяет сохранённые изменения.</summary>
    /// <param name="approved">Подтверждённый план исходной сессии.</param>
    /// <param name="token">Запрос отмены всей группы транзакций.</param>
    /// <param name="progress">Получатель количества обработанных строк.</param>
    /// <returns>Состояние пакета и результаты начатых операций после завершения группы.</returns>
    ProcessingBatchResult ExecuteBatch(
        ApprovedProcessingPlan approved,
        CancellationToken token,
        IProgress<int> progress);

    /// <summary>Подтверждает неизменяемый план до входа в изменяющий API-вызов.</summary>
    /// <param name="plan">Назначения текущего поколения менеджера.</param>
    /// <returns>Разрешение на этот план либо null при отказе, смене поколения или занятом сервисе.</returns>
    ApprovedProcessingPlan Confirm(ProcessingPlan plan);

    /// <summary>В разрешённом API-контексте освобождает транзакцию после её нативного finalizer.</summary>
    /// <returns>Текущий исход ожидающей операции либо null, если такой операции нет.</returns>
    ProcessingResult FinishPending();
}
