using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RevitAirCalc.Views;

/// <summary>Набирает формулы отчёта средствами WPF, используя исходную строку расчёта.</summary>
public sealed class FormulaText : TextBlock {
    private static readonly FontFamily MathFont = new("Cambria Math");

    public static readonly DependencyProperty ExpressionProperty = DependencyProperty.Register(
        nameof(Expression), typeof(string), typeof(FormulaText),
        new PropertyMetadata(null, (target, args) => ((FormulaText) target).RenderExpression((string?) args.NewValue)));

    /// <summary>Настраивает обновление вёрстки при смене размера шрифта.</summary>
    static FormulaText() {
        FontSizeProperty.OverrideMetadata(typeof(FormulaText), new FrameworkPropertyMetadata(OnTypographyChanged));
    }

    public string? Expression {
        get => (string?) GetValue(ExpressionProperty);
        set => SetValue(ExpressionProperty, value);
    }

    /// <summary>Перенабирает формулу при изменении размера шрифта.</summary>
    private static void OnTypographyChanged(DependencyObject target, DependencyPropertyChangedEventArgs args) {
        var formula = (FormulaText) target;
        formula.RenderExpression(formula.Expression);
    }

    /// <summary>Выводит строки формулы с переносами между слагаемыми и по знакам равенства.</summary>
    /// <param name="expression">Символьная формула или подстановка чисел.</param>
    private void RenderExpression(string? expression) {
        Inlines.Clear();
        // Исходный текст доступен средствам чтения с экрана.
        System.Windows.Automation.AutomationProperties.SetName(this, expression ?? "");
        if(expression is null || expression.Length == 0) {
            return;
        }
        try {
            foreach(string line in expression.Split('\n')) {
                if(Inlines.Count > 0) {
                    Inlines.Add(new LineBreak());
                }
                var layout = new ExpressionLayout(this, line);
                foreach(var part in layout.ReadSequence(FontSize)) {
                    Inlines.Add(new InlineUIContainer(part) { BaselineAlignment = BaselineAlignment.Center });
                    Inlines.Add(new Run("\u200B"));
                }
            }
        } catch(FormatException) {
            Text = expression;
        }
    }

    /// <summary>Разбирает запись отчёта с учётом групп, произведений, дробей и степеней.</summary>
    private sealed class ExpressionLayout(FormulaText owner, string expression) {
        private static readonly Regex Tokens = new(
            @"kg/m³|m³/h|m/s|[0-9]+(?:[.,][0-9]+)?(?:[Ee][+−-]?[0-9]+)?|[a-zA-Zα-ωΔ₁₂ₒₚ]+|[^\s]");
        private readonly string[] _tokens = Tokens.Matches(expression).Cast<Match>().Select(match => match.Value).ToArray();
        private int _position;

        private string Current => _position < _tokens.Length ? _tokens[_position] : "";

        /// <summary>Читает части строки, между которыми допустим перенос формулы.</summary>
        public IEnumerable<FrameworkElement> ReadSequence(double size, string closing = "") {
            string prefix = "";
            while(Current.Length > 0 && Current != closing) {
                var term = ReadProduct(size);
                term = prefix.Length > 0 ? Row(Label(prefix, size), term) : term;
                if(Current == ",") {
                    Take();
                    yield return Row(term, Label(", ", size));
                    prefix = "";
                    continue;
                }
                yield return term;
                if(Current.Length == 0 || Current == closing) {
                    yield break;
                }
                if(Current is not ("+" or "−" or "-" or "=" or "→")) {
                    throw new FormatException();
                }
                prefix = " " + Take() + " ";
            }
        }

