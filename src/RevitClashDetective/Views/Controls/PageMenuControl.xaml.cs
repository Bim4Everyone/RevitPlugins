using System.Windows;
using System.Windows.Input;

using dosymep.SimpleServices;

namespace RevitClashDetective.Views.Controls;

internal partial class PageMenuControl {
    public PageMenuControl() {
        InitializeComponent();
    }

    public PageMenuControl(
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
    }

    public static readonly DependencyProperty AddButtonCommandProperty = RegisterCommand(nameof(AddButtonCommand));
    public static readonly DependencyProperty CopyButtonCommandProperty = RegisterCommand(nameof(CopyButtonCommand));
    public static readonly DependencyProperty RenameButtonCommandProperty =
        RegisterCommand(nameof(RenameButtonCommand));
    public static readonly DependencyProperty RemoveButtonCommandProperty =
        RegisterCommand(nameof(RemoveButtonCommand));
    public static readonly DependencyProperty LoadButtonCommandProperty = RegisterCommand(nameof(LoadButtonCommand));
    public static readonly DependencyProperty SaveButtonCommandProperty = RegisterCommand(nameof(SaveButtonCommand));
    public static readonly DependencyProperty ExportButtonCommandProperty =
        RegisterCommand(nameof(ExportButtonCommand));

    public static readonly DependencyProperty RemoveButtonCommandParameterProperty = DependencyProperty.Register(
        nameof(RemoveButtonCommandParameter),
        typeof(object),
        typeof(PageMenuControl),
        new PropertyMetadata(null));

    public static readonly DependencyProperty ShowSaveChangesPromptProperty = DependencyProperty.Register(
        nameof(ShowSaveChangesPrompt),
        typeof(bool),
        typeof(PageMenuControl),
        new PropertyMetadata(false));

    public static readonly DependencyProperty PageWarningMessageProperty = DependencyProperty.Register(
        nameof(PageWarningMessage),
        typeof(string),
        typeof(PageMenuControl),
        new PropertyMetadata(null));

    public ICommand AddButtonCommand {
        get => (ICommand) GetValue(AddButtonCommandProperty);
        set => SetValue(AddButtonCommandProperty, value);
    }

    public ICommand CopyButtonCommand {
        get => (ICommand) GetValue(CopyButtonCommandProperty);
        set => SetValue(CopyButtonCommandProperty, value);
    }

    public ICommand RenameButtonCommand {
        get => (ICommand) GetValue(RenameButtonCommandProperty);
        set => SetValue(RenameButtonCommandProperty, value);
    }

    public ICommand RemoveButtonCommand {
        get => (ICommand) GetValue(RemoveButtonCommandProperty);
        set => SetValue(RemoveButtonCommandProperty, value);
    }

    public ICommand LoadButtonCommand {
        get => (ICommand) GetValue(LoadButtonCommandProperty);
        set => SetValue(LoadButtonCommandProperty, value);
    }

    public ICommand SaveButtonCommand {
        get => (ICommand) GetValue(SaveButtonCommandProperty);
        set => SetValue(SaveButtonCommandProperty, value);
    }

    public ICommand ExportButtonCommand {
        get => (ICommand) GetValue(ExportButtonCommandProperty);
        set => SetValue(ExportButtonCommandProperty, value);
    }

    public object RemoveButtonCommandParameter {
        get => GetValue(RemoveButtonCommandParameterProperty);
        set => SetValue(RemoveButtonCommandParameterProperty, value);
    }

    public bool ShowSaveChangesPrompt {
        get => (bool) GetValue(ShowSaveChangesPromptProperty);
        set => SetValue(ShowSaveChangesPromptProperty, value);
    }

    public string PageWarningMessage {
        get => (string) GetValue(PageWarningMessageProperty);
        set => SetValue(PageWarningMessageProperty, value);
    }

    private static DependencyProperty RegisterCommand(string name) {
        return DependencyProperty.Register(name, typeof(ICommand), typeof(PageMenuControl), new PropertyMetadata(null));
    }
}
