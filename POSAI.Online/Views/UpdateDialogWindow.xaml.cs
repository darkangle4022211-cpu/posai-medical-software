using System.Windows;
using POSAI.App.ViewModels;

namespace POSAI.App.Views;

public partial class UpdateDialogWindow : Window
{
    public UpdateDialogWindow(UpdateDialogViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        viewModel.RequestClose += () =>
        {
            DialogResult = false;
            Close();
        };
    }
}
