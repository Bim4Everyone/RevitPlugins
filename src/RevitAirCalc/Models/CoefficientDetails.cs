using System.Globalization;
using System.Runtime.CompilerServices;

namespace RevitAirCalc.Models;

/// <summary>Формирует представление формул КМС по тем же аргументам, которые использовал расчёт.</summary>
internal static class CoefficientDetails {
    /// <summary>Раскрывает формулу прямоугольного отвода с выбранной поправкой на угол.</summary>
    /// <param name="width">Ширина отвода, мм.</param>
    /// <param name="height">Высота отвода, мм.</param>
    /// <param name="angle">Угол поворота в градусах.</param>
    /// <param name="radius">Радиус закругления, мм.</param>
    /// <param name="value">Рассчитанный КМС.</param>
    /// <returns>Формула и её числовая подстановка.</returns>
    public static ElementCalculation RectangularElbow(double width, double height, double angle, double radius,
        double value) {
        double factor = angle <= 60 ? 0.708 : 1;
        return new ElementCalculation("RectangularElbow",
            "ζ = K × 0.25 × (b/h)^0.25 × [1.07 × exp(2 / (2(r + b/2)/b + 1)) − 1]²",
            $"α = {angle:G8}°, K = {factor:G8}\nζ = {factor:G8} × 0.25 × ({width:G8}/{height:G8})^0.25 × [1.07 × exp(2 / (2({radius:G8} + {width:G8}/2)/{width:G8} + 1)) − 1]² = {value:G8}",
            variables: [
                new("b", "VariableSectionWidth", width, "UnitMillimeter"),
                new("h", "VariableSectionHeight", height, "UnitMillimeter"),
                new("r", "VariableBendRadius", radius, "UnitMillimeter"),
                new("α", "VariableTurnAngle", angle, "UnitDegree"),
                new("K", "VariableAngleCorrection", factor),
                new("ζ", "VariableCoefficient", value)
            ]);
    }

    /// <summary>Показывает формулу колена с изменением сечения и подставляет площади ветвей.</summary>
    /// <param name="branch">Площадь ответвления, м².</param>
    /// <param name="main">Площадь магистрали, м².</param>
    /// <param name="offset">Признак применения ветви с постоянным слагаемым 0,4.</param>
    /// <param name="value">Рассчитанный КМС.</param>
    /// <returns>Формула выбранной ветви и числовая подстановка.</returns>
    public static ElementCalculation TransitionElbow(double branch, double main, bool offset, double value) {
        string formula = offset ? "ζ = 0.4 + 0.7 × (Fₒ/F)²" : "ζ = (Fₒ/F)² + 0.7 × (Fₒ/F)²";
        FormattableString substitution = offset
            ? (FormattableString) $"ζ = 0.4 + 0.7 × ({branch:G8}/{main:G8})² = {value:G8}"
            : $"ζ = ({branch:G8}/{main:G8})² + 0.7 × ({branch:G8}/{main:G8})² = {value:G8}";
        return new ElementCalculation("TransitionElbow", formula, substitution, variables: [
            new("Fₒ", "VariableBranchArea", branch, "UnitArea"),
            new("F", "VariableMainArea", main, "UnitArea"),
            new("ζ", "VariableCoefficient", value)
        ]);
    }

