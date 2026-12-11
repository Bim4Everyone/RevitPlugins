using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;

using Autodesk.Revit.DB;

using dosymep.Revit;

using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;
using dosymep.SimpleServices;

using RevitClashDetective.Models;
using RevitClashDetective.Models.Clashes;
using RevitClashDetective.Models.Extensions;


namespace RevitClashDetective.ViewModels.Navigator;
internal class ClashViewModel : BaseViewModel, IClashViewModel, IEquatable<ClashViewModel> {
    private ClashStatus _clashStatus;
    private string _clashName;
    private readonly RevitRepository _revitRepository;
    private readonly ILocalizationService _localizationService;
    private bool _clashDataIsValid;
    private ClashCommentViewModel _selectedComment;
    private bool _canEditComments = true;
    private bool _visited;
    private string _newCommentBody;
    private ClashElementParams _elementParams = new([], null, null);

    public ClashViewModel(RevitRepository revitRepository, ClashModel clash, ILocalizationService localizationService) {
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        _revitRepository = revitRepository;

        ClashName = clash.Name;
        Comments = [..clash.Comments?.Select(c => new ClashCommentViewModel(_revitRepository, c)) ?? []];
        foreach(var comment in Comments) {
            comment.PropertyChanged += OnCommentPropertyChanged;
        }
        Comments.CollectionChanged += OnCommentsCollectionChanged;
        SelectedComment = Comments.FirstOrDefault();

        FirstId = clash.MainElement.Id;
        FirstCategory = clash.MainElement.Category;
        FirstTypeName = clash.MainElement.Name;
        FirstFamilyName = clash.MainElement.FamilyName;
        FirstDocumentName = clash.MainElement.DocumentName;
        FirstLevel = clash.MainElement.Level;

        SecondId = clash.OtherElement.Id;
        SecondCategory = clash.OtherElement.Category;
        SecondTypeName = clash.OtherElement.Name;
        SecondFamilyName = clash.OtherElement.FamilyName;
        SecondLevel = clash.OtherElement.Level;
        SecondDocumentName = clash.OtherElement.DocumentName;

        SetIntersectionData(clash);

        ClashStatus = clash.ClashStatus;
        Clash = clash;
        Clash.SetRevitRepository(_revitRepository);

        AddCommentCommand = RelayCommand.Create(AddComment, CanAddComment);
        RemoveCommentCommand = RelayCommand.Create<ClashCommentViewModel>(RemoveComment, CanRemoveComment);
    }

    /// <summary>
    /// Событие изменения данных коллизии, которые сохраняются в отчет: названия, статуса или комментариев
    /// </summary>
    public event PropertyChangedEventHandler Changed;

    public ICommand AddCommentCommand { get; }

    public ICommand RemoveCommentCommand { get; }

    public ClashStatus ClashStatus {
        get => _clashStatus;
        set {
            if(value != ClashStatus.Imaginary && value != _clashStatus) {
                RaiseAndSetIfChanged(ref _clashStatus, value);
                RaisePropertyChanged(nameof(ClashStatusName));
                Changed?.Invoke(this, new PropertyChangedEventArgs(nameof(ClashStatus)));
            }
        }
    }

    public long FirstIdValue => FirstId.GetIdValue();

    public long SecondIdValue => SecondId.GetIdValue();

    public bool HasFirstElement => FirstId != ElementId.InvalidElementId;
    public bool HasSecondElement => SecondId != ElementId.InvalidElementId;


    public string ClashStatusName => _localizationService.GetLocalizedString($"{nameof(ClashStatus)}.{ClashStatus}");

    public string CommentsTitle => ClashName;

    public string ClashName {
        get => _clashName;
        set {
            if(value != _clashName) {
                RaiseAndSetIfChanged(ref _clashName, value);
                Changed?.Invoke(this, new PropertyChangedEventArgs(nameof(ClashName)));
            }
        }
    }

    public bool ClashDataIsValid {
        get => _clashDataIsValid;
        set => RaiseAndSetIfChanged(ref _clashDataIsValid, value);
    }

