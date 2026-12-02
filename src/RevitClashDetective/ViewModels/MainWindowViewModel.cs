using System;

using dosymep.SimpleServices;
using dosymep.WPF.ViewModels;
using dosymep.WpfCore.SimpleServices;

namespace RevitClashDetective.ViewModels;

internal class MainWindowViewModel : BaseViewModel {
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
}
