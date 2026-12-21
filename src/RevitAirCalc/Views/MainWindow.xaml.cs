using System.Windows;

using dosymep.SimpleServices;

namespace RevitAirCalc.Views;

public partial class MainWindow {
    /// <summary>
    /// Создаёт окно отчёта на базе платформы с локализацией и поддержкой темы Revit.
    /// </summary>
    /// <param name="loggerService">Сервис журнала платформы.</param>
    /// <param name="serializationService">Сериализация положения и размеров окна.</param>
    /// <param name="languageService">Язык интерфейса Revit.</param>
    /// <param name="localizationService">Словари локализованных подписей.</param>
    /// <param name="uiThemeService">Текущая тема интерфейса.</param>
    /// <param name="themeUpdaterService">Применение темы к WPF-окну.</param>
    public MainWindow(
        ILoggerService loggerService,
        ISerializationService serializationService,
        ILanguageService languageService,
        ILocalizationService localizationService,
        IUIThemeService uiThemeService,
        IUIThemeUpdaterService themeUpdaterService)
        : base(loggerService, serializationService, languageService, localizationService, uiThemeService,
            themeUpdaterService) {
        InitializeComponent();
    }

    public override string PluginName => nameof(RevitAirCalc);
    public override string ProjectConfigName => nameof(MainWindow);

    /// <summary>При открытой панели оставляет место для её фиксированной ширины и таблицы.</summary>
    /// <param name="sender">Боковая панель расчёта.</param>
    /// <param name="e">Прежняя и новая видимость панели.</param>
    private void DetailsPane_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        MinWidth = e.NewValue is true ? 1180 : 900;

    /// <summary>
    /// Закрывает окно по кнопке отчёта.
    /// </summary>
    /// <param name="sender">Кнопка закрытия.</param>
    /// <param name="e">Аргументы маршрутизируемого события.</param>
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
