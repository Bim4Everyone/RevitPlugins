using System;

using dosymep.SimpleServices;
using dosymep.WPF.ViewModels;
using dosymep.WpfCore.SimpleServices;

using RevitClashDetective.Services;

namespace RevitClashDetective.ViewModels;

internal class MainWindowViewModel : BaseViewModel, IDisposable {
    private readonly ClashDetectiveSession _session;
    private string _searchSetPreviewName;
    private bool _isSearchSetPreview;

    public MainWindowViewModel(
        IOpenFileDialogService openFileDialogService,
        ISaveFileDialogService saveFileDialogService,
        IMessageBoxService messageBoxService,
        IProgressDialogFactory progressDialogFactory,
        ClashDetectiveSession session) {
        OpenFileDialogService = openFileDialogService
            ?? throw new ArgumentNullException(nameof(openFileDialogService));
        SaveFileDialogService = saveFileDialogService
            ?? throw new ArgumentNullException(nameof(saveFileDialogService));
        MessageBoxService = messageBoxService ?? throw new ArgumentNullException(nameof(messageBoxService));
        ProgressDialogFactory = progressDialogFactory
            ?? throw new ArgumentNullException(nameof(progressDialogFactory));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _session.SearchSetPreviewRequested += OnSearchSetPreviewRequested;
        _session.SearchSetsRequested += OnOtherPageRequested;
        _session.ReportRequested += OnOtherPageRequested;
        _session.ChecksRequested += OnOtherPageRequested;
        ChecksOpenFileDialogService = new WpfOpenFileDialogService {
            Filter = "ClashConfig |*.json"
        };
        ChecksSaveFileDialogService = new WpfSaveFileDialogService {
            AddExtension = true,
            Filter = "ClashConfig |*.json",
            FilterIndex = 1
        };
        SearchSetsOpenFileDialogService = new WpfOpenFileDialogService {
            Filter = "ClashConfig |*.json"
        };
        SearchSetsSaveFileDialogService = new WpfSaveFileDialogService {
            AddExtension = true,
            Filter = "ClashConfig |*.json",
            FilterIndex = 1
        };
    }

    public IOpenFileDialogService OpenFileDialogService { get; }
    public ISaveFileDialogService SaveFileDialogService { get; }
    public IMessageBoxService MessageBoxService { get; }
    public IProgressDialogFactory ProgressDialogFactory { get; }
    public IOpenFileDialogService ChecksOpenFileDialogService { get; }
    public ISaveFileDialogService ChecksSaveFileDialogService { get; }
    public IOpenFileDialogService SearchSetsOpenFileDialogService { get; }
    public ISaveFileDialogService SearchSetsSaveFileDialogService { get; }

    public void SetSearchSetPreview(string name) {
        SearchSetPreviewName = name;
        IsSearchSetPreview = true;
    }

    public void ClearSearchSetPreview() {
        IsSearchSetPreview = false;
    }

    public string SearchSetPreviewName {
        get => _searchSetPreviewName;
        private set => RaiseAndSetIfChanged(ref _searchSetPreviewName, value);
    }

    public bool IsSearchSetPreview {
        get => _isSearchSetPreview;
        private set => RaiseAndSetIfChanged(ref _isSearchSetPreview, value);
    }

    public void Dispose() {
        _session.SearchSetPreviewRequested -= OnSearchSetPreviewRequested;
        _session.SearchSetsRequested -= OnOtherPageRequested;
        _session.ReportRequested -= OnOtherPageRequested;
        _session.ChecksRequested -= OnOtherPageRequested;
    }

    private void OnSearchSetPreviewRequested(object sender, SearchSetPreviewRequestedEventArgs e) {
        SetSearchSetPreview(e.Preview.Name);
    }

    private void OnOtherPageRequested(object sender, EventArgs e) {
        IsSearchSetPreview = false;
    }
}