        /// <summary>Собирает произведение слева направо и размещает делители под дробной чертой.</summary>
        private FrameworkElement ReadProduct(double size) {
            var factors = new List<FrameworkElement> { ReadFactor(size) };
            while(Current.Length > 0 && Current is not ("+" or "−" or "-" or "=" or "," or "→" or ")" or "]" or "|")) {
                switch(Current) {
                    case "/":
                        Take();
                        var top = Pack(factors);
                        var bottom = ReadFactor(size);
                        factors = [Fraction(top, bottom)];
                        break;
                    case "×":
                        Take();
                        factors.Add(Label(" · ", size));
                        factors.Add(ReadFactor(size));
                        break;
                    default:
                        if(Current is "Pa" or "m" or "m²" or "m³/h" or "kg/m³" or "m/s") {
                            factors.Add(Label(" ", size));
                        }
                        factors.Add(ReadFactor(size));
                        break;
                }
            }
            return Pack(factors);
        }

        /// <summary>Читает знак, основание и необязательный верхний индекс степени.</summary>
        private FrameworkElement ReadFactor(double size) {
            if(Current is "-" or "−" or "+") {
                string sign = Take();
                return Row(Label(sign, size), ReadFactor(size));
            }
            var basis = ReadAtom(size);
            if(Current is not ("^" or "²" or "³")) {
                return basis;
            }
            string exponent = Take();
            double scriptSize = Math.Max(10, size * 0.72);
            var script = exponent == "^" ? ReadAtom(scriptSize, omitGroupSigns: true)
                : Label(exponent == "²" ? "2" : "3", scriptSize);
            return new Power(basis, script);
        }

        /// <summary>Читает скобочную группу, корень, функцию или отдельное обозначение.</summary>
        private FrameworkElement ReadAtom(double size, bool omitGroupSigns = false) {
            string token = Take();
            switch(token) {
                case "(":
                case "[":
                case "|":
                    string end = token == "(" ? ")" : token == "[" ? "]" : "|";
                    var inner = Pack(ReadSequence(size, end));
                    if(Take() != end) {
                        throw new FormatException();
                    }
                    return omitGroupSigns ? inner : Group(inner, token, size);
                case "exp":
                    if(Current == "(") {
                        var exponent = ReadAtom(Math.Max(10, size * 0.72), omitGroupSigns: true);
                        return new Power(Label("e", size, italic: true), exponent);
                    }
                    return Label(token, size);
                case "√":
                    var radical = Current == "(" ? ReadAtom(size, omitGroupSigns: true) : ReadAtom(size);
                    var overbar = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(1, 2, 1, 0), Child = radical };
                    overbar.SetBinding(Border.BorderBrushProperty, BrushBinding());
                    return Row(Stroke("M 0,0.64 L 0.22,0.64 L 0.50,1 L 1,0", size * 0.62), overbar);
                case ")":
                case "]":
                    throw new FormatException();
                default:
                    return Label(token, size);
            }
        }

        /// <summary>Возвращает текущий токен и сдвигает позицию разбора.</summary>
        private string Take() => Current.Length > 0 ? _tokens[_position++] : throw new FormatException();

        /// <summary>Ставит числитель и знаменатель над и под чертой, сохраняя ширину обоих.</summary>
        private FrameworkElement Fraction(FrameworkElement numerator, FrameworkElement denominator) {
            var fraction = new StackPanel { Margin = new Thickness(2, 1, 2, 1) };
            numerator.HorizontalAlignment = HorizontalAlignment.Center;
            denominator.HorizontalAlignment = HorizontalAlignment.Center;
            var line = new Border { Height = 1, Margin = new Thickness(0, 1, 0, 1) };
            line.SetBinding(Border.BackgroundProperty, BrushBinding());
            fraction.Children.Add(numerator);
            fraction.Children.Add(line);
            fraction.Children.Add(denominator);
            return fraction;
        }

        /// <summary>Рисует ограничители группы по высоте её содержимого.</summary>
        private FrameworkElement Group(FrameworkElement inner, string opening, double size) {
            (string left, string right) = opening switch {
                "(" => ("M 1,0 Q 0,0.15 0,0.5 Q 0,0.85 1,1", "M 0,0 Q 1,0.15 1,0.5 Q 1,0.85 0,1"),
                "[" => ("M 1,0 L 0,0 0,1 1,1", "M 0,0 L 1,0 1,1 0,1"),
                _ => ("M 0,0 L 0,1", "M 0,0 L 0,1")
            };
            return Row(Stroke(left, size * 0.27), inner, Stroke(right, size * 0.27));
        }

