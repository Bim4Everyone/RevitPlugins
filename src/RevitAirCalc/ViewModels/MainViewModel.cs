using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;

using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using Microsoft.Win32;

using RevitAirCalc.Models;

namespace RevitAirCalc.ViewModels;

internal sealed class MainViewModel : BaseViewModel {
    private readonly ILocalizationService _localization;
    private readonly RevitNavigationService _navigation;
    private readonly ExcelExporter _exporter;
    private readonly IMessageBoxService _messageBox;
    private CultureInfo _culture = CultureInfo.CurrentCulture;
    private CalculationReport? _report;
    private ReportRowViewModel? _selectedRow;
    private long? _selectedElementId;

    /// <summary>
    /// Создаёт модель представления и настраивает команды отчёта.
    /// </summary>
    /// <param name="localization">Ресурсы перевода.</param>
    /// <param name="navigation">Переход к элементам активной модели.</param>
    /// <param name="exporter">Запись расчёта в XLSX.</param>
    /// <param name="messageBox">Диалоги платформы для сообщений об ошибках экспорта.</param>
    public MainViewModel(ILocalizationService localization, RevitNavigationService navigation, ExcelExporter exporter,
        IMessageBoxService messageBox) {
        _localization = localization;
        _navigation = navigation;
        _exporter = exporter;
        _messageBox = messageBox;
        ShowElementCommand = RelayCommand.Create<object>(
            value => { if(value is long id) { _navigation.Show(id); } }, value => value is long);
        ShowSelectedCommand = RelayCommand.Create(ShowSelected, () => SelectedElementId.HasValue);
        ExportCommand = RelayCommand.Create(Export, () => _report?.Rows.Count > 0);
    }

    public ICommand ShowElementCommand { get; }
    public ICommand ShowSelectedCommand { get; }
    public ICommand ExportCommand { get; }
    public IReadOnlyList<ReportRowViewModel> Rows { get; private set; } = [];
    public string SystemName => _report?.SystemName ?? "";
    public string DensityText => _report is null ? "" : Format("Density", _report.Density);
    public string TotalText => _report is null ? "" : Format("Pressure", _report.Total);
    public string ReservedText => _report is null ? "" : Format("Pressure", 1.15 * _report.Total);
    public string Warning => _report?.FailedCount > 0 ? Format("Partial", _report.FailedCount) : "";

    public ReportRowViewModel? SelectedRow {
        get => _selectedRow;
        set {
            if(ReferenceEquals(_selectedRow, value)) {
                return;
            }
            RaiseAndSetIfChanged(ref _selectedRow, value);
            SelectedElementId = value?.ElementIds.Count > 0 ? value.ElementIds[0] : null;
            RaisePropertyChanged(nameof(HasSelectedElement));
        }
    }

    public bool HasSelectedElement => SelectedRow?.ElementIds.Count > 0;

    public long? SelectedElementId {
        get => _selectedElementId;
        set {
            RaiseAndSetIfChanged(ref _selectedElementId, value);
            RaisePropertyChanged(nameof(SelectedDetails));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public string SelectedDetails => SelectedElementId is long id
        && SelectedRow?.Details.TryGetValue(id, out var details) == true
        ? string.Join(Environment.NewLine, new[] { Text(details.SourceKey), details.Formula, details.Substitution }
            .Where(value => !string.IsNullOrEmpty(value)))
        : "";

    /// <summary>
    /// Загружает результат расчёта и строит строки окна.
    /// </summary>
    /// <param name="report">Результат с расчётными величинами и идентификаторами.</param>
    /// <param name="culture">Культура для отображения чисел и подписей.</param>
    public void SetReport(CalculationReport report, CultureInfo culture) {
        _report = report;
        RefreshLanguage(culture);
    }

    /// <summary>
    /// Обновляет подписи, формат чисел и заголовки участков. Восстанавливает выбранную строку и элемент, если они доступны.
    /// </summary>
    /// <param name="culture">Новая культура интерфейса.</param>
    public void RefreshLanguage(CultureInfo culture) {
        _culture = culture;
        if(_report is null) {
            return;
        }
        int selectedIndex = Rows.ToList().IndexOf(SelectedRow!);
        long? selectedId = SelectedElementId;
        Rows = _report.Rows.GroupBy(row => row.Section)
            .SelectMany(section => new[] { new ReportRowViewModel(Format("SectionHeading", section.Key)) }
                .Concat(section.Select(row => new ReportRowViewModel(row, Text, _culture))))
            .ToArray();
        RaisePropertyChanged(nameof(Rows));
        SelectedRow = selectedIndex >= 0 && selectedIndex < Rows.Count ? Rows[selectedIndex] : null;
        if(selectedId.HasValue && SelectedRow?.ElementIds.Contains(selectedId.Value) == true) {
            SelectedElementId = selectedId;
        }
        RaisePropertyChanged(nameof(SystemName));
        RaisePropertyChanged(nameof(DensityText));
        RaisePropertyChanged(nameof(TotalText));
        RaisePropertyChanged(nameof(ReservedText));
        RaisePropertyChanged(nameof(Warning));
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>
    /// Получает локализованную строку отчёта.
    /// </summary>
    /// <param name="key">Имя ресурса без префикса Report.</param>
    /// <returns>Строка из активного словаря.</returns>
    private string Text(string key) => _localization.GetLocalizedString("Report." + key);
    /// <summary>
    /// Подставляет значение в локализованный шаблон с учётом формата чисел.
    /// </summary>
    /// <param name="key">Имя шаблона отчёта.</param>
    /// <param name="value">Значение для подстановки.</param>
    /// <returns>Отформатированная подпись.</returns>
    private string Format(string key, object value) => string.Format(_culture, Text(key), value);

    /// <summary>
    /// Планирует показ выбранного исходного элемента в Revit.
    /// </summary>
    private void ShowSelected() {
        if(SelectedElementId is long id) {
            _navigation.Show(id);
        }
    }

    /// <summary>
    /// Запрашивает путь к XLSX, сохраняет отчёт и сообщает об ошибке записи средствами платформы.
    /// </summary>
    private void Export() {
        if(_report is null) {
            return;
        }
        var dialog = new SaveFileDialog {
            Filter = "Excel (*.xlsx)|*.xlsx",
            DefaultExt = ".xlsx",
            FileName = string.Concat(_report.SystemName.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch))
        };
        if(dialog.ShowDialog() == true) {
            try {
                _exporter.Save(dialog.FileName, _report, Text, _culture);
            } catch(Exception exception) {
                _messageBox.Show(Text("ExportError") + Environment.NewLine + exception.Message, Text("Title"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
