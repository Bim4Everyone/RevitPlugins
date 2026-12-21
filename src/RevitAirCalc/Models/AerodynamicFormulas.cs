namespace RevitAirCalc.Models;

/// <summary>
/// Расчётный случай узла. Определяется направлением потока, формой сечения и ролью ветви на диктующем пути.
/// </summary>
internal enum JunctionCase {
    SupplyPass, SupplyRoundBranch, SupplyRectangularBranch, SupplySeparation,
    ExhaustRoundPass, ExhaustRectangularPass, ExhaustRoundBranch, ExhaustRectangularBranch, ExhaustMerger
}

/// <summary>
/// Формулы потерь и таблицы КМС, перенесённые из formulas.py.
/// Все аргументы уже приведены к расчётным единицам.
/// </summary>
internal static class AerodynamicFormulas {
    // Строки таблицы сужения ограничены отношением длины к диаметру на выходе.
    private static readonly (double Limit, double[] Values)[] Contraction = [
        (0.1, [0.41, 0.34, 0.27, 0.24]),
        (0.15, [0.39, 0.29, 0.22, 0.18]),
        (double.PositiveInfinity, [0.29, 0.20, 0.15, 0.13])
    ];

    // Строки таблиц расширения ограничены отношением площадей на входе и выходе.
    private static readonly (double Limit, double[] Values)[] RoundExpansion = [
        (0.2, [0.19, 0.32, 0.43, 0.61]), (0.25, [0.17, 0.28, 0.37, 0.49]),
        (0.4, [0.12, 0.19, 0.25, 0.35]), (double.PositiveInfinity, [0.07, 0.1, 0.12, 0.17])
    ];

    private static readonly (double Limit, double[] Values)[] RectangularExpansion = [
        (0.2, [0.31, 0.4, 0.59, 0.69]), (0.25, [0.27, 0.35, 0.52, 0.61]),
        (0.4, [0.18, 0.23, 0.34, 0.4]), (double.PositiveInfinity, [0.09, 0.11, 0.16, 0.19])
    ];

    // Строки задаёт отношение площадей терминала и магистрали, столбцы задаёт отношение их расходов.
    private static readonly (double Limit, double[] Values)[] SideHole = [
        (0.1, [0.1, -0.1, -0.8, -2.6, -6.6]), (0.2, [0.1, 0.2, -0.01, -0.6, -2.1]),
        (0.4, [0.2, 0.3, 0.3, 0.2, -0.2]), (double.PositiveInfinity, [0.2, 0.3, 0.4, 0.4, 0.3])
    ];

    /// <summary>Возвращает среднюю скорость в м/с из расхода в м³/ч и живого сечения в м².</summary>
    /// <param name="flow">Объёмный расход в м³/ч.</param>
    /// <param name="area">Положительная площадь живого сечения в м².</param>
    /// <returns>Средняя скорость в м/с.</returns>
    public static double Velocity(double flow, double area) => flow / (3600 * area);

    /// <summary>Умножает динамическое давление на КМС. Плотность выражена в кг/м³, скорость в м/с, результат в Па.</summary>
    /// <param name="coefficient">Безразмерный КМС с учётом знака.</param>
    /// <param name="density">Плотность воздуха в кг/м³.</param>
    /// <param name="velocity">Средняя скорость в м/с.</param>
    /// <returns>Знаковые потери давления в Па.</returns>
    public static double PressureLoss(double coefficient, double density, double velocity) =>
        coefficient * density * Square(velocity) / 2;

    /// <summary>
    /// Выбирает табличный КМС круглого отвода по границе 85° включительно.
    /// </summary>
    /// <param name="angle">Угол поворота в градусах.</param>
    /// <returns>КМС 0,18 при угле до 85° включительно, иначе 0,33.</returns>
    public static CoefficientLookup RoundElbow(double angle) =>
        new("", "α, °", [(double.PositiveInfinity, [0.18, 0.33])],
            [85, double.PositiveInfinity], 0, angle > 85 ? 1 : 0);