    public bool Visited {
        get => _visited;
        set => RaiseAndSetIfChanged(ref _visited, value);
    }

    public ClashCommentViewModel SelectedComment {
        get => _selectedComment;
        set => RaiseAndSetIfChanged(ref _selectedComment, value);
    }

    public string NewCommentBody {
        get => _newCommentBody;
        set => RaiseAndSetIfChanged(ref _newCommentBody, value);
    }

    public bool CanEditComments {
        get => _canEditComments;
        set => RaiseAndSetIfChanged(ref _canEditComments, value);
    }

    public ObservableCollection<ClashCommentViewModel> Comments { get; }

    public ElementId FirstId { get; }

    public string FirstTypeName { get; }

    public string FirstFamilyName { get; }

    public string FirstDocumentName { get; }

    public string FirstLevel { get; }

    public string FirstCategory { get; }

    public ElementId SecondId { get; }

    public string SecondTypeName { get; }

    public string SecondFamilyName { get; }

    public string SecondLevel { get; }

    public string SecondDocumentName { get; }

    public string SecondCategory { get; }

    public IReadOnlyList<string> FirstElementParamValues => _elementParams.FirstValues;

    public IReadOnlyList<string> SecondElementParamValues => _elementParams.SecondValues;

    public IReadOnlyList<ElementParamViewModel> ElementParams => _elementParams.Rows;

    private ClashData ClashData { get; set; }


    /// <summary>
    /// Процент пересечения относительно объема первого элемента коллизии
    /// </summary>
    public double FirstElementIntersectionPercentage { get; private set; }

    /// <summary>
    /// Процент пересечения относительно объема второго элемента коллизии
    /// </summary>
    public double SecondElementIntersectionPercentage { get; private set; }

    /// <summary>
    /// Объем пересечения в м3
    /// </summary>
    public double IntersectionVolume { get; private set; }

    public ClashModel Clash { get; }

    public double FirstElementVolume { get; private set; }

    public double SecondElementVolume { get; private set; }


    public ClashModel GetClashModel() {
        Clash.ClashStatus = ClashStatus;
        Clash.Name = ClashName;
        Clash.Comments = Comments.Select(c => c.GetComment()).ToHashSet();
        return Clash;
    }

    public ElementModel GetFirstElement() {
        return Clash.MainElement;
    }

    public ElementModel GetSecondElement() {
        return Clash.OtherElement;
    }

    public ICollection<ElementModel> GetElements() {
        return [GetFirstElement(), GetSecondElement()];
    }

    public override bool Equals(object obj) {
        return Equals(obj as ClashViewModel);
    }

    public override int GetHashCode() {
        int hashCode = 635569250;
        hashCode = hashCode * -1521134295 + EqualityComparer<ElementId>.Default.GetHashCode(Clash.MainElement.Id);
        hashCode = hashCode * -1521134295 + EqualityComparer<ElementId>.Default.GetHashCode(Clash.OtherElement.Id);
        hashCode = hashCode * -1521134295 + EqualityComparer<string>.Default.GetHashCode(FirstTypeName);
        hashCode = hashCode * -1521134295 + EqualityComparer<string>.Default.GetHashCode(FirstDocumentName);
        hashCode = hashCode * -1521134295 + EqualityComparer<string>.Default.GetHashCode(FirstLevel);
        hashCode = hashCode * -1521134295 + EqualityComparer<string>.Default.GetHashCode(FirstCategory);
        hashCode = hashCode * -1521134295 + EqualityComparer<string>.Default.GetHashCode(SecondTypeName);
        hashCode = hashCode * -1521134295 + EqualityComparer<string>.Default.GetHashCode(SecondLevel);
        hashCode = hashCode * -1521134295 + EqualityComparer<string>.Default.GetHashCode(SecondDocumentName);
        hashCode = hashCode * -1521134295 + EqualityComparer<string>.Default.GetHashCode(SecondCategory);
        return hashCode;
    }

