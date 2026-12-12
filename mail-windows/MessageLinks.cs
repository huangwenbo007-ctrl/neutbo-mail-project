using System.Windows;
using System.Windows.Controls;

namespace NeutboMail;

internal static class MessageLinks
{
    internal static void Show(Panel panel, MailMessage? message, Button? imageControl = null)
    {
        if (imageControl?.Parent is Panel previousToolbar) previousToolbar.Children.Remove(imageControl);
        panel.Children.Clear();
        var links = MailText.GetLinks(message?.Content, message?.Text);
        panel.Visibility = links.Count == 0 && imageControl == null ? Visibility.Collapsed : Visibility.Visible;
        if (links.Count == 0)
        {
            if (imageControl != null) panel.Children.Add(imageControl);
            return;
        }

        void Open(MailText.MessageLink link)
        {
            try { LoopbackAuthorization.OpenBrowser(link.Address); }
            catch (MailApiException error)
            {
                MessageBox.Show(Window.GetWindow(panel), error.Message, "Neutbo Mail", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        static string Caption(MailText.MessageLink link) =>
            $"{(string.IsNullOrWhiteSpace(link.Label) ? "打开邮件链接" : link.Label)} · {link.Address.IdnHost}";

        var toolbar = new DockPanel();
        if (imageControl != null)
        {
            DockPanel.SetDock(imageControl, Dock.Right);
            toolbar.Children.Add(imageControl);
        }
        if (links.Count > 1)
        {
            var more = new Button
            {
                Content = $"更多链接 ({links.Count - 1}) ▾",
                Style = (Style)panel.FindResource("CommandButton"),
                Margin = new Thickness(8, 0, 0, 0)
            };
            var menu = new ContextMenu { MaxHeight = 360, MaxWidth = 560 };
            foreach (var link in links.Skip(1))
            {
                var item = new MenuItem
                {
                    Header = new TextBlock { Text = Caption(link), TextWrapping = TextWrapping.Wrap, MaxWidth = 435 },
                    ToolTip = link.Address.GetLeftPart(UriPartial.Authority)
                };
                item.Click += (_, _) => Open(link);
                menu.Items.Add(item);
            }
            more.ContextMenu = menu;
            more.Click += (_, _) =>
            {
                menu.PlacementTarget = more;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
            };
            DockPanel.SetDock(more, Dock.Right);
            toolbar.Children.Add(more);
        }

        var first = links[0];
        var open = new Button
        {
            Content = new TextBlock { Text = Caption(first), TextTrimming = TextTrimming.CharacterEllipsis },
            ToolTip = Caption(first),
            Style = (Style)panel.FindResource("CommandButton"),
            Foreground = (System.Windows.Media.Brush)panel.FindResource("Accent"),
            HorizontalContentAlignment = HorizontalAlignment.Left
        };
        open.Click += (_, _) => Open(first);
        toolbar.Children.Add(open);

        panel.Children.Add(new Border
        {
            Child = toolbar,
            CornerRadius = new CornerRadius(8),
            Background = (System.Windows.Media.Brush)panel.FindResource("Chrome"),
            BorderBrush = (System.Windows.Media.Brush)panel.FindResource("Line"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 2, 4, 2)
        });
    }
}
