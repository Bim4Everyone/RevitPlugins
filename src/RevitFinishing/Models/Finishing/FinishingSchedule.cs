using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.SharedParams;

namespace RevitFinishing.Models.Finishing;

internal class FinishingSchedule {
    /// <summary>Проверяет состав полей и строк до чтения значений ключевой спецификации.</summary>
    public FinishingSchedule(ViewSchedule schedule) {
        var fields = GetSharedFields(schedule);
        var rows = GetRows(schedule);
        MissingParameters = GetMissingParameters(fields, rows);
        Keys = GetKeys(rows, MissingParameters);
    }

    public IReadOnlyList<SharedParam> MissingParameters { get; }
    public IReadOnlyList<KeyFinishingType> Keys { get; }

    // Проверяет поля по GUID даже у пустой спецификации и при изменённых заголовках.
    private static HashSet<Guid> GetSharedFields(ViewSchedule schedule) {
        var fields = new HashSet<Guid>();
        if(schedule == null) {
            return fields;
        }

        using var definition = schedule.Definition;
        foreach(var id in definition.GetFieldOrder()) {
            using var field = definition.GetField(id);
            if(schedule.Document.GetElement(field.ParameterId) is SharedParameterElement parameter) {
                fields.Add(parameter.GuidValue);
            }
        }

        return fields;
    }

    // Получает строки один раз для проверки и последующего подсчёта значений.
    private static IList<Element> GetRows(ViewSchedule schedule) {
        if(schedule == null) {
            return [];
        }

        using var collector = new FilteredElementCollector(schedule.Document, schedule.Id);
        return collector.ToElements();
    }

    // Отсутствие поля или параметра хотя бы одной строки даёт одну запись на параметр.
    private static IReadOnlyList<SharedParam> GetMissingParameters(ISet<Guid> fields, IEnumerable<Element> rows) {
        return FinishingTypeParameters.All
            .Where(param => !fields.Contains(param.Guid) || rows.Any(row => !row.IsExistsParam(param)))
            .ToList();
    }

    // Неполная спецификация не позволяет достоверно сравнить количество типоразмеров.
    private static IReadOnlyList<KeyFinishingType> GetKeys(
        IEnumerable<Element> rows,
        IReadOnlyCollection<SharedParam> missing) {
        if(missing.Count > 0) {
            return [];
        }

        return rows
            .Select(row => new KeyFinishingType(row))
            .ToList();
    }
}
