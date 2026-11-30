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
/// Несуществующая коллизия, в которой есть только первый элемент
/// </summary>
internal class ImaginaryFirstClashViewModel
    : BaseViewModel, IClashViewModel, IEquatable<ImaginaryFirstClashViewModel> {
    private readonly RevitRepository _revitRepository;
    private readonly ElementViewModel _firstElement;
    private bool _visited;
    private ClashElementParams _elementParams = new([], null, null);

    public ImaginaryFirstClashViewModel(
        RevitRepository revitRepository,
        ElementViewModel firstElement,
        ILocalizationService localizationService) {
        if(localizationService == null) {
            throw new ArgumentNullException(nameof(localizationService));
        }

        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        _firstElement = firstElement ?? throw new ArgumentNullException(nameof(firstElement));
        ClashStatusName = localizationService.GetLocalizedString(
            $"{nameof(RevitClashDetective.Models.Clashes.ClashStatus)}.{ClashStatus}");
        FirstElementVolume = firstElement.ElementVolume;

        FirstId = _firstElement.Element.Id;
        FirstCategory = _firstElement.Element.Category;
        FirstTypeName = _firstElement.Element.Name;
        FirstFamilyName = _firstElement.Element.FamilyName;
        FirstDocumentName = _firstElement.Element.DocumentName;
        FirstLevel = _firstElement.Element.Level;

        AddCommentCommand = RelayCommand.Create(() => { }, () => false);
        RemoveCommentCommand = RelayCommand.Create(() => { }, () => false);
    }

    public ICommand AddCommentCommand { get; }
    public ICommand RemoveCommentCommand { get; }

    public ClashCommentViewModel SelectedComment {
        get => null;
        set { return; }
    }

    public string CommentsTitle => ClashName;

    public string NewCommentBody { get; set; }

    public bool CanEditComments {
        get => false;
        set { return; }
    }

    public ObservableCollection<ClashCommentViewModel> Comments { get; } = [];


    public ClashStatus ClashStatus { get => ClashStatus.Imaginary; set { return; } }

    public long FirstIdValue => FirstId.GetIdValue();

    public long SecondIdValue => SecondId.GetIdValue();

    public bool HasFirstElement => FirstId != ElementId.InvalidElementId;
    public bool HasSecondElement => SecondId != ElementId.InvalidElementId;

    public ClashChunk Chunk { get; set; }

    public string ClashStatusName { get; }

    public string ClashName { get => string.Empty; set { return; } }

    public ElementId FirstId { get; }

    public string FirstTypeName { get; }

    public string FirstFamilyName { get; }

    public string FirstDocumentName { get; }

    public string FirstLevel { get; }

    public string FirstCategory { get; }

    public ElementId SecondId => ElementId.InvalidElementId;

    public IReadOnlyList<string> FirstElementParamValues => _elementParams.FirstValues;

    public IReadOnlyList<string> SecondElementParamValues => _elementParams.SecondValues;

    public IReadOnlyList<ElementParamViewModel> ElementParams => _elementParams.Rows;


    public string SecondTypeName => string.Empty;

    public string SecondFamilyName => string.Empty;

    public string SecondLevel => string.Empty;

    public string SecondDocumentName => string.Empty;

    public string SecondCategory => string.Empty;

    public double FirstElementIntersectionPercentage => 0;

    public double SecondElementIntersectionPercentage => 0;

    public double IntersectionVolume => 0;

    public double FirstElementVolume { get; }

    public double SecondElementVolume => 0;

    public bool ClashDataIsValid => true;

    public bool Visited {
        get => _visited;
        set => RaiseAndSetIfChanged(ref _visited, value);
    }


    public ElementModel GetFirstElement() {
        return _firstElement.Element;
    }

    public ElementModel GetSecondElement() {
        throw new NotSupportedException();
    }

    public ICollection<ElementModel> GetElements() {
        return [GetFirstElement()];
    }

    public bool Equals(ImaginaryFirstClashViewModel other) {
        if(other is null) { return false; }
        return ReferenceEquals(this, other) || _firstElement.Equals(other._firstElement);
    }

    public override bool Equals(object obj) {
        return Equals(obj as ImaginaryFirstClashViewModel);
    }

    public override int GetHashCode() {
        return 1531809236 + EqualityComparer<ElementViewModel>.Default.GetHashCode(_firstElement);
    }

    public void SetElementParams(string[] paramNames) {
        _elementParams = new ClashElementParams(
            paramNames,
            GetFirstElement().GetElement(_revitRepository.DocInfos),
            null);
        RaisePropertyChanged(nameof(FirstElementParamValues));
        RaisePropertyChanged(nameof(SecondElementParamValues));
        RaisePropertyChanged(nameof(ElementParams));
    }
}
