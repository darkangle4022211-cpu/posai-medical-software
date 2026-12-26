using System.Windows.Controls;
using POSAI.App.ViewModels;

namespace POSAI.App.Views
{
    public partial class UserManagementView : UserControl
    {
        public UserManagementView()
        {
            InitializeComponent();
            Loaded += async (_, _) =>
            {
                if (DataContext is UserManagementViewModel vm) await vm.InitializeAsync();
            };
        }
    }
}
