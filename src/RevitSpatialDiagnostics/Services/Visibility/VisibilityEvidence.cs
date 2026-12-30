using System;
using System.Collections.Generic;
using System.Diagnostics;

using Autodesk.Revit.DB;

using dosymep.SimpleServices;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.Services.Visibility;

/// <summary>Накапливает независимые результаты для одной пары из помещения и плана.</summary>
internal sealed class VisibilityEvidence(ViewPlan plan, ILocalizationService localization) {
    private readonly ViewPlan _plan = plan;
    private readonly ILocalizationService _localization = localization;
    private readonly List<string> _reasons = [];

    public bool Hidden { get; private set; }
    public bool ReferenceHidden { get; set; }

    /// <summary>Отказ одного запроса Revit не отменяет проверку остальных причин.</summary>
    public void Check(Action read, bool optional = false) {
        try {
            read();
        } catch(Exception error) when(error is Autodesk.Revit.Exceptions.ApplicationException
                                      or ArgumentException or InvalidOperationException) {
            Trace.TraceWarning(error.Message);
            if(!optional) {
                Uncertain("RoomVisibility.Incomplete");
            }
        }
    }

    /// <summary>Запоминает подтверждённое скрытие до необязательного поиска источника настройки.</summary>
    public void Hide(string key, BuiltInParameter? setting = null, params object[] values) {
        Hidden = true;
        Add(key, setting, values);
    }

    /// <summary>Отмечает ограничение проверки без ложного вывода о скрытии помещения.</summary>
    public void Uncertain(string key, BuiltInParameter? setting = null, params object[] values) {
        Add(key, setting, values);
    }

    /// <summary>Только успешный выбор по ID при отсутствии противоречий даёт положительный результат.</summary>
    public RoomVisibility Resolve(bool selectable, bool reveal) {
        if(_reasons.Count > 0) {
            var state = Hidden && !reveal ? VisibilityState.Hidden : VisibilityState.Unknown;
            return new RoomVisibility(state, string.Join(Environment.NewLine, _reasons));
        }

        if(selectable) {
            string key = ReferenceHidden ? "RoomVisibility.Reference" : "RoomVisibility.Visible";
            string visible = _localization.GetLocalizedString(key);
            return new RoomVisibility(VisibilityState.Visible, visible);
        }

        string reason = _localization.GetLocalizedString("RoomVisibility.NotSelectable");
        return new RoomVisibility(VisibilityState.Unknown, reason);
    }

    // Уточняет источник конкретного параметра в той же строке, где указана причина.
    private void Add(string key, BuiltInParameter? setting, object[] values) {
        string reason = _localization.GetLocalizedString(key, values);
        if(_reasons.Contains(reason)) {
            return;
        }

        _reasons.Add(reason);
        if(setting is BuiltInParameter parameter && GetTemplate(parameter) is View template) {
            string source = _localization.GetLocalizedString("RoomVisibility.Template", template.Name);
            _reasons[_reasons.Count - 1] = $"{reason} {source}";
        }
    }

    // Наличие назначенного шаблона не гарантирует, что конкретная настройка унаследована.
    private View? GetTemplate(BuiltInParameter parameter) {
        var source = _plan.IsTemporaryViewPropertiesModeEnabled()
            ? _plan.GetTemporaryViewPropertiesId()
            : _plan.ViewTemplateId;
        if(_plan.Document.GetElement(source) is not View { IsTemplate: true } template) {
            return null;
        }

        var id = new ElementId(parameter);
        var included = template.GetTemplateParameterIds();
        var excluded = template.GetNonControlledTemplateParameterIds();
        return included.Contains(id) && !excluded.Contains(id) ? template : null;
    }
}
