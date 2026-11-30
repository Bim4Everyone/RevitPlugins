using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows.Input;

using Autodesk.Revit.DB;

using dosymep.Revit;

using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using RevitClashDetective.Models;
using RevitClashDetective.Models.Clashes;
using RevitClashDetective.Models.Extensions;

using RevitClashDetective.ViewModels.Navigator.ClashList;

namespace RevitClashDetective.ViewModels.Navigator;

/// <summary>
/// Несуществующая коллизия, в которой есть только второй элемент
/// </summary>
internal class ImaginarySecondClashViewModel
    : BaseViewModel, IClashViewModel, IEquatable<ImaginarySecondClashViewModel> {
    private readonly RevitRepository _revitRepository;
    private readonly ElementViewModel _secondElement;
    private bool _visited;
    private ClashElementParams _elementParams = new([], null, null);

    public ImaginarySecondClashViewModel(
        RevitRepository revitRepository,
        ElementViewModel secondElement,
        ILocalizationService localizationService) {
        if(localizationService == null) {
            throw new ArgumentNullException(nameof(localizationService));
        }

        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        _secondElement = secondElement ?? throw new ArgumentNullException(nameof(secondElement));
        ClashStatusName = localizationService.GetLocalizedString(
            $"{nameof(RevitClashDetective.Models.Clashes.ClashStatus)}.{ClashStatus}");
        SecondElementVolume = secondElement.ElementVolume;

        SecondId = _secondElement.Element.Id;
        SecondCategory = _secondElement.Element.Category;
        SecondTypeName = _secondElement.Element.Name;
        SecondFamilyName = _secondElement.Element.FamilyName;
        SecondDocumentName = _secondElement.Element.DocumentName;
        SecondLevel = _secondElement.Element.Level;

        AddCommentCommand = RelayCommand.Create(() => { }, () => false);
        RemoveCommentCommand = RelayCommand.Create(() => { }, () => false);
    }

    public ICommand AddCommentCommand { get; }
    public ICommand RemoveCommentCommand { get; }

    public ClashCommentViewModel SelectedComment {
        get => null;
        set { return; }
    }

    public string NewCommentBody { get; set; }

    public bool CanEditComments {
        get => false;
        set { return; }
    }

    public string CommentsTitle => ClashName;

    public ObservableCollection<ClashCommentViewModel> Comments { get; } = [];


    public ClashStatus ClashStatus { get => ClashStatus.Imaginary; set { return; } }

    public long FirstIdValue => FirstId.GetIdValue();

    public long SecondIdValue => SecondId.GetIdValue();

    public bool HasFirstElement => FirstId != ElementId.InvalidElementId;
    public bool HasSecondElement => SecondId != ElementId.InvalidElementId;

    public ClashChunk Chunk { get; set; }

    public string ClashStatusName { get; }

    public string ClashName { get => string.Empty; set { return; } }

    public ElementId FirstId => ElementId.InvalidElementId;

    public string FirstTypeName => string.Empty;

    public string FirstFamilyName => string.Empty;

    public string FirstDocumentName => string.Empty;

    public IReadOnlyList<string> FirstElementParamValues => _elementParams.FirstValues;

    public IReadOnlyList<string> SecondElementParamValues => _elementParams.SecondValues;

    public IReadOnlyList<ElementParamViewModel> ElementParams => _elementParams.Rows;


    public string FirstLevel => string.Empty;

    public string FirstCategory => string.Empty;

    public ElementId SecondId { get; }

    public string SecondTypeName { get; }

    public string SecondFamilyName { get; }

    public string SecondLevel { get; }

    public string SecondDocumentName { get; }

    public string SecondCategory { get; }

    public double FirstElementIntersectionPercentage => 0;

    public double SecondElementIntersectionPercentage => 0;

    public double IntersectionVolume => 0;

    public double FirstElementVolume => 0;

    public double SecondElementVolume { get; }

    public bool ClashDataIsValid => true;

    public bool Visited {
        get => _visited;
        set => RaiseAndSetIfChanged(ref _visited, value);
    }


    public ElementModel GetFirstElement() {
        throw new NotSupportedException();
    }

    public ElementModel GetSecondElement() {
        return _secondElement.Element;
    }

    public ICollection<ElementModel> GetElements() {
        return [GetSecondElement()];
    }

    public bool Equals(ImaginarySecondClashViewModel other) {
        if(other is null) { return false; }
        return ReferenceEquals(this, other) || _secondElement.Equals(other._secondElement);
    }

    public override bool Equals(object obj) {
        return Equals(obj as ImaginarySecondClashViewModel);
    }

    public override int GetHashCode() {
        return -701136702 + EqualityComparer<ElementViewModel>.Default.GetHashCode(_secondElement);
    }

    public void SetElementParams(string[] paramNames) {
        _elementParams = new ClashElementParams(
            paramNames,
            null,
            GetSecondElement().GetElement(_revitRepository.DocInfos));
        RaisePropertyChanged(nameof(FirstElementParamValues));
        RaisePropertyChanged(nameof(SecondElementParamValues));
        RaisePropertyChanged(nameof(ElementParams));
    }
}
