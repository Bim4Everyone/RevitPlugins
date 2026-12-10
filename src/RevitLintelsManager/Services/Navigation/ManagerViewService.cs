using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;

using dosymep.Revit;
using dosymep.SimpleServices;

using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Services.Revit;

namespace RevitLintelsManager.Services.Navigation;

/// <summary>Подготавливает персональный 3D-вид менеджера и управляет его транзакциями.</summary>
internal sealed class ManagerViewService(
    RevitRepository source,
    ILocalizationService localization) : IManagerViewService {
    private readonly HashSet<string> _viewTransactionNames = new(StringComparer.Ordinal);

    private Document _document => source.Document;

    /// <inheritdoc />
    public bool IsViewTransaction(string name) {
        return _viewTransactionNames.Contains(name);
    }

    /// <inheritdoc />
    public View3D GetOwnedView(string uniqueId, string username) {
        var schema = Schema.Lookup(PluginConfig.SystemPluginConfig.ManagerViewSchemaId);
        return schema is not null
               && _document.GetElement(uniqueId) is View3D view
               && IsManagerView(view, schema, username)
            ? view
            : null;
    }

    /// <summary>Подготавливает собственный изометрический вид и возвращает его UniqueId в исходном проекте.</summary>
    public string EnsureManagerView(UIApplication app, ManagerConfigSnapshot config) {
        var activeDocument = app.ActiveUIDocument?.Document;
        if(!_document.IsValidObject
           || activeDocument?.IsValidObject != true
           || !_document.Equals(activeDocument)) {
            return null;
        }

        string owner = app.Application.Username;
        if(string.IsNullOrWhiteSpace(owner)) {
            throw new InvalidOperationException(localization.GetLocalizedString("Manager.ViewUsernameUnavailable"));
        }

        var phaseId = source.GetReadPhaseId(config);
        var schema = Schema.Lookup(PluginConfig.SystemPluginConfig.ManagerViewSchemaId);
        var existingView = schema is null
            ? null
            : FindManagerView(schema, owner);
        if(existingView is not null
           && existingView.GetParamValueOrDefault<ElementId>(BuiltInParameter.VIEW_PHASE) == phaseId
           && HasManagerViewAppearance(existingView)) {
            return existingView.UniqueId;
        }

        if(_document.IsReadOnly
           || _document.IsReadOnlyFile
           || _document.IsModifiable
           || _document.IsFamilyDocument) {
            throw new InvalidOperationException(localization.GetLocalizedString("Manager.ViewSourceUnavailable"));
        }

        if(existingView is not null) {
            return SaveManagerView(() => existingView, phaseId);
        }

        var typeId = GetThreeDimensionalViewTypeId();
        string name = GetAvailableManagerViewName(owner);
        return SaveManagerView(
            () => CreateManagerView(typeId, name, schema ?? CreateManagerViewSchema(), owner),
            phaseId);
    }

    // Записывает только рамку служебного вида в отдельной короткой транзакции.
    public void SaveManagerSectionBox(View3D view, BoundingBoxXYZ sectionBox) {
        SaveManagerViewChanges(
            localization.GetLocalizedString("Manager.NavigationSectionBoxTransaction"),
            () => {
                view.SetSectionBox(sectionBox);
                view.IsSectionBoxActive = true;
                ShowHiddenSectionBox(view);
                if(!view.IsSectionBoxActive) {
                    throw new InvalidOperationException(
                        localization.GetLocalizedString("Manager.NavigationSectionBoxFailed"));
                }
            });
    }

    // Проверяет сохранённого владельца и исходный UniqueId, чтобы отличить пользовательскую копию вида.
    private View3D FindManagerView(Schema schema, string owner) {
        using var filter = new ExtensibleStorageFilter(schema.GUID);
        using var collector = new FilteredElementCollector(_document);
        return collector.OfClass(typeof(View3D))
            .WherePasses(filter)
            .Cast<View3D>()
            .FirstOrDefault(view => IsManagerView(view, schema, owner));
    }

    // Имя вида может поменяться независимо от метки принадлежности.
    private static bool IsManagerView(View3D view, Schema schema, string owner) {
        if(!view.IsValidObject
           || view.IsTemplate
           || view.IsPerspective) {
            return false;
        }

        using var entity = view.GetEntity(schema);
        return entity.IsValid()
               && string.Equals(
                   entity.Get<string>(PluginConfig.SystemPluginConfig.ManagerViewOwnerField),
                   owner,
                   StringComparison.Ordinal)
               && string.Equals(
                   entity.Get<string>(PluginConfig.SystemPluginConfig.ManagerViewIdField),
                   view.UniqueId,
                   StringComparison.Ordinal);
    }

    // Использует тип 3D-вида по умолчанию проекта или доступный тип того же семейства.
    private ElementId GetThreeDimensionalViewTypeId() {
        var defaultId = _document.GetDefaultElementTypeId(ElementTypeGroup.ViewType3D);
        if(defaultId != ElementId.InvalidElementId
           && _document.GetElement(defaultId) is ViewFamilyType { ViewFamily: ViewFamily.ThreeDimensional }) {
            return defaultId;
        }

        using var collector = new FilteredElementCollector(_document);
        var type = collector.OfClass(typeof(ViewFamilyType))
            .Cast<ViewFamilyType>()
            .FirstOrDefault(item => item.ViewFamily == ViewFamily.ThreeDimensional);
        return type?.Id
               ?? throw new InvalidOperationException(localization.GetLocalizedString("Manager.ViewTypeUnavailable"));
    }

    // Подбирает имя среди всех видов исходного документа, включая шаблоны.
    private string GetAvailableManagerViewName(string owner) {
        using var collector = new FilteredElementCollector(_document);
        var names = new HashSet<string>(
            collector.OfClass(typeof(View))
                .Cast<View>()
                .Select(view => view.Name),
            StringComparer.OrdinalIgnoreCase);
        string displayOwner = string.Concat(
            owner.Trim()
                .Select(character =>
                    !char.IsControl(character) && NamingUtils.IsValidName(character.ToString())
                        ? character
                        : '_'));
        string baseName = localization.GetLocalizedString("Manager.ViewName", displayOwner);
        string name = baseName;
        for(int suffix = 2; names.Contains(name); suffix++) {
            name = baseName + "_" + suffix.ToString(CultureInfo.InvariantCulture);
        }

        return name;
    }

    // Создаёт схему с неизменным GUID для поиска вида после повторного открытия RVT.
    private static Schema CreateManagerViewSchema() {
        using var builder = new SchemaBuilder(PluginConfig.SystemPluginConfig.ManagerViewSchemaId);
        builder.SetSchemaName(PluginConfig.SystemPluginConfig.ManagerViewSchemaName);
        builder.AddSimpleField(PluginConfig.SystemPluginConfig.ManagerViewOwnerField, typeof(string));
        builder.AddSimpleField(PluginConfig.SystemPluginConfig.ManagerViewIdField, typeof(string));
        return builder.Finish();
    }

    // Метит только новый изометрический вид внутри транзакции.
    private View3D CreateManagerView(ElementId typeId, string name, Schema schema, string owner) {
        var view = View3D.CreateIsometric(_document, typeId);
        view.Name = name;
        using var entity = new Entity(schema);
        entity.Set(PluginConfig.SystemPluginConfig.ManagerViewOwnerField, owner);
        entity.Set(PluginConfig.SystemPluginConfig.ManagerViewIdField, view.UniqueId);
        view.SetEntity(entity);
        return view;
    }

    // Сохраняет создание, стадию и графику собственного вида одной короткой транзакцией.
    private string SaveManagerView(Func<View3D> getView, ElementId phaseId) {
        string viewUniqueId = null;
        SaveManagerViewChanges(
            localization.GetLocalizedString("Manager.ViewTransaction"),
            () => {
                var view = getView();
                SetManagerViewPhase(view, phaseId);
                SetManagerViewAppearance(view);
                viewUniqueId = view.UniqueId;
            });
        return viewUniqueId;
    }

    // Сверяет графику, чтобы повторная подготовка настроенного вида не открывала транзакцию.
    private bool HasManagerViewAppearance(View3D view) {
        if(view.AreAnnotationCategoriesHidden
           || view.DisplayStyle != PluginConfig.SystemPluginConfig.ManagerViewDisplayStyle
           || view.DetailLevel != PluginConfig.SystemPluginConfig.ManagerViewDetailLevel
           || GetAnnotationVisibilityChanges(view)
               .Any()
           || GetHiddenSectionBoxIds(view).Count > 0) {
            return false;
        }

        var wallCategoryId = new ElementId(PluginConfig.SystemPluginConfig.ManagerViewWallCategory);
        using var overrides = view.GetCategoryOverrides(wallCategoryId);
        return overrides.Transparency == PluginConfig.SystemPluginConfig.ManagerViewWallTransparency;
    }

    // Настраивает только требуемые свойства и сохраняет остальные переопределения категории стен.
    private void SetManagerViewAppearance(View3D view) {
        if(view.AreAnnotationCategoriesHidden) {
            view.AreAnnotationCategoriesHidden = false;
        }

        foreach((var categoryId, var hidden) in GetAnnotationVisibilityChanges(view)
                    .ToArray()) {
            view.SetCategoryHidden(categoryId, hidden);
        }

        ShowHiddenSectionBox(view);
        if(view.DisplayStyle != PluginConfig.SystemPluginConfig.ManagerViewDisplayStyle) {
            view.DisplayStyle = PluginConfig.SystemPluginConfig.ManagerViewDisplayStyle;
        }

        if(view.DetailLevel != PluginConfig.SystemPluginConfig.ManagerViewDetailLevel) {
            view.DetailLevel = PluginConfig.SystemPluginConfig.ManagerViewDetailLevel;
        }

        var wallCategoryId = new ElementId(PluginConfig.SystemPluginConfig.ManagerViewWallCategory);
        using var overrides = view.GetCategoryOverrides(wallCategoryId);
        if(overrides.Transparency != PluginConfig.SystemPluginConfig.ManagerViewWallTransparency) {
            overrides.SetSurfaceTransparency(PluginConfig.SystemPluginConfig.ManagerViewWallTransparency);
            view.SetCategoryOverrides(wallCategoryId, overrides);
        }

        if(!HasManagerViewAppearance(view)) {
            throw new InvalidOperationException(localization.GetLocalizedString("Manager.ViewAppearanceFailed"));
        }
    }

    // Возвращает только категории, видимость которых нужно изменить на персональном виде.
    private IEnumerable<(ElementId Id, bool Hidden)> GetAnnotationVisibilityChanges(View3D view) {
        var sectionBoxId = new ElementId(PluginConfig.SystemPluginConfig.ManagerViewSectionBoxCategory);
        if(view.GetCategoryHidden(sectionBoxId)) {
            yield return (sectionBoxId, false);
        }

        foreach(Category category in _document.Settings.Categories) {
            if(category.CategoryType == CategoryType.Annotation
               && category.Id != sectionBoxId
               && view.CanCategoryBeHidden(category.Id)
               && !view.GetCategoryHidden(category.Id)) {
                yield return (category.Id, true);
            }
        }
    }

    // На ранее созданном виде сама рамка также может быть скрыта командой «Скрыть элемент».
    private List<ElementId> GetHiddenSectionBoxIds(View3D view) {
        if(!view.IsSectionBoxActive) {
            return [];
        }

        using var filter = new ElementCategoryFilter(PluginConfig.SystemPluginConfig.ManagerViewSectionBoxCategory);
        return view.GetDependentElements(filter)
            .Where(id => _document.GetElement(id).IsHidden(view))
            .ToList();
    }

    // Восстанавливает видимость рамки, если она скрыта как отдельный элемент вида.
    private void ShowHiddenSectionBox(View3D view) {
        var ids = GetHiddenSectionBoxIds(view);
        if(ids.Count > 0) {
            view.UnhideElements(ids);
        }
    }

    // Обеспечивает синхронное завершение записи любых настроек служебного вида.
    private void SaveManagerViewChanges(string transactionName, Action changes) {
        using var transaction = new Transaction(_document);
        if(transaction.BIMStart(transactionName) != TransactionStatus.Started) {
            throw new InvalidOperationException(localization.GetLocalizedString("Manager.ViewTransactionStartFailed"));
        }

        try {
            _viewTransactionNames.Add(transaction.GetName());
            using var options = transaction.GetFailureHandlingOptions()
                .SetFailuresPreprocessor(new ManagerViewFailures())
                .SetClearAfterRollback(true)
                .SetForcedModalHandling(true);
            transaction.SetFailureHandlingOptions(options);

            changes();
            if(transaction.Commit() != TransactionStatus.Committed) {
                throw new InvalidOperationException(
                    localization.GetLocalizedString("Manager.ViewTransactionCommitFailed"));
            }
        } finally {
            if(transaction.GetStatus() == TransactionStatus.Started) {
                transaction.RollBack();
            }
        }
    }

    // Учитывает заданную типом стадию и проверяет фактическое значение после записи.
    private void SetManagerViewPhase(View3D view, ElementId phaseId) {
        if(view.GetParamValueOrDefault<ElementId>(BuiltInParameter.VIEW_PHASE) == phaseId) {
            return;
        }

        if(!view.IsExistsParam(BuiltInParameter.VIEW_PHASE)
           || view.IsReadOnlyParam(BuiltInParameter.VIEW_PHASE)) {
            throw new InvalidOperationException(localization.GetLocalizedString("Manager.ViewPhaseUnavailable"));
        }

        view.SetParamValue(BuiltInParameter.VIEW_PHASE, phaseId);
        if(view.GetParamValueOrDefault<ElementId>(BuiltInParameter.VIEW_PHASE) != phaseId) {
            throw new InvalidOperationException(localization.GetLocalizedString("Manager.ViewPhaseNotAssigned"));
        }
    }
}
