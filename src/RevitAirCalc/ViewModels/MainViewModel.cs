using System.Diagnostics;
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
    private bool _isDetailsOpen = true;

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
        ToggleDetailsCommand = RelayCommand.Create(() => IsDetailsOpen = !IsDetailsOpen);
        ExportCommand = RelayCommand.Create(Export, () => _report?.Rows.Count > 0);
    }

    public ICommand ShowElementCommand { get; }
    public ICommand ShowSelectedCommand { get; }
    public ICommand ToggleDetailsCommand { get; }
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
            RaisePropertyChanged(nameof(DetailsSelectionHint));
        }
    }

    public bool HasSelectedElement => SelectedRow?.ElementIds.Count > 0;

    public bool IsDetailsOpen {
        get => _isDetailsOpen;
        set {
            RaiseAndSetIfChanged(ref _isDetailsOpen, value);
            RaisePropertyChanged(nameof(DetailsToggleLabel));
        }
    }

    public string DetailsToggleLabel => Text(IsDetailsOpen ? "HideCalculationDetails" : "ShowCalculationDetails");
    public string? DetailsSelectionHint => HasSelectedElement ? null : Text("SelectReportRow");

    public long? SelectedElementId {
        get => _selectedElementId;
        set {
            RaiseAndSetIfChanged(ref _selectedElementId, value);
            RaisePropertyChanged(nameof(SelectedDetails));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public IReadOnlyList<CalculationDetailGroup> SelectedDetails => SelectedElementId is long id
        && SelectedRow?.Source is { } row
        ? CalculationDetailGroup.Create(row, id, Text, _culture)
        : [];

    /// <summary>
    /// Загружает результат расчёта и строит строки окна.
    /// </summary>
    /// <param name="report">Результат с расчётными величинами и идентификаторами.</param>
    /// <param name="culture">Культура для отображения чисел и подписей.</param>
    public void SetReport(CalculationReport report, CultureInfo culture) {
        _report = report;
        RefreshLanguage(culture);
        SelectedRow ??= Rows.FirstOrDefault(row => row.ElementIds.Count > 0);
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
            .SelectMany(section => new[] { new ReportRowViewModel(section.Key > 0
                    ? Format("SectionHeading", section.Key) : Text("OutsidePath")) }
                .Concat(section.Select(row => new ReportRowViewModel(row, Text, _culture))))
            .ToArray();
        RaisePropertyChanged(nameof(Rows));
        SelectedRow = selectedIndex >= 0 && selectedIndex < Rows.Count ? Rows[selectedIndex] : null;
        if(selectedId.HasValue && SelectedRow?.ElementIds.Contains(selectedId.Value) == true) {
            SelectedElementId = selectedId;
        }
        RaisePropertyChanged(nameof(DetailsToggleLabel));
        RaisePropertyChanged(nameof(DetailsSelectionHint));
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
    /// Запрашивает путь к XLSX, согласует замену файла и предлагает открыть сохранённую книгу.
    /// </summary>
    private void Export() {
        if(_report is null) {
            return;
        }
        var invalidNameChars = Path.GetInvalidFileNameChars();
        string systemName = string.Concat(_report.SystemName.Select(ch => invalidNameChars.Contains(ch) ? '_' : ch));
        var dialog = new SaveFileDialog {
            Filter = "Excel (*.xlsx)|*.xlsx",
            DefaultExt = ".xlsx",
            OverwritePrompt = false,
            FileName = $"Расчет аэродинамики_{systemName}.xlsx"
        };
        while(dialog.ShowDialog() == true) {
            string path = dialog.FileName;
            bool overwrite = File.Exists(path);
            if(overwrite) {
                var result = _messageBox.Show(Text("ExportFileExists"), Text("Title"),
                    MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);
                if(result == MessageBoxResult.No) {
                    dialog.FileName = FindAvailableExportPath(path);
                    continue;
                }
                if(result != MessageBoxResult.Yes) {
                    return;
                }
            }
            try {
                _exporter.Save(path, _report, Text, _culture, overwrite);
            } catch(IOException) when(!overwrite && File.Exists(path)) {
                // Файл мог появиться, пока создавалась книга.
                dialog.FileName = FindAvailableExportPath(path);
                continue;
            } catch(Exception exception) {
                _messageBox.Show(Text("ExportError") + Environment.NewLine + exception.Message, Text("Title"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            OfferToOpenExport(path);
            return;
        }
    }

    /// <summary>Подбирает свободное имя книги в том же каталоге, добавляя номер к имени.</summary>
    private static string FindAvailableExportPath(string path) {
        string directory = Path.GetDirectoryName(path)!;
        string name = Path.GetFileNameWithoutExtension(path);
        string extension = Path.GetExtension(path);
        for(int number = 2; ; number++) {
            string candidate = Path.Combine(directory, $"{name} ({number}){extension}");
            if(!File.Exists(candidate) && !Directory.Exists(candidate)) {
                return candidate;
            }
        }
    }

    /// <summary>По подтверждению пользователя открывает сохранённую книгу в системном приложении.</summary>
    private void OfferToOpenExport(string path) {
        if(_messageBox.Show(Format("OpenExportedFile", Path.GetFileName(path)), Text("Title"),
               MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) {
            return;
        }
        try {
            using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        } catch(Exception exception) {
            _messageBox.Show(Text("OpenExportError") + Environment.NewLine + exception.Message, Text("Title"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
