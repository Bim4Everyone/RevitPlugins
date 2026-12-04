using System;

using dosymep.SimpleServices;
using dosymep.WPF.ViewModels;
using dosymep.WpfCore.SimpleServices;

namespace RevitClashDetective.ViewModels;

internal class MainWindowViewModel : BaseViewModel {
    private string _searchSetPreviewName;
    private bool _isSearchSetPreview;

    public MainWindowViewModel(
        IOpenFileDialogService openFileDialogService,
        ISaveFileDialogService saveFileDialogService,
        IMessageBoxService messageBoxService,
        IProgressDialogFactory progressDialogFactory) {
        OpenFileDialogService = openFileDialogService
            ?? throw new ArgumentNullException(nameof(openFileDialogService));
        SaveFileDialogService = saveFileDialogService
            ?? throw new ArgumentNullException(nameof(saveFileDialogService));
        MessageBoxService = messageBoxService ?? throw new ArgumentNullException(nameof(messageBoxService));
        ProgressDialogFactory = progressDialogFactory
            ?? throw new ArgumentNullException(nameof(progressDialogFactory));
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
}