        /// <summary>Создаёт линию, цвет которой меняется вместе с цветом текста окна.</summary>
        private Shape Stroke(string geometry, double width) {
            var stroke = new System.Windows.Shapes.Path { Data = Geometry.Parse(geometry), Stretch = Stretch.Fill, Width = width,
                StrokeThickness = 1, Margin = new Thickness(1, 2, 1, 2) };
            stroke.SetBinding(Shape.StrokeProperty, BrushBinding());
            return stroke;
        }

        /// <summary>Связывает цвет элемента с текущим цветом формулы.</summary>
        private Binding BrushBinding() => new(nameof(Foreground)) { Source = owner };

        /// <summary>Создаёт математический текст с прямым или курсивным начертанием.</summary>
        private static TextBlock Label(string text, double size, bool italic = false) {
            var label = new TextBlock { FontSize = size, FontFamily = MathFont };
            if(text.Length == 2 && "c₁₂ₒₚ".IndexOf(text[1]) >= 0 && char.IsLetter(text[0])) {
                label.Inlines.Add(new Run(text.Substring(0, 1)) { FontStyle = FontStyles.Italic });
                char index = text[1] switch { '₁' => '1', '₂' => '2', 'ₒ' => 'o', 'ₚ' => 'p', _ => 'c' };
                label.Inlines.Add(new Run(index.ToString()) {
                    BaselineAlignment = BaselineAlignment.Subscript, FontSize = Math.Max(10, size * 0.72)
                });
            } else {
                label.Text = text;
                if(italic || text.Length == 1 && char.IsLetter(text[0])) {
                    label.FontStyle = FontStyles.Italic;
                }
            }
            return label;
        }

        /// <summary>Выстраивает части по центру строки и растягивает скобки на высоту группы.</summary>
        private static FrameworkElement Row(params FrameworkElement[] parts) => Pack(parts);

        /// <summary>Объединяет последовательность видимых частей в горизонтальную группу.</summary>
        private static FrameworkElement Pack(IEnumerable<FrameworkElement> parts) {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach(var part in parts) {
                if(part is not Shape) {
                    part.VerticalAlignment = VerticalAlignment.Center;
                }
                row.Children.Add(part);
            }
            return row;
        }
    }

    /// <summary>Размещает показатель степени выше математической оси основания.</summary>
    private sealed class Power : Panel {
        private readonly FrameworkElement _basis;
        private readonly FrameworkElement _exponent;

        public Power(FrameworkElement basis, FrameworkElement exponent) {
            _basis = basis;
            _exponent = exponent;
            Children.Add(basis);
            Children.Add(exponent);
        }

        /// <summary>Учитывает высоту показателя, сохраняя основание на оси соседних членов.</summary>
        protected override Size MeasureOverride(Size availableSize) {
            var unconstrained = new Size(double.PositiveInfinity, double.PositiveInfinity);
            _basis.Measure(unconstrained);
            _exponent.Measure(unconstrained);
            double halfHeight = Math.Max(_basis.DesiredSize.Height / 2,
                _exponent.DesiredSize.Height + ExponentOffset());
            return new Size(_basis.DesiredSize.Width + _exponent.DesiredSize.Width, 2 * halfHeight);
        }

        /// <summary>Выравнивает основание по центру, а показатель ставит справа над осью.</summary>
        protected override Size ArrangeOverride(Size finalSize) {
            double axis = finalSize.Height / 2;
            var basis = _basis.DesiredSize;
            var exponent = _exponent.DesiredSize;
            _basis.Arrange(new Rect(new Point(0, axis - basis.Height / 2), basis));
            _exponent.Arrange(new Rect(new Point(basis.Width, axis - ExponentOffset() - exponent.Height), exponent));
            return finalSize;
        }

        /// <summary>Поднимает показатель к верхнему краю высоких скобок или дробей.</summary>
        private double ExponentOffset() => Math.Max(0, (_basis.DesiredSize.Height - _exponent.DesiredSize.Height) / 2);
    }
}
