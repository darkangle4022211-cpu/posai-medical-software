using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace POSAI.App.Services;

/// <summary>
/// Abstract dialog service for showing message boxes, confirmations, and custom dialogs.
/// </summary>
public interface IDialogService
{
    void ShowMessage(string message, string title = "POSAI", MessageBoxImage icon = MessageBoxImage.Information);
    void ShowError(string message, string title = "Error");
    void ShowWarning(string message, string title = "Warning");
    bool ShowConfirmation(string message, string title = "Confirm", MessageBoxImage icon = MessageBoxImage.Question);
    T? ShowDialog<T>(T viewModel) where T : class;
    Task<T?> ShowDialogAsync<T>(T viewModel) where T : class;
}

public sealed class DialogService : IDialogService
{
    public void ShowMessage(string message, string title = "POSAI", MessageBoxImage icon = MessageBoxImage.Information)
        => MessageBox.Show(Application.Current?.MainWindow, message, title, MessageBoxButton.OK, icon);

    public void ShowError(string message, string title = "Error")
        => ShowMessage(message, title, MessageBoxImage.Error);

    public void ShowWarning(string message, string title = "Warning")
        => ShowMessage(message, title, MessageBoxImage.Warning);

    public bool ShowConfirmation(string message, string title = "Confirm", MessageBoxImage icon = MessageBoxImage.Question)
        => MessageBox.Show(Application.Current?.MainWindow, message, title, MessageBoxButton.YesNo, icon) == MessageBoxResult.Yes;

    public T? ShowDialog<T>(T viewModel) where T : class
    {
        var window = new Window
        {
            Title = viewModel.GetType().Name.Replace("ViewModel", ""),
            Content = CreateViewForViewModel(viewModel),
            Owner = Application.Current?.MainWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            MinWidth = 400,
            MinHeight = 300,
            ResizeMode = ResizeMode.NoResize,
            Background = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFrom("#191A1F")!,
            Foreground = System.Windows.Media.Brushes.White
        };

        window.ShowDialog();
        return viewModel;
    }

    public async Task<T?> ShowDialogAsync<T>(T viewModel) where T : class
        => await Task.Run(() => ShowDialog(viewModel));

    private static FrameworkElement CreateViewForViewModel(object viewModel)
    {
        // Convention: ViewModel name ends with "ViewModel", View ends with "View"
        var vmType = viewModel.GetType();
        var viewTypeName = vmType.FullName!.Replace("ViewModel", "View");
        var viewType = Type.GetType(viewTypeName) ?? vmType.Assembly.GetTypes()
            .FirstOrDefault(t => t.Name == vmType.Name.Replace("ViewModel", "View"));

        if (viewType != null && Activator.CreateInstance(viewType) is FrameworkElement view)
        {
            view.DataContext = viewModel;
            return view;
        }

        // Fallback: ContentControl with DataTemplate (requires DataTemplates registered in App.xaml)
        return new ContentControl { Content = viewModel };
    }
}