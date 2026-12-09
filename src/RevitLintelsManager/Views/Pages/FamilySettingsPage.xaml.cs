using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

using dosymep.SimpleServices;

using RevitLintelsManager.ViewModels;

namespace RevitLintelsManager.Views.Pages;

internal partial class FamilySettingsPage {
    /// <summary>Привязывает страницу к выбору семейств и сопоставлению параметров.</summary>
    public FamilySettingsPage(
        SettingsViewModel viewModel,
        ILoggerService loggerService,
        ILanguageService languageService,
        ILocalizationService localizationService,
        IUIThemeService uiThemeService,
        IUIThemeUpdaterService themeUpdaterService)
        : base(
            loggerService,
            languageService,
            localizationService,
            uiThemeService,
            themeUpdaterService) {
        InitializeComponent();
        DataContext = viewModel.FamilySettingsViewModel;
    }

    // Прокручивает список до выбранного семейства после построения контейнеров.
    private void OnLintelFamiliesLoaded(object sender, RoutedEventArgs e) {
        if(sender is not ListBox list) {
            return;
        }

        Dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            () => {
                if(!list.IsLoaded
                   || !list.IsVisible
                   || DataContext is not FamilySettingsViewModel viewModel) {
                    return;
                }

                var family = viewModel.SelectedLintelFamilyViewModel;
                if(family is null
                   || !list.Items.Contains(family)) {
                    return;
                }

                list.ScrollIntoView(family);
                list.UpdateLayout();
                if(list.ItemContainerGenerator.ContainerFromItem(family) is ListBoxItem item) {
                    FindVisualChild<RadioButton>(item)?.Focus();
                    var scrollViewer = FindVisualChild<ScrollViewer>(list);
                    var viewport = scrollViewer is null
                        ? null
                        : FindVisualChild<ScrollContentPresenter>(scrollViewer);
                    if(viewport is not null) {
                        double offset = item.TranslatePoint(new Point(0, item.ActualHeight / 2), viewport).Y
                                        - viewport.ActualHeight / 2;
                        scrollViewer.ScrollToVerticalOffset(scrollViewer.VerticalOffset + offset);
                    }
                }
            });
    }

    // Ищет дочерний элемент нужного типа в визуальном дереве.
    private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject {
        for(int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++) {
            var child = VisualTreeHelper.GetChild(parent, index);
            if(child is T match) {
                return match;
            }

            var nested = FindVisualChild<T>(child);
            if(nested is not null) {
                return nested;
            }
        }

        return null;
    }
}
