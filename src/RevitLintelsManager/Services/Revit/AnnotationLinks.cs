using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Revit;

namespace RevitLintelsManager.Services.Revit;

/// <summary>Локальные владельцы марки или размера, включая неполные ссылки ограничений.</summary>
internal sealed class AnnotationLinks {
    /// <summary>Читает владельцев аннотации и отмечает ограничения с неполным набором ссылок.</summary>
    internal AnnotationLinks(Element annotation) {
        Id = annotation.Id.GetIdValue();
        UniqueId = annotation.UniqueId;
        long?[] ids = LintelAnnotationIndex.ReadOwners(annotation);
        Owners = (ids ?? [])
            .OfType<long>()
            .Distinct()
            .ToArray();
        UnknownLock = annotation is not IndependentTag
                      && (ids is null
                          || ids.Length == 0
                          || ids
                              .Contains(null));
    }

    public long Id { get; }
    public string UniqueId { get; }
    public long[] Owners { get; }
    public bool UnknownLock { get; }
}
