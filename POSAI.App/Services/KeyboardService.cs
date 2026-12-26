using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;

namespace POSAI.App.Services;

/// <summary>
/// Global keyboard shortcuts for keyboard-first POS operation.
/// </summary>
public interface IKeyboardService
{
    void RegisterGlobalHotKey(Key key, ModifierKeys modifiers, Action action);
    void UnregisterGlobalHotKey(Key key, ModifierKeys modifiers);
}

public sealed class KeyboardService : IKeyboardService
{
    private readonly Dictionary<(Key Key, ModifierKeys Modifiers), Action> _hotkeys = new();
    private readonly Window _mainWindow;

    public KeyboardService(Window mainWindow) => _mainWindow = mainWindow;

    public void RegisterGlobalHotKey(Key key, ModifierKeys modifiers, Action action)
    {
        var gesture = new KeyGesture(key, modifiers);
        var binding = new InputBinding(new RelayCommand(action), gesture);
        _mainWindow.InputBindings.Add(binding);
        _hotkeys[(key, modifiers)] = action;
    }

    public void UnregisterGlobalHotKey(Key key, ModifierKeys modifiers)
    {
        if (_hotkeys.TryGetValue((key, modifiers), out var action))
        {
            // Find and remove the InputBinding
            for (int i = _mainWindow.InputBindings.Count - 1; i >= 0; i--)
            {
                if (_mainWindow.InputBindings[i] is InputBinding ib &&
                    ib.Command is RelayCommand cmd &&
                    cmd.ExecuteAction == action)
                {
                    _mainWindow.InputBindings.RemoveAt(i);
                    break;
                }
            }
            _hotkeys.Remove((key, modifiers));
        }
    }
}

internal sealed class RelayCommand : ICommand
{
    public Action? ExecuteAction { get; }
    public Func<bool>? CanExecuteFunc { get; }

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        ExecuteAction = execute;
        CanExecuteFunc = canExecute;
    }

    public bool CanExecute(object? parameter) => CanExecuteFunc?.Invoke() ?? true;
    public void Execute(object? parameter) => ExecuteAction?.Invoke();
    public event EventHandler? CanExecuteChanged;
}