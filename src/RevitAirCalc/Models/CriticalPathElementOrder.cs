using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;

using dosymep.Revit;

namespace RevitAirCalc.Models;

/// <summary>Восстанавливает порядок элементов внутри секций диктующего пути по физическим связям.</summary>
internal sealed class CriticalPathElementOrder {
    private readonly Dictionary<long, Element> _elements;
    private readonly Dictionary<long, IReadOnlyDictionary<long, int>> _links;
    private readonly HashSet<long> _terminals;
    private readonly HashSet<long>[] _sections;

    /// <summary>Читает состав секций и строит граф связей, включая боковые коннекторы воздуховодов.</summary>
    /// <param name="document">Модель с рассчитанной системой.</param>
    /// <param name="path">Секции в направлении расчёта отчёта.</param>
    /// <param name="reverseFlow">Признак обхода навстречу движению воздуха.</param>
    public CriticalPathElementOrder(Document document, IReadOnlyList<MEPSection> path, bool reverseFlow) {
        var sectionIds = path.Select(section => section.GetElementIds()).ToArray();
        _sections = sectionIds.Select(ids => ids.Select(id => (long) id.GetIdValue()).ToHashSet()).ToArray();
        _elements = sectionIds.SelectMany(ids => ids).Distinct()
            .Select(document.GetElement).Where(element => element is not null)
            .ToDictionary(element => (long) element.Id.GetIdValue());
        _links = _elements.ToDictionary(item => item.Key, item => ReadLinks(item.Value, reverseFlow));
        _terminals = _elements.Where(item => FittingCalculator.Is(item.Value, BuiltInCategory.OST_DuctTerminal))
            .Select(item => item.Key).ToHashSet();
        foreach(var section in _sections) {
            section.IntersectWith(_elements.Keys);
        }
    }

    /// <summary>Обходит секции по порядку и возвращает их элементы от входа к выходу.</summary>
    public IEnumerable<IReadOnlyList<Element>> GetSections() {
        long? previousEnd = null;
        for(int index = 0; index < _sections.Length; index++) {
            var section = _sections[index];
            var entrances = index == 0 ? new HashSet<long>() : FindBoundary(section, _sections[index - 1]);
            var exits = index == _sections.Length - 1 ? new HashSet<long>() : FindBoundary(section, _sections[index + 1]);
            var order = OrderSection(section, _links, entrances, exits, _terminals, previousEnd);
            previousEnd = order.Where(exits.Contains).Select(id => (long?) id).LastOrDefault()
                ?? order.Select(id => (long?) id).LastOrDefault() ?? previousEnd;
            yield return order.Select(id => _elements[id]).ToArray();
        }
    }

    /// <summary>Находит общие элементы и элементы, физически связанные с соседней секцией.</summary>
    private HashSet<long> FindBoundary(ISet<long> section, ISet<long> adjacent) =>
        section.Where(id => adjacent.Contains(id)
            || _links[id].Keys.Any(neighbor => !section.Contains(neighbor) && adjacent.Contains(neighbor))).ToHashSet();

    /// <summary>Упорядочивает связные цепочки секции от входа к выходу. Учитывает направление в неоднозначных узлах.</summary>
    internal static IReadOnlyList<long> OrderSection(ISet<long> section,
        IReadOnlyDictionary<long, IReadOnlyDictionary<long, int>> links, ISet<long> entrances, ISet<long> exits,
        ISet<long> terminals, long? previousEnd) {
        var remaining = new HashSet<long>(section);
        var ordered = new List<long>(section.Count);
        var distances = ReadExitDistances(section, links, exits);
        while(remaining.Count > 0) {
            long start = remaining.OrderByDescending(id => StartPriority(id, previousEnd, entrances, links))
                .ThenBy(id => exits.Contains(id))
                .ThenBy(id => links[id].Keys.Count(remaining.Contains) > 1)
                .ThenByDescending(id => links[id].Where(link => remaining.Contains(link.Key)).Sum(link => link.Value))
                .ThenByDescending(terminals.Contains)
                .ThenBy(id => id)
                .First();
            var next = new Stack<long>();
            next.Push(start);
            while(next.Count > 0) {
                long id = next.Pop();
                if(!remaining.Remove(id)) {
                    continue;
                }
                ordered.Add(id);
                foreach(var link in links[id].Where(link => remaining.Contains(link.Key))
                            .OrderBy(link => distances.TryGetValue(link.Key, out int distance) ? distance : int.MaxValue)
                            .ThenByDescending(link => link.Value)
                            .ThenBy(link => link.Key).Reverse()) {
                    next.Push(link.Key);
                }
            }
        }
        return ordered;
    }