    /// <summary>
    /// Рассчитывает КМС прямоугольного отвода. Размеры и радиус выражены в мм, угол в градусах.
    /// При угле до 60 градусов применяется поправка 0,708.
    /// </summary>
    /// <param name="width">Ширина сечения в мм.</param>
    /// <param name="height">Высота сечения в мм.</param>
    /// <param name="angle">Угол поворота в градусах.</param>
    /// <param name="rounding">Радиус закругления в мм.</param>
    /// <returns>Безразмерный КМС отвода.</returns>
    public static double RectangularElbow(double width, double height, double angle, double rounding) {
        double coefficient = 0.25 * Math.Pow(width / height, 0.25)
            * Square(1.07 * Math.Exp(2 / (2 * (rounding + width / 2) / width + 1)) - 1);
        return angle <= 60 ? 0.708 * coefficient : coefficient;
    }

    /// <summary>
    /// Выбирает КМС сужения по геометрии перехода.
    /// </summary>
    /// <param name="lengthRatio">Отношение длины перехода к диаметру выходного сечения. Для прямоугольного выхода используется эквивалентный диаметр.</param>
    /// <param name="angle">Угол сужения в градусах.</param>
    /// <returns>КМС из таблицы сужений.</returns>
    public static CoefficientLookup Confuser(double lengthRatio, double angle) =>
        Lookup("l/d", "α, °", Contraction, [10, 20, 30, 180], lengthRatio, angle);

    /// <summary>
    /// Выбирает КМС расширения по таблице соответствующей формы.
    /// </summary>
    /// <param name="areaRatio">Отношение входной площади к выходной.</param>
    /// <param name="angle">Угол расширения в градусах.</param>
    /// <param name="round">Признак круглого входного сечения.</param>
    /// <returns>КМС из таблицы круглых или прямоугольных расширений.</returns>
    public static CoefficientLookup Diffuser(double areaRatio, double angle, bool round) => round
        ? Lookup("F₁/F₂", "α, °", RoundExpansion, [16, 24, 30, 180], areaRatio, angle)
        : Lookup("F₁/F₂", "α, °", RectangularExpansion, [20, 24, 32, 180], areaRatio, angle);

    /// <summary>
    /// Выбирает КМС терминала, подключённого как боковое отверстие.
    /// </summary>
    /// <param name="areaRatio">Отношение площади терминала к площади магистрали.</param>
    /// <param name="flowRatio">Отношение расхода терминала к расходу магистрали.</param>
    /// <returns>Безразмерный табличный КМС, в том числе отрицательный.</returns>
    public static CoefficientLookup TerminalSideHole(double areaRatio, double flowRatio) =>
        Lookup("Fₒ/F", "Lₒ/L", SideHole, [0.1, 0.2, 0.3, 0.4, double.PositiveInfinity], areaRatio, flowRatio);

