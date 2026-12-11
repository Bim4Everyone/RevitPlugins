using System;
using System.Globalization;

namespace RevitClashDetective.ViewModels.Navigator.ClashList;

/// <summary>
/// Свойство коллизии, доступное для столбцов, фильтра и группировки
/// </summary>
internal class ClashPropertyViewModel : IEquatable<ClashPropertyViewModel> {
    private readonly Func<IClashViewModel, object> _getValue;

    /// <param name="key">Уникальный ключ свойства, совпадает с ключом столбца списка</param>
    /// <param name="getValue">Получение значения свойства</param>
    public ClashPropertyViewModel(string key, Func<IClashViewModel, object> getValue) {
        if(string.IsNullOrWhiteSpace(key)) {
            throw new ArgumentException(nameof(key));
        }
        Key = key;
        PropertyPath = key;
        _getValue = getValue ?? throw new ArgumentNullException(nameof(getValue));
    }

    public string Key { get; }

    public string DisplayName { get; set; }

    public ClashPropertyGroup Group { get; set; }

    public string PropertyPath { get; set; }

    public bool CanGroup { get; set; } = true;

    public bool IsElementParam { get; set; }

    public string ColumnHeader { get; set; }

    public string ColumnBindingPath => IsElementParam ? PropertyPath : Key;

    public object GetValue(IClashViewModel clash) {
        return _getValue.Invoke(clash);
    }

    public string GetText(IClashViewModel clash) {
        return Convert.ToString(GetValue(clash), CultureInfo.CurrentCulture) ?? string.Empty;
    }

    public bool Equals(ClashPropertyViewModel other) {
        return other is not null && Key == other.Key;
    }

    public override bool Equals(object obj) {
        return Equals(obj as ClashPropertyViewModel);
    }

    public override int GetHashCode() {
        return Key.GetHashCode();
    }

    public override string ToString() {
        return DisplayName;
    }
}
