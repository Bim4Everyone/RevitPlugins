using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.Services;

/// <summary>Единый расчёт по независимым снимкам исходного документа.</summary>
internal interface ILintelCalculationService {
    /// <summary>Готовит тип, положение, параметры и причины неприменимости для одного проёма.</summary>
    /// <param name="match">Снимок проёма и его связь с существующей перемычкой.</param>
    /// <param name="facts">Стена выреза, факты над проёмом и измерения бокового опирания.</param>
    /// <param name="family">Доступность типа, сопоставлений и семантики семейства.</param>
    /// <param name="config">Неизменяемый снимок настроек и правил сессии.</param>
    /// <returns>Эталон для установки, замены и сравнения.</returns>
    LintelCalculation Calculate(
        OpeningLintelMatch match,
        (ManagerWallSnapshot Wall, AboveOpeningFacts Above, OpeningBearingFacts Sides) facts,
        LintelFamilyFacts family,
        ManagerConfigSnapshot config);

    /// <summary>Сравнивает существующую перемычку с единым расчётом и прочитанными фактами пары.</summary>
    /// <param name="pair">Подтверждённая или смещённая пара с результатом чтения замка.</param>
    /// <param name="calculation">Тот же эталон, который используется при подборе.</param>
    /// <param name="config">Настройки текущей сессии, в том числе целевая стадия создания.</param>
    /// <returns>Отдельные отличия и причины недоступного сравнения.</returns>
    LintelComparison Compare(OpeningLintelMatch pair, LintelCalculation calculation, ManagerConfigSnapshot config);
}
