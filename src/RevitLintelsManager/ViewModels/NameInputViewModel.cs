using System;

using dosymep.SimpleServices;
using dosymep.WPF.ViewModels;

namespace RevitLintelsManager.ViewModels;

internal class NameInputViewModel : BaseViewModel {
    private readonly ILocalizationService _localization;
    private readonly Func<string, bool> _validate;
    private string _errorText;
    private bool _isValid;
    private string _name;

    /// <summary>Устанавливает заголовок, исходное имя и правило проверки диалога.</summary>
    public NameInputViewModel(
        ILocalizationService localization,
        string title,
        string initialName,
        Func<string, bool> validate) {
        _localization = localization;
        _validate = validate ?? throw new ArgumentNullException(nameof(validate));
        Title = title;
        Name = initialName ?? string.Empty;
    }

    public string Title { get; }

    public bool IsValid {
        get => _isValid;
        private set => RaiseAndSetIfChanged(ref _isValid, value);
    }

    public string Name {
        get => _name;
        set {
            RaiseAndSetIfChanged(ref _name, value);
            IsValid = _validate(value?.Trim() ?? string.Empty);
            ErrorText = IsValid
                ? string.Empty
                : _localization.GetLocalizedString("Dialog.InvalidName");
        }
    }

    public string ErrorText {
        get => _errorText;
        private set => RaiseAndSetIfChanged(ref _errorText, value);
    }
}
