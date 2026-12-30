using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RevitSpatialDiagnostics.Views;

/// <summary>Распределяет высоту вкладки между раскрытыми группами с учётом их заголовков и отступов.</summary>
internal sealed class SpatialGroupsPanel : StackPanel {
    /// <inheritdoc />
    protected override Size MeasureOverride(Size constraint) {
        var size = base.MeasureOverride(constraint);
        var bodies = GetExpandedBodies();
        if(bodies.Count == 0) {
            return size;
        }

        // ScrollViewer измеряет список без ограничения по вертикали. MinHeight привязан к его видимой области.
        double headers = size.Height - bodies.Sum(body => body.DesiredSize.Height);
        double available = (MinHeight - headers) / bodies.Count;
        bool resized = false;
        foreach(var body in bodies) {
            double height = Math.Max(body.MinHeight, available);
            if(Math.Abs(body.Height - height) > 0.01) {
                body.Height = height;
                resized = true;
            }
        }

        return resized ? base.MeasureOverride(constraint) : size;
    }

    // Одиночная группа всегда занимает доступное место, свёрнутые группы оставляют только заголовок.
    private List<FrameworkElement> GetExpandedBodies() {
        var bodies = new List<FrameworkElement>();
        foreach(ContentPresenter presenter in InternalChildren) {
            var group = presenter.ContentTemplate?.FindName("Group", presenter);
            if(group is HeaderedContentControl { Content: FrameworkElement body }
               && group is not Expander { IsExpanded: false }) {
                bodies.Add(body);
            }
        }

        return bodies;
    }
}
