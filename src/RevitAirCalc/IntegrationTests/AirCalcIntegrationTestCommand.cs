using System.Globalization;
using System.IO;

using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;

using dosymep.Revit;

using Microsoft.Win32;

using pyRevitLabs.Json;
using pyRevitLabs.Json.Linq;

using RevitAirCalc.Models;

namespace RevitAirCalc.IntegrationTests;

[Transaction(TransactionMode.Manual)]
public sealed class AirCalcIntegrationTestCommand : IExternalCommand {
    private const string Title = "Интеграционный тест RevitAirCalc";
    private const double DensityTolerance = 1e-9;
    private const double ElementLossTolerancePa = 2;

    /// <summary>
    /// Запрашивает манифест и запускает сверку C# с эталонами в открытой модели.
    /// </summary>
    /// <param name="data">Контекст внешней команды Revit.</param>
    /// <param name="message">Выходное сообщение об ошибке или месте сохранения отчёта.</param>
    /// <param name="elements">Набор элементов для сообщения Revit об ошибке. Команда его не заполняет.</param>
    /// <returns>Результат сверки, отмена выбора файла или ошибка.</returns>
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements) {
        var repository = new RevitRepository(data.Application);
        UIDocument? uiDocument = data.Application.ActiveUIDocument;
        if(uiDocument is null || uiDocument.Document.IsFamilyDocument) {
            message = "Откройте расчётную модель Revit.";
            return Result.Failed;
        }

        var dialog = new OpenFileDialog { Filter = "manifest.json|manifest.json", CheckFileExists = true };
        if(dialog.ShowDialog() != true) {
            return Result.Cancelled;
        }

        try {
            return Run(repository, dialog.FileName, ref message);
        } catch(Exception exception) {
            message = exception.Message;
            return Result.Failed;
        }
    }

    /// <summary>
    /// Сверяет модель и плотность воздуха, рассчитывает каждую заданную систему и откатывает её транзакции.
    /// </summary>
    /// <param name="repository">Доступ к открытому документу.</param>
    /// <param name="manifestPath">Путь к манифесту набора эталонов.</param>
    /// <param name="message">Сообщение о несовместимости модели или о результате проверки.</param>
    /// <returns>Успех при полном совпадении или ошибка при обнаружении расхождений.</returns>
    private static Result Run(RevitRepository repository, string manifestPath, ref string message) {
        Document document = repository.Document;
        JObject manifest = Read(manifestPath);
        if(document.ProjectInformation.UniqueId != manifest.Value<string>("project_unique_id")
            || repository.Application.VersionNumber != manifest.Value<string>("revit_version")) {
            message = "Открытая модель или версия Revit не соответствует манифесту.";
            return Result.Failed;
        }
        double density = UnitUtils.ConvertFromInternalUnits(DuctSettings.GetDuctSettings(document).AirDensity,
            UnitTypeId.KilogramsPerCubicMeter);
        if(Math.Abs(manifest.Value<double>("air_density_kg_m3") - density) > DensityTolerance) {
            message = "Плотность воздуха в проекте не совпадает с эталоном.";
            return Result.Failed;
        }

        var ids = manifest["system_ids"]!.Values<long>().ToArray();
        if(ids.Length == 0 || ids.Distinct().Count() != ids.Length) {
            message = "В манифесте требуется непустой список уникальных идентификаторов систем.";
            return Result.Failed;
        }
        // Если выбрана одна система, проверяем только её, чтобы разобрать расхождения перед полным прогоном.
        var selected = repository.ActiveUIDocument.Selection.GetElementIds();
        if(selected.Count == 1 && document.GetElement(selected.First()) is MechanicalSystem) {
            long id = selected.First().GetIdValue();
            if(!ids.Contains(id)) {
                message = "Для выделенной системы отсутствует эталон.";
                return Result.Failed;
            }
            ids = [id];
        }

        var calculator = new AerodynamicsCalculator(repository);
        var discrepancies = new List<string>();
        foreach(long id in ids) {
            string filename = id.ToString(CultureInfo.InvariantCulture) + ".json";
            JObject expected = Read(Path.Combine(Path.GetDirectoryName(manifestPath)!, filename));
            using var group = new TransactionGroup(document, Title);
            if(group.Start() != TransactionStatus.Started) {
                message = "Не удалось открыть группу тестовых транзакций.";
                return Result.Failed;
            }
            try {
                var actual = calculator.Calculate(RevitNavigationService.ToElementId(id), Title);
                Compare(id, expected, actual, discrepancies);
            } catch(Exception exception) {
                discrepancies.Add($"{id}: {exception.Message}");
            } finally {
                if(group.RollBack() != TransactionStatus.RolledBack) {
                    throw new InvalidOperationException("Не удалось откатить тестовые транзакции.");
                }
            }
        }

        if(discrepancies.Count > 0) {
            string path = Path.Combine(Path.GetTempPath(), $"RevitAirCalc-integration-{Guid.NewGuid():N}.txt");
            File.WriteAllLines(path, discrepancies);
            message = $"Расхождений: {discrepancies.Count}. Отчёт: {path}";
            return Result.Failed;
        }
        TaskDialog.Show(Title, $"Систем проверено: {ids.Length}.");
        return Result.Succeeded;
    }

    /// <summary>
    /// Сверяет потери по идентификаторам, независимо от порядка строк и объединения воздуховодов.
    /// </summary>
    /// <param name="id">Идентификатор сравниваемой системы.</param>
    /// <param name="expected">Эталонные потери по ID и итог для диагностики.</param>
    /// <param name="actual">Результат штатного расчёта C#.</param>
    /// <param name="differences">Список, пополняемый описаниями расхождений.</param>
    private static void Compare(long id, JObject expected, CalculationReport actual, List<string> differences) {
        int oldDifferenceCount = differences.Count;
        if(expected.Value<long>("system_id") != id) {
            differences.Add($"{id}: идентификатор системы в эталоне отличается.");
            return;
        }
        if(actual.FailedCount != 0) {
            differences.Add($"{id}: частичный расчёт, ошибок: {actual.FailedCount}.");
        }
        if(expected["elements"] is not JArray elements || elements.Count == 0) {
            differences.Add($"{id}: эталон не содержит потерь по ID элементов.");
            return;
        }
        var baseline = new Dictionary<long, double>();
        foreach(var element in elements) {
            long? elementId = element.Value<long?>("element_id");
            double? loss = element.Value<double?>("pressure_loss_pa");
            if(elementId is not long key || loss is not double value || double.IsNaN(value)
                || double.IsInfinity(value) || baseline.ContainsKey(key)) {
                differences.Add($"{id}: в эталоне есть повторяющийся ID или некорректная запись о потере давления.");
                return;
            }
            baseline.Add(key, value);
        }
        foreach(var element in baseline.OrderBy(item => item.Key)) {
            if(!actual.ElementLosses.TryGetValue(element.Key, out double found)) {
                differences.Add($"{id}, элемент {element.Key}: нет рассчитанных потерь.");
                continue;
            }
            double delta = found - element.Value;
            if(Math.Abs(delta) > ElementLossTolerancePa) {
                differences.Add(FormattableString.Invariant(
                    $"{id}, элемент {element.Key}: эталон {element.Value:R} Па, расчёт {found:R} Па, отклонение {delta:R} Па."));
            }
        }
        foreach(long extra in actual.ElementLosses.Keys.Except(baseline.Keys).OrderBy(key => key)) {
            differences.Add($"{id}, элемент {extra}: отсутствует в эталоне.");
        }
        if(differences.Count > oldDifferenceCount && expected.Value<double?>("total_pressure_loss_pa") is double total) {
            // Итог полезен для разбора, но погрешности отдельных элементов могут в нём складываться.
            int last = differences.Count - 1;
            differences[last] += FormattableString.Invariant($" Итог системы: эталон {total:R} Па, расчёт {actual.Total:R} Па.");
        }
    }

    /// <summary>
    /// Загружает манифест или эталон системы из JSON.
    /// </summary>
    /// <param name="path">Путь к файлу.</param>
    /// <returns>Объект JSON с числовыми данными эталона.</returns>
    private static JObject Read(string path) {
        // Числа из эталона читаются в формате JSON независимо от региональных настроек Revit.
        return JsonConvert.DeserializeObject<JObject>(File.ReadAllText(path))
            ?? throw new InvalidDataException(path);
    }

}
