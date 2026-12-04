namespace RevitClashDetective.Models;

internal class Check {
    public string Name { get; set; }
    public SelectionConfig FirstSelection { get; set; }
    public SelectionConfig SecondSelection { get; set; }
}
