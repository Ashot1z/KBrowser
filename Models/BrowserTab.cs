using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace KBrowser.Models;

/// <summary>Одна вкладка браузера: представление WebView2 + заголовок + favicon.</summary>
public class BrowserTab : INotifyPropertyChanged
{
    public WebView2 View { get; set; } = new();
    public TabItem? Item { get; set; }
    public bool IsPrivate { get; set; }

    private string _title = "Новая вкладка";
    public string Title
    {
        get => _title;
        set { _title = value; OnPropertyChanged(); Item?.Dispatcher.Invoke(UpdateHeader); }
    }

    private ImageSource? _favicon;
    public ImageSource? Favicon
    {
        get => _favicon;
        set { _favicon = value; OnPropertyChanged(); Item?.Dispatcher.Invoke(UpdateHeader); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>Перерисовывает заголовок вкладки (иконка + название + кнопка закрытия).</summary>
    public void UpdateHeader()
    {
        if (Item == null) return;
        var panel = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };

        if (Favicon != null)
        {
            panel.Children.Add(new System.Windows.Controls.Image
            {
                Source = Favicon,
                Width = 16,
                Height = 16,
                Margin = new System.Windows.Thickness(0, 0, 5, 0)
            });
        }
        else if (IsPrivate)
        {
            panel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = "\U0001F576",  // mask-символ инкогнито
                Margin = new System.Windows.Thickness(0, 0, 5, 0)
            });
        }

        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = Title,
            MaxWidth = 150,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        });

        var close = new System.Windows.Controls.Button
        {
            Content = "\u2715",
            Margin = new System.Windows.Thickness(6, 0, 0, 0),
            Padding = new System.Windows.Thickness(4, 0, 4, 0),
            FontSize = 10,
            ToolTip = "Закрыть вкладку (Ctrl+W)"
        };
        close.Click += (s, e) =>
        {
            if (Item.DataContext is BrowserTab t && MainWindow.Of(t) != null)
                MainWindow.Of(t)!.CloseTabAsync(t);
        };
        panel.Children.Add(close);

        Item.Header = panel;
    }
}