    /// <summary>
    /// Вычисляет КМС тройника, крестовины или врезки по заранее определённым ролям коннекторов.
    /// </summary>
    /// <param name="kind">Расчётный случай узла.</param>
    /// <param name="passArea">Площадь прохода, делённая на площадь общего ствола Fp/Fc.</param>
    /// <param name="branchArea">Площадь ответвления, делённая на площадь общего ствола Fo/Fc.</param>
    /// <param name="branchFlow">Расход ответвления, делённый на расход общего ствола Lo/Lc.</param>
    /// <returns>КМС выбранного прохода или ответвления.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Расчётный случай не предусмотрен перечислением.</exception>
    public static double Junction(JunctionCase kind, double passArea, double branchArea, double branchFlow) =>
        kind switch {
            JunctionCase.SupplyPass => SupplyPass(passArea, branchFlow),
            JunctionCase.SupplyRoundBranch => Square(branchArea / branchFlow) - 0.58 * branchArea / branchFlow
                + 0.54 + 0.025 * branchFlow / branchArea,
            JunctionCase.SupplyRectangularBranch => Square(branchArea / branchFlow) - 0.42 * branchArea / branchFlow
                + 0.81 - 0.06 * branchFlow / branchArea,
            JunctionCase.SupplySeparation => 1 + 0.3 * Square(branchFlow / branchArea),
            JunctionCase.ExhaustRoundPass => ExhaustPass(passArea, branchArea, branchFlow, 1.7),
            JunctionCase.ExhaustRectangularPass => ExhaustPass(passArea, branchArea, branchFlow, 1.5),
            JunctionCase.ExhaustRoundBranch => (-0.7 - 6.05 * Math.Pow(1 - passArea, 3))
                * Square(branchArea / branchFlow) + (1.32 + 3.23 * Square(1 - passArea)) * branchArea / branchFlow
                + 0.5 + 0.42 * passArea - 0.167 * branchFlow / branchArea,
            JunctionCase.ExhaustRectangularBranch => Square(branchArea / branchFlow)
                * (4.1 * Math.Pow(passArea / branchArea, 1.25) * Math.Pow(branchFlow, 1.5)
                * Math.Pow(passArea + branchArea, 0.3 / branchFlow * Math.Sqrt(branchArea / passArea) - 2)
                - 0.5 * passArea / branchArea),
            JunctionCase.ExhaustMerger => ExhaustMerger(branchArea, branchFlow),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

    /// <summary>
    /// Вычисляет КМС прямого прохода при нагнетании.
    /// </summary>
    /// <param name="area">Отношение площади прохода к площади ствола.</param>
    /// <param name="flow">Доля расхода ответвления в расходе ствола.</param>
    /// <returns>КМС прямого прохода.</returns>
    private static double SupplyPass(double area, double flow) {
        // Для тройника с балансом Lp = Lc - Lo это отношение скорости ствола к скорости прохода.
        // Формула крестовины использует то же выражение, хотя часть расхода уходит во вторую ветвь.
        double velocityRatio = area / (1 - flow);
        return 0.45 * Square(velocityRatio) + (0.6 - 1.7 * area) * velocityRatio
            - (0.25 - 0.9 * Square(area)) + 0.19 * ((1 - flow) / area);
    }

    /// <summary>
    /// Вычисляет КМС прямого прохода при всасывании.
    /// </summary>
    /// <param name="passArea">Доля площади прохода относительно ствола.</param>
    /// <param name="branchArea">Доля площади ответвления относительно ствола.</param>
    /// <param name="branchFlow">Доля расхода ответвления относительно ствола.</param>
    /// <param name="constant">Коэффициент формы, равный 1,7 для круглого и 1,5 для прямоугольного прохода.</param>
    /// <returns>КМС прямого прохода.</returns>
    private static double ExhaustPass(double passArea, double branchArea, double branchFlow, double constant) =>
        (1 - Math.Sqrt(passArea) + 0.5 * branchFlow + 0.05)
        * (constant + (1 / (2 * branchArea) - 1) * branchFlow - Math.Sqrt((passArea + branchArea) * branchFlow))
        * Square(passArea / (1 - branchFlow));

    /// <summary>
    /// Вычисляет КМС симметричного слияния с поправкой по площади и расходу ветви.
    /// </summary>
    /// <param name="area">Отношение площади ответвления к площади ствола.</param>
    /// <param name="flow">Доля расхода ответвления в расходе ствола.</param>
    /// <returns>Безразмерный КМС слияния.</returns>
    private static double ExhaustMerger(double area, double flow) {
        double inverseArea = Square(1 / area);
        double factor = 1 + inverseArea + 3 * inverseArea * (Square(flow) - flow);
        return area <= 0.35 ? factor : flow <= 0.4 ? 0.9 * (1 - flow) * factor : 0.55 * factor;
    }

    /// <summary>Выбирает первую включающую верхнюю границу по каждой оси таблицы без интерполяции.</summary>
    /// <param name="rowAxis">Обозначение величины по строкам.</param>
    /// <param name="columnAxis">Обозначение величины по столбцам.</param>
    /// <param name="table">Строки таблицы с включительными верхними границами и значениями в порядке столбцов.</param>
    /// <param name="columns">Включительные верхние границы столбцов по возрастанию.</param>
    /// <param name="row">Входное значение для выбора строки.</param>
    /// <param name="column">Входное значение для выбора столбца.</param>
    /// <returns>Таблица с координатами выбранной ячейки.</returns>
    private static CoefficientLookup Lookup(string rowAxis, string columnAxis,
        (double Limit, double[] Values)[] table, double[] columns, double row, double column) {
        int index = Array.FindIndex(columns, limit => column <= limit);
        int rowIndex = index < 0 ? -1 : Array.FindIndex(table, item => row <= item.Limit);
        if(index >= 0 && rowIndex < 0) {
            throw new InvalidOperationException();
        }
        return new CoefficientLookup(rowAxis, columnAxis, table, columns, rowIndex, index);
    }

    /// <summary>
    /// Возводит число в квадрат.
    /// </summary>
    /// <param name="value">Исходное число.</param>
    /// <returns>Квадрат исходного числа.</returns>
    private static double Square(double value) => value * value;
}
