using System;

using dosymep.SimpleServices;
using dosymep.WPF.ViewModels;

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
    }

    public IOpenFileDialogService OpenFileDialogService { get; }
    public ISaveFileDialogService SaveFileDialogService { get; }
    public IMessageBoxService MessageBoxService { get; }
    public IProgressDialogFactory ProgressDialogFactory { get; }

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
