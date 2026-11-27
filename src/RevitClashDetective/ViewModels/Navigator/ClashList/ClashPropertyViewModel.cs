using System;
using System.Globalization;

namespace RevitClashDetective.ViewModels.Navigator.ClashList;

/// <summary>
/// Свойство коллизии, доступное для столбцов, фильтра и группировки
/// </summary>
internal class ClashPropertyViewModel : IEquatable<ClashPropertyViewModel> {
    private readonly Func<IClashViewModel, object> _getValue;

    /// <param name="key">Уникальный ключ свойства, совпадает с ключом столбца списка</param>
    /// <param name="displayName">Название свойства для пользователя</param>
    /// <param name="groupName">Название группы свойства для пользователя</param>
    /// <param name="group">Группа свойства</param>
    /// <param name="propertyPath">Путь привязки к свойству <see cref="IClashViewModel"/></param>
    /// <param name="getValue">Получение значения свойства</param>
    /// <param name="canGroup">Можно ли группировать коллизии по свойству</param>
    /// <param name="isElementParam">Является ли свойство дополнительным параметром элемента</param>
    public ClashPropertyViewModel(
        string key,
        string displayName,
        string groupName,
        ClashPropertyGroup group,
        string propertyPath,
        Func<IClashViewModel, object> getValue,
        bool canGroup,
        bool isElementParam) {
        if(string.IsNullOrWhiteSpace(key)) {
            throw new ArgumentException(nameof(key));
        }
        if(string.IsNullOrWhiteSpace(propertyPath)) {
            throw new ArgumentException(nameof(propertyPath));
        }

        Key = key;
        DisplayName = displayName;
        GroupName = groupName;
        Group = group;
        PropertyPath = propertyPath;
        _getValue = getValue ?? throw new ArgumentNullException(nameof(getValue));
        CanGroup = canGroup;
        IsElementParam = isElementParam;
    }

    public string Key { get; }

    public string DisplayName { get; }

    public string GroupName { get; }

    public ClashPropertyGroup Group { get; }

    public string PropertyPath { get; }

    public bool CanGroup { get; }

    public bool IsElementParam { get; }

    public object GetValue(IClashViewModel clash) {
        return _getValue(clash);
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
