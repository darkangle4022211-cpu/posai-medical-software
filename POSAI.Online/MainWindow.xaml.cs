using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using POSAI.App.ViewModels;

namespace POSAI.App;

/// <summary>
/// Main window. Wires the F1-F6 / Esc / Del hotkeys in code-behind so they
/// route to the BillingCounter's commands when the billing view is active
/// and to navigation commands otherwise. A clock tick updates the status
/// bar's current time every second.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _vm;
    private readonly DispatcherTimer _clock;

    public MainWindow(MainWindowViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        try
        {
            var iconUri = new Uri("pack://application:,,,/Assets/posai_cloud_icon.png", UriKind.RelativeOrAbsolute);
            this.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(iconUri);
        }
        catch { }

        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => _vm.CurrentTime = DateTime.Now.ToString("ddd yyyy-MM-dd HH:mm:ss");
        _clock.Start();
    }

    // --------------------------------------------------------------------
    //  Global hotkey wiring. We use PreviewKeyDown (not KeyBinding) because
    //  we need conditional routing — F1-F5 only fire when billing is the
    //  active view; F6 fires regardless as a nav shortcut.
    // --------------------------------------------------------------------
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

        var isBilling = _vm.CurrentView is BillingCounterViewModel;

        // Check Ctrl key combinations
        var isCtrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var isAlt  = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;

        if (isCtrl)
        {
            if (e.Key == Key.P)
            {
                _vm.NavigateCommand.Execute("purchase");
                e.Handled = true;
                return;
            }
            if (e.Key == Key.R)
            {
                _vm.NavigateCommand.Execute("returns");
                e.Handled = true;
                return;
            }
            if (e.Key == Key.S)
            {
                _vm.NavigateCommand.Execute("sales_record");
                e.Handled = true;
                return;
            }
            if (e.Key == Key.T)
            {
                _vm.NavigateCommand.Execute("fbr_tax");
                e.Handled = true;
                return;
            }
            if (e.Key == Key.U)
            {
                _vm.NavigateCommand.Execute("users");
                e.Handled = true;
                return;
            }
            if (e.Key == Key.H)
            {
                _vm.NavigateCommand.Execute("support");
                e.Handled = true;
                return;
            }
        }

        // Resolve the actual key (Alt makes WPF report Key.System with the real key in SystemKey)
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // ── Alt+F shortcuts → route to MissingFeatures commands (billing only) ──
        if (isAlt && isBilling && _vm.CurrentView is BillingCounterViewModel bcAlt)
        {
            switch (key)
            {
                case Key.F2: // Refused Sale
                    bcAlt.MissingFeatures.OpenRefusedSaleModalCommand.Execute(bcAlt.BarcodeInput);
                    e.Handled = true;
                    return;
                case Key.F3: // Print Barcode Label
                    if (bcAlt.MissingFeatures.PrintBarcodeLabelCommand.CanExecute(null))
                        bcAlt.MissingFeatures.PrintBarcodeLabelCommand.Execute(null);
                    e.Handled = true;
                    return;
                case Key.F6: // Generic Substitutions
                    if (bcAlt.MissingFeatures.FindGenericSubstitutionsCommand.CanExecute(null))
                        bcAlt.MissingFeatures.FindGenericSubstitutionsCommand.Execute(null);
                    e.Handled = true;
                    return;
                case Key.F7: // Edit Alert Note
                    bcAlt.MissingFeatures.OpenAlertEditModalCommand.Execute(null);
                    e.Handled = true;
                    return;
                case Key.F8: // Save Draft / Open Drafts
                    if (bcAlt.MissingFeatures.IsDraftsDrawerOpen)
                        bcAlt.MissingFeatures.CloseDraftsDrawer();
                    else if (bcAlt.MissingFeatures.SaveAsDraftCommand.CanExecute(null))
                        bcAlt.MissingFeatures.SaveAsDraftCommand.Execute(null);
                    e.Handled = true;
                    return;
            }
        }

        // ── Regular F-key shortcuts (no Alt held) ──
        switch (key)
        {
            case Key.F1:
                if (isBilling) { FocusBarcode(); }
                else { _vm.NavigateCommand.Execute("billing"); }
                e.Handled = true;
                break;
            case Key.F2:
                if (isBilling && _vm.CurrentView is BillingCounterViewModel bc2)
                { if (bc2.HoldBillCommand.CanExecute(null)) bc2.HoldBillCommand.Execute(null); e.Handled = true; }
                break;
            case Key.F3:
                if (isBilling && _vm.CurrentView is BillingCounterViewModel bc3)
                { bc3.SearchMedicineCommand.Execute(string.Empty); e.Handled = true; }
                break;
            case Key.F4:
                if (isBilling && _vm.CurrentView is BillingCounterViewModel bc4)
                { if (bc4.PayCommand.CanExecute(null)) bc4.PayCommand.Execute(null); e.Handled = true; }
                break;
            case Key.F5:
                if (isBilling && _vm.CurrentView is BillingCounterViewModel bc5)
                { if (bc5.ReprintLastCommand.CanExecute(null)) bc5.ReprintLastCommand.Execute(null); e.Handled = true; }
                break;
            case Key.F6:
                _vm.NavigateCommand.Execute("stock");
                e.Handled = true;
                break;
            case Key.F7:
                _vm.NavigateCommand.Execute("batches");
                e.Handled = true;
                break;
            case Key.F8:
                _vm.NavigateCommand.Execute("customers");
                e.Handled = true;
                break;
            case Key.F9:
                _vm.NavigateCommand.Execute("suppliers");
                e.Handled = true;
                break;
            case Key.F10:
                _vm.NavigateCommand.Execute("ai");
                e.Handled = true;
                break;
            case Key.F11:
                _vm.NavigateCommand.Execute("reports");
                e.Handled = true;
                break;
            case Key.F12:
                _vm.NavigateCommand.Execute("backup");
                e.Handled = true;
                break;
            case Key.Escape:
                if (isBilling && _vm.CurrentView is BillingCounterViewModel bc6)
                { bc6.ClearCartCommand.Execute(null); e.Handled = true; }
                break;
            case Key.Delete:
                if (isBilling && _vm.CurrentView is BillingCounterViewModel bc7)
                { /* will be handled by the BillingCounter view's code-behind via SelectedItem */ e.Handled = true; }
                break;
        }
    }

    private void FocusBarcode()
    {
        if (_vm.CurrentView is BillingCounterViewModel) Focus();
        // The actual TextBox focus is handled inside BillingCounterView's
        // Loaded event so we don't reach into its visual tree from here.
    }

    private void NavGroup_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is NavGroup group)
        {
            group.IsExpanded = true;
        }
    }

    private void NavGroup_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is NavGroup group)
        {
            group.IsExpanded = false;
        }
    }

    private void Hyperlink_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        }
        catch { }
    }
}
