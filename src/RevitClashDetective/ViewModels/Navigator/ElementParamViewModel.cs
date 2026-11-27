namespace RevitClashDetective.ViewModels.Navigator;

/// <summary>
/// Значения дополнительного параметра у обоих элементов коллизии
/// </summary>
internal class ElementParamViewModel {
    public ElementParamViewModel(string name, string firstValue, string secondValue) {
        Name = name;
        FirstValue = firstValue;
        SecondValue = secondValue;
    }

    public string Name { get; }

    public string FirstValue { get; }

    public string SecondValue { get; }
}
