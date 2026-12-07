using System.Windows;
using System.Windows.Controls;
using KBrowser.Models;

namespace KBrowser;

/// <summary>Окно настроек: домашняя страница, поисковик, клавиатурная навигация, тема, блокировка рекламы.</summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;

    /// <summary>Итоговые настройки после нажатия «Сохранить».</summary>
    public AppSettings Settings => _settings;

    public SettingsWindow(AppSettings current)
    {
        InitializeComponent();
        _settings = new AppSettings
        {
            HomeUrl = current.HomeUrl,
            SearchTemplate = current.SearchTemplate,
            KeyboardNavEnabled = current.KeyboardNavEnabled,
            Theme = current.Theme,
            AdBlockEnabled = current.AdBlockEnabled
        };

        HomeBox.Text = _settings.HomeUrl;
        SearchBox.Text = _settings.SearchTemplate;
        KbNavCheck.IsChecked = _settings.KeyboardNavEnabled;
        AdBlockCheck.IsChecked = _settings.AdBlockEnabled;
        ThemeBox.SelectedIndex = _settings.Theme == "Dark" ? 1 : 0;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        _settings.HomeUrl = string.IsNullOrWhiteSpace(HomeBox.Text) ? "https://www.google.com" : HomeBox.Text.Trim();
        _settings.SearchTemplate = string.IsNullOrWhiteSpace(SearchBox.Text)
            ? "https://www.google.com/search?q={searchTerms}" : SearchBox.Text.Trim();
        _settings.KeyboardNavEnabled = KbNavCheck.IsChecked == true;
        _settings.AdBlockEnabled = AdBlockCheck.IsChecked == true;
        _settings.Theme = ThemeBox.SelectedIndex == 1 ? "Dark" : "Light";
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}