    public bool Equals(ClashViewModel other) {
        return other != null
            && Clash.MainElement.Id == other.Clash.MainElement.Id
            && Clash.OtherElement.Id == other.Clash.OtherElement.Id
            && FirstTypeName == other.FirstTypeName
            && FirstDocumentName == other.FirstDocumentName
            && FirstLevel == other.FirstLevel
            && FirstCategory == other.FirstCategory
            && SecondTypeName == other.SecondTypeName
            && SecondLevel == other.SecondLevel
            && SecondDocumentName == other.SecondDocumentName
            && SecondCategory == other.SecondCategory;
    }

    private void SetIntersectionData(ClashModel clashModel) {
        if(clashModel is null) {
            throw new ArgumentNullException(nameof(clashModel));
        }

        ClashData = clashModel
            .SetRevitRepository(_revitRepository)
            .GetClashData();
        ClashDataIsValid = ClashData.IsValid;

        FirstElementVolume = _revitRepository.ConvertToM3(ClashData.MainElementVolume);
        SecondElementVolume = _revitRepository.ConvertToM3(ClashData.OtherElementVolume);

        IntersectionVolume = Math.Round(_revitRepository.ConvertToM3(ClashData.ClashVolume), 6);
        FirstElementIntersectionPercentage = ClashData.MainElementVolume > 0
            ? Math.Round(ClashData.ClashVolume / ClashData.MainElementVolume * 100, 2)
            : 0;
        SecondElementIntersectionPercentage = ClashData.OtherElementVolume > 0
            ? Math.Round(ClashData.ClashVolume / ClashData.OtherElementVolume * 100, 2)
            : 0;
    }

    public void SetElementParams(string[] paramNames) {
        _elementParams = new ClashElementParams(
            paramNames,
            GetFirstElement().GetElement(_revitRepository.DocInfos),
            GetSecondElement().GetElement(_revitRepository.DocInfos));
        RaisePropertyChanged(nameof(FirstElementParamValues));
        RaisePropertyChanged(nameof(SecondElementParamValues));
        RaisePropertyChanged(nameof(ElementParams));
    }

    public void ResetComments(IEnumerable<ClashCommentViewModel> comments) {
        foreach(var comment in Comments) {
            comment.PropertyChanged -= OnCommentPropertyChanged;
        }
        Comments.Clear();
        foreach(var c in comments) {
            AddComment(c.GetComment());
        }
    }

    private void AddComment(ClashComment comment) {
        int id;
        if(Comments.Count == 0) {
            id = 1;
        } else {
            id = Comments.Max(c => c.Id) + 1;
        }

        comment.Id = id;
        var commentVm = new ClashCommentViewModel(_revitRepository, comment);
        Comments.Add(commentVm);
        SelectedComment = commentVm;
    }

    private void OnCommentsCollectionChanged(object sender, NotifyCollectionChangedEventArgs e) {
        foreach(var comment in e.OldItems?.OfType<ClashCommentViewModel>() ?? []) {
            comment.PropertyChanged -= OnCommentPropertyChanged;
        }
        foreach(var comment in e.NewItems?.OfType<ClashCommentViewModel>() ?? []) {
            comment.PropertyChanged += OnCommentPropertyChanged;
        }
        Changed?.Invoke(this, new PropertyChangedEventArgs($"{nameof(Comments)}.{nameof(Comments.Count)}"));
    }

    private void OnCommentPropertyChanged(object sender, PropertyChangedEventArgs e) {
        if(e.PropertyName == nameof(ClashCommentViewModel.Body)) {
            Changed?.Invoke(this, new PropertyChangedEventArgs(nameof(Comments)));
        }
    }

    private void AddComment() {
        AddComment(new ClashComment() {
            Author = _revitRepository.UiApplication.Application.Username,
            Body = NewCommentBody.Trim(),
            CreatedDate = DateTime.Now
        });
        NewCommentBody = string.Empty;
    }

    private bool CanAddComment() {
        return CanEditComments && !string.IsNullOrWhiteSpace(NewCommentBody);
    }

    private void RemoveComment(ClashCommentViewModel comment) {
        Comments.Remove(comment);
        SelectedComment = Comments.FirstOrDefault();
    }

    private bool CanRemoveComment(ClashCommentViewModel comment) {
        return comment != null;
    }
}