    /// <summary>Оценивает положение начала секции по переходу из предыдущей секции.</summary>
    private static int StartPriority(long id, long? previousEnd, ISet<long> entrances,
        IReadOnlyDictionary<long, IReadOnlyDictionary<long, int>> links) {
        if(id == previousEnd) {
            return 3;
        }
        if(previousEnd is long end && links[id].ContainsKey(end)) {
            return 2;
        }
        return entrances.Contains(id) ? 1 : 0;
    }

    /// <summary>Определяет кратчайшее число соединений от каждого элемента до выхода из секции.</summary>
    private static Dictionary<long, int> ReadExitDistances(ISet<long> section,
        IReadOnlyDictionary<long, IReadOnlyDictionary<long, int>> links, ISet<long> exits) {
        var distances = exits.ToDictionary(id => id, _ => 0);
        var queue = new Queue<long>(exits);
        while(queue.Count > 0) {
            long id = queue.Dequeue();
            foreach(long neighbor in links[id].Keys.Where(section.Contains)) {
                if(!distances.ContainsKey(neighbor)) {
                    distances.Add(neighbor, distances[id] + 1);
                    queue.Enqueue(neighbor);
                }
            }
        }
        return distances;
    }

    /// <summary>Собирает соседей по физическим HVAC-соединениям и признаки направления обхода.</summary>
    private IReadOnlyDictionary<long, int> ReadLinks(Element element, bool reverseFlow) {
        var links = new Dictionary<long, int>();
        ConnectorSet? connectors = element switch {
            MEPCurve curve => curve.ConnectorManager?.Connectors,
            FamilyInstance family => family.MEPModel?.ConnectorManager?.Connectors,
            _ => null
        };
        if(connectors is null) {
            return links;
        }
        var forward = reverseFlow ? FlowDirectionType.In : FlowDirectionType.Out;
        var backward = reverseFlow ? FlowDirectionType.Out : FlowDirectionType.In;
        foreach(var connector in connectors.Cast<Connector>().Where(IsPhysical)) {
            foreach(var reference in connector.AllRefs.Cast<Connector>().Where(IsPhysical)) {
                long neighbor = reference.Owner.Id.GetIdValue();
                if(reference.Owner.Id == element.Id || !_elements.ContainsKey(neighbor)) {
                    continue;
                }
                int score = DirectionScore(connector, forward, backward)
                    + DirectionScore(reference, backward, forward);
                if(!links.TryGetValue(neighbor, out int existing) || score > existing) {
                    links[neighbor] = score;
                }
            }
        }
        return links;
    }

    /// <summary>Проверяет, является ли коннектор физическим портом системы воздуховодов.</summary>
    private static bool IsPhysical(Connector connector) => connector.Domain == Domain.DomainHvac
        && connector.ConnectorType is ConnectorType.End or ConnectorType.Curve or ConnectorType.Physical
            or ConnectorType.EndSurface or ConnectorType.Surface;

    /// <summary>Предпочитает связь по направлению пути, оставляя двунаправленные порты нейтральными.</summary>
    private static int DirectionScore(Connector connector, FlowDirectionType preferred, FlowDirectionType opposite) {
        try {
            var direction = connector.Direction;
            return direction == preferred ? 1 : direction == opposite ? -1 : 0;
        } catch(Autodesk.Revit.Exceptions.InvalidOperationException) {
            return 0;
        }
    }
}
