using System.Globalization;

using dosymep.WPF.ViewModels;

using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Rules;

namespace RevitLintelsManager.ViewModels;

internal class LintelRuleViewModel(LintelRule rule) : BaseViewModel {
    private string _minWidthText = rule.MinWidth.ToString(CultureInfo.InvariantCulture);
    private string _maxWidthText = rule.MaxWidth.ToString(CultureInfo.InvariantCulture);
    private string _wallSupportText = rule.WallSupport.ToString(CultureInfo.InvariantCulture);
    private string _lintelType = rule.LintelType;
    private string _errorText;

    public string MinWidthText {
        get => _minWidthText;
        set => RaiseAndSetIfChanged(ref _minWidthText, value);
    }

    public string MaxWidthText {
        get => _maxWidthText;
        set => RaiseAndSetIfChanged(ref _maxWidthText, value);
    }

    public string WallSupportText {
        get => _wallSupportText;
        set => RaiseAndSetIfChanged(ref _wallSupportText, value);
    }

    public string LintelType {
        get => _lintelType;
        set {
            // WPF сбрасывает выбор при смене списка типов. Назначение меняется при выборе типоразмера.
            if(value is not null) {
                RaiseAndSetIfChanged(ref _lintelType, value);
            }
        }
    }

    public string ErrorText {
        get => _errorText;
        set {
            RaiseAndSetIfChanged(ref _errorText, value);
            RaisePropertyChanged(nameof(HasErrors));
        }
    }

    public bool HasErrors => !string.IsNullOrEmpty(ErrorText);

    /// <summary>Проверяет ввод и собирает числовые границы, опирание и целевой тип.</summary>
    public bool TryGetRule(out LintelRule rule) {
        rule = null;
        if(!int.TryParse(MinWidthText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minWidth)
            || !int.TryParse(MaxWidthText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxWidth)
            || !int.TryParse(WallSupportText, NumberStyles.Integer, CultureInfo.InvariantCulture,
                out int wallSupport)) {
            return false;
        }
        rule = new LintelRule(minWidth: minWidth, maxWidth: maxWidth, wallSupport: wallSupport, lintelType: LintelType);
        return true;
    }
}
