using System.Windows;
using System.Windows.Controls;

namespace LocDex;

public partial class Shell
{
    internal static bool ShowMessage(Window? owner, string message, string title, bool confirm = false,
        string affirmative="Yes",string negative="No")
    {
        // Startup failures can occur before the main window has a handle.
        var parent = owner is { IsVisible: true } ? owner : null;
        var dialog = new Window {
            Title = title, Owner = parent, Width = 490, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = parent == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize
        };
        var body = new StackPanel();
        StyleDialog(dialog, body);
        var text = new TextBox {
            Text = message, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = Math.Min(360, SystemParameters.WorkArea.Height * .55),
            Foreground = Paint("#DDDDDD"), Margin = new(0, 2, 0, 22)
        };
        TextBlock.SetLineHeight(text, 21);
        body.Children.Add(text);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        body.Children.Add(actions);
        var dismiss = new Button {
            Content = confirm ? negative : "OK", MinWidth = 82, Background = Paint("#414141"),
            IsDefault = true, IsCancel = true
        };
        actions.Children.Add(dismiss);
        if (confirm)
        {
            var accept = new Button {
                Content = affirmative, MinWidth = 82, Margin = new(10, 0, 0, 0),
                Background = Paint("#625095"), FontWeight = FontWeights.SemiBold
            };
            accept.Click += (_, _) => dialog.DialogResult = true;
            actions.Children.Add(accept);
        }
        dialog.Loaded += (_, _) => dismiss.Focus();
        return dialog.ShowDialog() == true;
    }
}
