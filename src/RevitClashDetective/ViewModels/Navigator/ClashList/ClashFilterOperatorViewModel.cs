namespace RevitClashDetective.ViewModels.Navigator.ClashList;

internal class ClashFilterOperatorViewModel(ClashFilterOperator op, string name) {
    public ClashFilterOperator Operator { get; } = op;
    public string Name { get; } = name;
}
