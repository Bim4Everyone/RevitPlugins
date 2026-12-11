using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

using dosymep.SimpleServices;

namespace RevitLintelsManager.Services.Settings;

internal class SettingsCommandFactory(
    IMessageBoxService messages,
    ILoggerService logger,
    ILocalizationService localization) : ISettingsCommandFactory {
    /// <inheritdoc />
    public ICommand Create(Action execute, Func<bool> canExecute = null) {
        return new SettingsCommand(_ => Execute(execute), _ => canExecute?.Invoke() ?? true);
    }

    /// <inheritdoc />
    public ICommand Create<T>(Action<T> execute, Func<T, bool> canExecute = null) {
        return new SettingsCommand(
            parameter => Execute(() => execute((T) parameter)),
            parameter => parameter is T value && (canExecute?.Invoke(value) ?? true));
    }

    /// <inheritdoc />
    public ICommand CreateAsync(Func<Task> execute, Func<bool> canExecute = null) {
        return new SettingsCommand(_ => ExecuteAsync(execute), _ => canExecute?.Invoke() ?? true);
    }

    /// <inheritdoc />
    public ICommand CreateAsync<T>(Func<T, Task> execute, Func<T, bool> canExecute = null) {
        return new SettingsCommand(
            parameter => ExecuteAsync(() => execute((T) parameter)),
            parameter => parameter is T value && (canExecute?.Invoke(value) ?? true));
    }

    // Выполняет действие с обработкой отмены и ошибок.
    private void Execute(Action execute) {
        try {
            execute();
        } catch(OperationCanceledException) {
            // Отмена операции не требует глобального уведомления платформы.
        } catch(Autodesk.Revit.Exceptions.OperationCanceledException) {
            // Отмена выбора в Revit.
        } catch(Exception exception) {
            ShowError(exception);
        }
    }

    // Ожидает действие с обработкой отмены и ошибок.
    private async Task ExecuteAsync(Func<Task> execute) {
        try {
            await execute();
        } catch(OperationCanceledException) {
            // Отмена операции не требует глобального уведомления платформы.
        } catch(Autodesk.Revit.Exceptions.OperationCanceledException) {
            // Отмена выбора в Revit.
        } catch(Exception exception) {
            ShowError(exception);
        }
    }

    // Записывает ошибку в журнал и показывает сообщение.
    private void ShowError(Exception exception) {
        string title = localization.GetLocalizedString("Common.Error");
        logger.Warning(exception, title);
        messages.Show(
            localization.GetLocalizedString("Common.OperationFailed", exception.Message),
            title,
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }
}
