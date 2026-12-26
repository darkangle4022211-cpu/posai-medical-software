using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace POSAI.App.Infrastructure;

/// <summary>
/// A DataGrid subclass that disables default UI Automation peers.
/// This prevents known WPF crashes (e.g. System.ArgumentNullException in DataGridItemAutomationPeer)
/// when collections bound to ItemsSource are cleared/refreshed under active UI Automation.
/// </summary>
public class SafeDataGrid : DataGrid
{
    protected override AutomationPeer? OnCreateAutomationPeer()
    {
        return null;
    }
}
