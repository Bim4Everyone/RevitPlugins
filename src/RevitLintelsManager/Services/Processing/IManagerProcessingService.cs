using System;
using System.Collections.Generic;
using System.Threading;

using Autodesk.Revit.DB;

using RevitLintelsManager.Models;

namespace RevitLintelsManager.Services;

/// <summary>Краткоживущие данные проверенной пары только для синхронного вызова в API-контексте.</summary>
internal sealed class ProcessingTarget(Document document, FamilyInstance opening, FamilyInstance lintel,
    OpeningLintelMatch match, LintelCalculation calculation) {
    public Document Document { get; } = document;
    public FamilyInstance Opening { get; } = opening;
    public FamilyInstance Lintel { get; } = lintel;
    public OpeningLintelMatch Match { get; } = match;
    public OpeningLintelMatch InstalledPair { get; internal set; }
    internal ManagerLintelSnapshot _correctedLintel { get; set; }
    public FamilyInstance InstalledLintel { get; internal set; }
    public LintelCalculation Calculation { get; } = calculation;
    public LintelComparison Comparison { get; internal set; }
    public CorrectionSnapshot BeforeCorrection { get; internal set; }
    public IGeometryReadContext LockGeometry { get; internal set; }
    public string CreatedLockId { get; internal set; }
    public IReadOnlyList<(long Owner, long Parameter, bool HasValue, object Value)> OriginalLockParameters { get; internal set; }
}

/// <summary>Изменение одной строки и проверка результата после регенерации.</summary>
internal sealed class ProcessingAction(ManagerAction action, Action<ProcessingTarget, CancellationToken> apply,
    Action<ProcessingTarget> verify) {
    public ManagerAction Action { get; } = action;
    public bool ChangesFixation => Action is ManagerAction.SetFixation or ManagerAction.ClearFixation;
    public Action<ProcessingTarget, CancellationToken> Apply { get; } = apply ?? throw new ArgumentNullException(nameof(apply));
    public Action<ProcessingTarget> Verify { get; } = verify ?? throw new ArgumentNullException(nameof(verify));
}

internal interface IManagerProcessingService {
    /// <summary>В одном Execute обрабатывает подтверждённые назначения и объединяет сохранённые изменения.</summary>
    /// <param name="approved">Подтверждённый план исходной сессии.</param>
    /// <param name="token">Запрос отмены всей группы транзакций.</param>
    /// <param name="progress">Получатель количества обработанных строк.</param>
    /// <returns>Состояние пакета и результаты начатых операций после завершения группы.</returns>
    ProcessingBatchResult ExecuteBatch(ApprovedProcessingPlan approved, CancellationToken token, IProgress<int> progress);

    /// <summary>Подтверждает неизменяемый план до входа в изменяющий API-вызов.</summary>
    /// <param name="plan">Назначения текущего поколения менеджера.</param>
    /// <returns>Разрешение на этот план либо null при отказе, смене поколения или занятом сервисе.</returns>
    ApprovedProcessingPlan Confirm(ProcessingPlan plan);

    /// <summary>В разрешённом API-контексте освобождает транзакцию после её нативного finalizer.</summary>
    /// <returns>Текущий исход ожидающей операции либо null, если такой операции нет.</returns>
    ProcessingResult FinishPending();
}
