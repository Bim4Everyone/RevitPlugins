using System;
using System.Threading.Tasks;
using System.Windows.Input;

namespace RevitLintelsManager.Services.Settings;

// Execute команд платформы зависит от RevitAPIUI и глобальных уведомлений.
// Окно настроек использует только сервисы своего контейнера.
internal sealed class SettingsCommand(Action<object> execute, Func<object, bool> canExecute) : ICommand {
    private readonly Func<object, bool> _canExecute = canExecute;
    private readonly Action<object> _execute = execute;
    private readonly Func<object, Task> _executeAsync;
    private bool _isExecuting;

    /// <summary>Создаёт команду с асинхронным действием.</summary>
    public SettingsCommand(Func<object, Task> executeAsync, Func<object, bool> canExecute)
        : this(execute: null, canExecute: canExecute) {
        _executeAsync = executeAsync;
    }

    public event EventHandler CanExecuteChanged {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    /// <inheritdoc />
    public bool CanExecute(object parameter) {
        return !_isExecuting && _canExecute(parameter);
    }

    /// <inheritdoc />
    public async void Execute(object parameter) {
        if(!CanExecute(parameter)) {
            return;
        }

        if(_executeAsync is null) {
            _execute(parameter);
            return;
        }

        _isExecuting = true;
        CommandManager.InvalidateRequerySuggested();
        try {
            await _executeAsync(parameter);
        } finally {
            _isExecuting = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
