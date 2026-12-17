using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Revit;
using dosymep.SimpleServices;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.Services;

/// <summary>Управляет временными полутонами одного плана исходного документа.</summary>
internal sealed class PlanHalftone(RevitRepository repository, ILocalizationService localization) {
    private readonly RevitRepository _repository = repository;
    private readonly string _name = localization.GetLocalizedString("MainWindow.Dim");
    private readonly List<ElementId> _changed = [];
    private ElementId? _viewId;
    private ElementId? _modeId;
    private bool _ownsMode;

    public bool IsChanging { get; private set; }
    public bool IsActive => _viewId != null;

    /// <summary>Не включает режим повторно после ручного сброса пользователем в Revit.</summary>
    public bool Synchronize(ViewPlan? plan, bool requested) {
        if(!requested || plan == null || (_viewId != null && _viewId != plan.Id)) {
            Restore();
            return false;
        }

        if(_viewId != null) {
            if(!SameMode(plan)) {
                Forget();
            }

            return IsActive;
        }

        if(!_repository.IsActive || !_repository.Document.Equals(plan.Document)) {
            return false;
        }

        bool ownsMode = !plan.IsTemporaryViewPropertiesModeEnabled();
        var changed = new List<ElementId>();
        ElementId? modeId = null;
        Change(() => {
            if(ownsMode && plan.CanEnableTemporaryViewPropertiesMode()) {
                plan.EnableTemporaryViewPropertiesMode(plan.Id);
            }

            // Записывать переопределения в обычный вид запрещено даже при отказе включения режима.
            if(!plan.IsTemporaryViewPropertiesModeEnabled()) {
                throw new InvalidOperationException();
            }

            modeId = plan.GetTemporaryViewPropertiesId();
            Apply(plan, changed);
        });

        _ownsMode = ownsMode;
        _viewId = plan.Id;
        _modeId = modeId;
        _changed.AddRange(changed);
        return true;
    }

    /// <summary>Возвращает только собственные изменения. Чужой временный режим остаётся включённым.</summary>
    public void Restore() {
        var document = _repository.Document;
        if(_viewId == null) {
            return;
        }

        if((_ownsMode || _changed.Count > 0) && document.IsValidObject
           && document.GetElement(_viewId) is ViewPlan plan && SameMode(plan)) {
            Change(() => RestoreView(plan));
        }

        Forget();
    }

    // Не отключает новый режим, который пользователь мог включить с другим шаблоном.
    private bool SameMode(ViewPlan plan) {
        return plan.IsTemporaryViewPropertiesModeEnabled() && plan.GetTemporaryViewPropertiesId() == _modeId;
    }

    // Меняет только Halftone в текущих переопределениях, в том числе у подкатегорий.
    private static void Apply(ViewPlan plan, List<ElementId> changed) {
        var categories = plan.Document.Settings.Categories;
        var ids = categories
            .Cast<Category>()
            .SelectMany(GetCategoryIds)
            .Distinct();
        foreach(var id in ids) {
            if(!plan.IsCategoryOverridable(id)) {
                continue;
            }

            using var settings = plan.GetCategoryOverrides(id);
            if(!settings.Halftone) {
                settings.SetHalftone(true);
                plan.SetCategoryOverrides(id, settings);
                changed.Add(id);
            }
        }
    }

    // У подкатегорий собственные настройки графики.
    private static IEnumerable<ElementId> GetCategoryIds(Category category) {
        yield return category.Id;
        var children = category.SubCategories;
        if(children == null) {
            yield break;
        }

        foreach(Category child in children) {
            yield return child.Id;
        }
    }

    // При исходном пользовательском режиме сохраняет остальные правки, сделанные во время работы.
    private void RestoreView(ViewPlan plan) {
        if(_ownsMode) {
            plan.EnableTemporaryViewPropertiesMode(ElementId.InvalidElementId);
            if(plan.IsTemporaryViewPropertiesModeEnabled()) {
                throw new InvalidOperationException();
            }

            return;
        }

        foreach(var id in _changed) {
            if(plan.IsCategoryOverridable(id)) {
                using var settings = plan.GetCategoryOverrides(id);
                settings.SetHalftone(false);
                plan.SetCategoryOverrides(id, settings);
            }
        }
    }

    // Исключает собственное оформление из очереди пересчёта помещений. Dispose откатит незавершённую транзакцию.
    private void Change(Action update) {
        var document = _repository.Document;
        if(document.IsReadOnly || document.IsModifiable) {
            throw new InvalidOperationException();
        }

        IsChanging = true;
        try {
            using var transaction = document.StartTransaction(_name);
            update();
            if(transaction.Commit() != TransactionStatus.Committed) {
                throw new InvalidOperationException();
            }
        } finally {
            IsChanging = false;
        }
    }

    // Состояние удаляется только после завершённого восстановления либо исчезновения режима.
    private void Forget() {
        _changed.Clear();
        _viewId = null;
        _modeId = null;
        _ownsMode = false;
    }
}
