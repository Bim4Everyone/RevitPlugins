using System.Windows;
using System.Windows.Controls;

namespace RevitAirCalc.Views;

/// <summary>Размещает обозначения сбоку, когда формулы помещаются целиком, или ниже длинных формул.</summary>
public sealed class CalculationStepPanel : Panel {
    private const double Gap = 16;
    private const double MinExpressionWidth = 370;
    private const double MinVariablesWidth = 220;
    private double _variablesColumnWidth;

    /// <summary>Измеряет формулы и обозначения с учётом доступной ширины.</summary>
    protected override Size MeasureOverride(Size availableSize) {
        _variablesColumnWidth = MeasureVariablesColumn(availableSize);
        bool sideBySide = _variablesColumnWidth > 0;
        double variablesWidth = sideBySide ? _variablesColumnWidth : availableSize.Width;
        double expressionWidth = sideBySide ? availableSize.Width - variablesWidth - Gap : availableSize.Width;
        InternalChildren[0].Measure(new Size(expressionWidth, availableSize.Height));
        InternalChildren[1].Measure(new Size(variablesWidth, availableSize.Height));
        Size expression = InternalChildren[0].DesiredSize;
        Size variables = InternalChildren[1].DesiredSize;
        return sideBySide
            ? new Size(availableSize.Width, Math.Max(expression.Height, variables.Height))
            : new Size(Math.Max(expression.Width, variables.Width), expression.Height + variables.Height);
    }

    /// <summary>Ставит второй блок справа от первого или переносит его на следующую строку.</summary>
    protected override Size ArrangeOverride(Size finalSize) {
        if(_variablesColumnWidth > 0) {
            double expressionWidth = Math.Max(0, finalSize.Width - _variablesColumnWidth - Gap);
            InternalChildren[0].Arrange(new Rect(0, 0, expressionWidth, finalSize.Height));
            InternalChildren[1].Arrange(new Rect(expressionWidth + Gap, 0, _variablesColumnWidth, finalSize.Height));
        } else {
            double expressionHeight = InternalChildren[0].DesiredSize.Height;
            InternalChildren[0].Arrange(new Rect(0, 0, finalSize.Width, expressionHeight));
            InternalChildren[1].Arrange(new Rect(0, expressionHeight, finalSize.Width,
                InternalChildren[1].DesiredSize.Height));
        }
        return finalSize;
    }

    /// <summary>Выбирает ширину правой колонки или возвращает ноль, если формуле нужна вся ширина.</summary>
    private double MeasureVariablesColumn(Size availableSize) {
        if(double.IsInfinity(availableSize.Width) || availableSize.Width < MinExpressionWidth + MinVariablesWidth + Gap
            || InternalChildren[0].Visibility == Visibility.Collapsed || InternalChildren[1].Visibility == Visibility.Collapsed) {
            return 0;
        }
        InternalChildren[0].Measure(new Size(double.PositiveInfinity, availableSize.Height));
        double expressionWidth = Math.Max(MinExpressionWidth, InternalChildren[0].DesiredSize.Width);
        double remainingWidth = availableSize.Width - expressionWidth - Gap;
        return remainingWidth < MinVariablesWidth ? 0
            : Math.Min(remainingWidth, Math.Max(MinVariablesWidth, availableSize.Width / 3));
    }
}