    /// <summary>Строит формулу и подстановку для выбранной ветви тройника, крестовины или врезки.</summary>
    /// <param name="key">Ключ локализованного названия расчётной ветви.</param>
    /// <param name="kind">Расчётный случай по схеме потока.</param>
    /// <param name="pass">Отношение площади прохода к площади ствола.</param>
    /// <param name="branch">Отношение площади ответвления к площади ствола.</param>
    /// <param name="flow">Отношение расхода ответвления к расходу ствола.</param>
    /// <param name="value">Рассчитанный КМС.</param>
    /// <returns>Формула с обозначениями и подстановка чисел для выбранной ветви.</returns>
    public static ElementCalculation Junction(string key, JunctionCase kind, double pass, double branch,
        double flow, double value) {
        const string exhaustPass =
            "(1 − √{0} + 0.5 × {2} + 0.05) × ({5} + (1/(2 × {1}) − 1) × {2} − √(({0} + {1}) × {2})) × {3}²";
        string expression = kind switch {
            JunctionCase.SupplyPass =>
                "0.45 × {3}² + (0.6 − 1.7 × {0}) × {3} − (0.25 − 0.9 × {0}²) + 0.19 × (1 − {2})/{0}",
            JunctionCase.SupplyRoundBranch => "{4}² − 0.58 × {4} + 0.54 + 0.025/{4}",
            JunctionCase.SupplyRectangularBranch => "{4}² − 0.42 × {4} + 0.81 − 0.06/{4}",
            JunctionCase.SupplySeparation => "1 + 0.3 × ({2}/{1})²",
            JunctionCase.ExhaustRoundPass or JunctionCase.ExhaustRectangularPass => exhaustPass,
            JunctionCase.ExhaustRoundBranch =>
                "(−0.7 − 6.05 × (1 − {0})³) × {4}² + (1.32 + 3.23 × (1 − {0})²) × {4} + 0.5 + 0.42 × {0} − 0.167/{4}",
            JunctionCase.ExhaustRectangularBranch =>
                "{4}² × [4.1 × ({0}/{1})^1.25 × {2}^1.5 × ({0} + {1})^((0.3/{2}) × √({1}/{0}) − 2) − 0.5 × {0}/{1}]",
            JunctionCase.ExhaustMerger => "{5} × (1 + 1/{1}² + 3 × ({2}² − {2})/{1}²)",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        double constant = kind switch {
            JunctionCase.ExhaustRoundPass => 1.7,
            JunctionCase.ExhaustRectangularPass => 1.5,
            JunctionCase.ExhaustMerger => branch <= 0.35 ? 1 : flow <= 0.4 ? 0.9 * (1 - flow) : 0.55,
            _ => 0
        };
        string formula = "ζ = " + string.Format(CultureInfo.InvariantCulture, expression, "p", "o", "q", "u", "w", "K");
        string arguments = "p = Fₚ/Fc = {0}, o = Fₒ/Fc = {1}, q = Lₒ/Lc = {2}";
        double passRatio = pass / (1 - flow);
        double branchRatio = branch / flow;
        var variables = new List<CalculationVariable> {
            new("p", "VariablePassAreaRatio", pass),
            new("o", "VariableBranchAreaRatio", branch),
            new("q", "VariableBranchFlowRatio", flow)
        };
        if(kind is JunctionCase.SupplyPass or JunctionCase.ExhaustRoundPass or JunctionCase.ExhaustRectangularPass) {
            formula += "\nu = p/(1 − q)";
            arguments += ", u = {3}";
            variables.Add(new("u", "VariablePassVelocityRatio", passRatio));
        }
        if(kind is JunctionCase.SupplyRoundBranch or JunctionCase.SupplyRectangularBranch
            or JunctionCase.ExhaustRoundBranch or JunctionCase.ExhaustRectangularBranch) {
            formula += "\nw = o/q";
            arguments += ", w = {4}";
            variables.Add(new("w", "VariableBranchVelocityRatio", branchRatio));
        }
        if(kind is JunctionCase.ExhaustRoundPass or JunctionCase.ExhaustRectangularPass or JunctionCase.ExhaustMerger) {
            arguments += ", K = {5}";
            variables.Add(new("K", kind == JunctionCase.ExhaustMerger ? "VariableMergerFactor" : "VariableShapeFactor",
                constant));
        }
        variables.Add(new("ζ", "VariableCoefficient", value));
        var substitution = FormattableStringFactory.Create(arguments + "\nζ = " + expression + " = {6}",
            pass, branch, flow, passRatio, branchRatio, constant, value);
        return new ElementCalculation(key, formula, substitution, variables: variables);
    }
}
