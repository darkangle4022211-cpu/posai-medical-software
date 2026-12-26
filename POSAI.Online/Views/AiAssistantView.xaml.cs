using System.Collections.Specialized;
using System.Windows.Controls;
using POSAI.App.ViewModels;

namespace POSAI.App.Views;

public partial class AiAssistantView : UserControl
{
    public AiAssistantView()
    {
        InitializeComponent();
        DataContextChanged += (s, e) =>
        {
            if (e.NewValue is AiAssistantViewModel vm)
            {
                vm.Messages.CollectionChanged += OnMessagesCollectionChanged;
            }
        };
    }

    private void OnMessagesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Scroll the ChatScroller to the bottom on new messages
        Dispatcher.BeginInvoke(() =>
        {
            ChatScroller.ScrollToEnd();
        });
    }
}
