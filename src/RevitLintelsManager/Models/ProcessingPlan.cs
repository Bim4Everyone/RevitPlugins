using System;
using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Неизменяемый состав операций одного анализа без ссылок на API и ViewModel.</summary>
internal sealed class ProcessingPlan {
    // Фиксирует поколение исходного документа и состав проверенных назначений.
    private ProcessingPlan(Guid documentToken, long generation, List<ProcessingOperation> operations) {
        DocumentToken = documentToken;
        Generation = generation;
        Operations = operations.AsReadOnly();
    }

    public Guid DocumentToken { get; }
    public long Generation { get; }
    public IReadOnlyList<ProcessingOperation> Operations { get; }

    /// <summary>Убирает одинаковые назначения и отклоняет противоречивые назначения одного элемента.</summary>
    public static ProcessingPlan Create(Guid documentToken, long generation, IEnumerable<ProcessingOperation> rows) {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var operations = new List<ProcessingOperation>();
        foreach(var operation in rows
                    .Where(row => row.Action != ManagerAction.Skip)
                    .Distinct()) {
            var key = operation.Key;
            if(key.DocumentToken != documentToken
               || (key.OpeningUniqueId is null
                   && key.LintelUniqueId is null)
               || (key.OpeningUniqueId is not null
                   && !ids.Add(key.OpeningUniqueId))
               || (key.LintelUniqueId is not null
                   && !ids.Add(key.LintelUniqueId))) {
                return null;
            }

            operations.Add(operation);
        }

        return new ProcessingPlan(documentToken, generation, operations);
    }
}
