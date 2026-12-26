using System;
using System.Windows;
using System.Windows.Input;
using Microsoft.Xaml.Behaviors;

namespace POSAI.App.Behaviors;

/// <summary>
/// Window-level keyboard shortcut hook. Drop this on any UIElement and
/// bind <see cref="Command"/> to a RelayCommand in the view model. The
/// behavior listens to <c>PreviewKeyDown</c> and fires when the bound
/// key + modifier combination is pressed.
/// </summary>
public class KeyboardShortcutBehavior : Behavior<UIElement>
{
    public static readonly DependencyProperty KeyProperty =
        DependencyProperty.Register(nameof(Key), typeof(Key), typeof(KeyboardShortcutBehavior),
            new PropertyMetadata(Key.F1));

    public Key Key { get => (Key)GetValue(KeyProperty); set => SetValue(KeyProperty, value); }

    public static readonly DependencyProperty ModifiersProperty =
        DependencyProperty.Register(nameof(Modifiers), typeof(ModifierKeys), typeof(KeyboardShortcutBehavior),
            new PropertyMetadata(ModifierKeys.None));

    public ModifierKeys Modifiers { get => (ModifierKeys)GetValue(ModifiersProperty); set => SetValue(ModifiersProperty, value); }

    public static readonly DependencyProperty CommandProperty =
        DependencyProperty.Register(nameof(Command), typeof(ICommand), typeof(KeyboardShortcutBehavior));

    public ICommand? Command { get => (ICommand?)GetValue(CommandProperty); set => SetValue(CommandProperty, value); }

    protected override void OnAttached()
    {
        base.OnAttached();
        if (AssociatedObject is UIElement el)
            el.PreviewKeyDown += OnPreviewKeyDown;
    }

    protected override void OnDetaching()
    {
        if (AssociatedObject is UIElement el)
            el.PreviewKeyDown -= OnPreviewKeyDown;
        base.OnDetaching();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key) return;
        var mods = (Keyboard.Modifiers & ~ModifierKeys.Windows) & ~ModifierKeys.None;
        if (mods != Modifiers) return;
        if (Command is null || !Command.CanExecute(null)) return;
        Command.Execute(null);
        e.Handled = true;
    }
}
