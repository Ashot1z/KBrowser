using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KBrowser.Models;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace KBrowser;

/// <summary>
/// Главное окно KBrowser — настольного веб-браузера с клавиатурной навигацией.
/// Платформа: .NET 8 / WPF / WebView2 (Chromium).
/// </summary>
public partial class MainWindow : Window
{
    // ---------- Хранилища и настройки ----------
    private readonly JsonStore<HistoryEntry> _history = new("history.json");
    private readonly JsonStore<BookmarkEntry> _bookmarks = new("bookmarks.json");
    private AppSettings _settings = new();
    private string _settingsPath = "";
    private string _sessionPath = "";

    // ---------- WebView2 ----------
    private CoreWebView2Environment? _env;
    private string _keyboardNavJs = "";
    private bool _findStarted;                 // поиск по странице уже начат

    // ---------- Вкладки ----------
    private readonly List<BrowserTab> _tabs = new();
    private bool _syncingAddress;              // адресная строка обновляется из кода

    // ---------- Рекламе-блок ----------
    private static readonly string[] AdDomains =
    {
        "doubleclick.net", "googlesyndication.com", "adservice.google.com",
        "adnxs.com", "adsystem.com", "adsrvr.org", "taboola.com",
        "outbrain.com", "criteo.com", "popads.net", "popcash.net",
        "an.yandex.ru", "mc.yandex.ru", "top-fwz1.mail.ru"
    };

    // Статический доступ к окну из заголовков вкладок
    public static MainWindow? Of(BrowserTab t) => Application.Current?.MainWindow as MainWindow;

    private BrowserTab? ActiveTab => TabCtrl.SelectedItem is TabItem { DataContext: BrowserTab t } ? t : null;

    // ============================================================
    //  ИНИЦИАЛИЗАЦИЯ
    // ============================================================
    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KBrowser");
        Directory.CreateDirectory(appData);
        _settingsPath = Path.Combine(appData, "settings.json");
        _sessionPath = Path.Combine(appData, "session.json");

        LoadSettings();
        ApplyTheme();

        // Скрипт клавиатурной навигации (вшит в ресурс сборки)
        _keyboardNavJs = ReadEmbeddedJs();

        // Общее окружение WebView2 (данные пользователя — в локальном профиле приложения)
        _env = await CoreWebView2Environment.CreateAsync(
            browserExecutableFolder: null,
            userDataFolder: Path.Combine(appData, "WebView2"));

        // Восстанавливаем сессию или открываем домашнюю страницу
        var session = LoadSession();
        if (session.Count > 0)
        {
            foreach (var url in session)
                await CreateTabAsync(url);
        }
        else
        {
            await CreateTabAsync(_settings.HomeUrl);
        }

        StatusText.Text = $"Готово · вкладок: {_tabs.Count} · клавиатурная навигация: {(_settings.KeyboardNavEnabled ? "вкл" : "выкл")}";
    }

    private static string ReadEmbeddedJs()
    {
        using var stream = typeof(MainWindow).Assembly
            .GetManifestResourceStream("KBrowser.Scripts.keyboard-nav.js");
        using var reader = new StreamReader(stream!);
        return reader.ReadToEnd();
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsPath))
                _settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsPath)) ?? new();
        }
        catch { _settings = new(); }
    }

    private void SaveSettings()
    {
        try { File.WriteAllText(_settingsPath, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true })); }
        catch { }
    }

    private List<string> LoadSession()
    {
        try
        {
            if (File.Exists(_sessionPath))
            {
                var dto = JsonSerializer.Deserialize<SessionDto>(File.ReadAllText(_sessionPath));
                return dto?.Urls ?? new();
            }
        }
        catch { }
        return new();
    }

    private class SessionDto { public List<string> Urls { get; set; } = new(); }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        // Сохраняем сессию: адреса открытых вкладок (кроме приватных)
        try
        {
            var dto = new SessionDto
            {
                Urls = _tabs.Where(t => !t.IsPrivate)
                            .Select(t => t.View.CoreWebView2?.Source ?? "")
                            .Where(u => u.Length > 0 && !u.StartsWith("about:"))
                            .ToList()
            };
            if (dto.Urls.Count == 0) File.Delete(_sessionPath);
            else File.WriteAllText(_sessionPath, JsonSerializer.Serialize(dto));
        }
        catch { }
    }

    // ============================================================
    //  ВКЛАДКИ
    // ============================================================
    private async Task<BrowserTab> CreateTabAsync(string? url, bool incognito = false)
    {
        var tab = new BrowserTab { IsPrivate = incognito };
        tab.View = new WebView2();

        if (incognito)
        {
            // Приватный режим: WebView2 создаёт контроллер без сохранения истории/кук
            tab.View.CreationProperties = new CoreWebView2CreationProperties
            {
                IsInPrivateModeEnabled = true
            };
        }

        var item = new TabItem { Content = tab.View, DataContext = tab };
        tab.Item = item;
        tab.UpdateHeader();

        _tabs.Add(tab);
        TabCtrl.Items.Add(item);
        TabCtrl.SelectedItem = item;

        await InitializeTabAsync(tab);
        NavigateTo(tab, url ?? _settings.HomeUrl);
        tab.View.Focus();
        return tab;
    }

    private async Task InitializeTabAsync(BrowserTab tab)
    {
        await tab.View.EnsureCoreWebView2Async(_env);
        var cwv = tab.View.CoreWebView2;

        // Скрипт клавиатурной навигации — выполняется в каждом новом документе
        await cwv.AddScriptToExecuteOnDocumentCreatedAsync(_keyboardNavJs);
        ApplyKeyboardNavFlag(cwv);

        // ----- события -----
        cwv.DocumentTitleChanged += (s, _) =>
        {
            tab.Title = string.IsNullOrWhiteSpace(cwv.DocumentTitle) ? "Без названия" : cwv.DocumentTitle;
            UpdateWindowTitle();
        };

        cwv.SourceChanged += (s, _) =>
        {
            if (ActiveTab == tab && !_syncingAddress)
            {
                _syncingAddress = true;
                AddressBox.Text = cwv.Source ?? "";
                _syncingAddress = false;
            }
        };

        cwv.NavigationStarting += (s, e) => ShowLoadingBar();

        // Блокировка рекламы: подменяем ответ пустым 204 (простой список доменов)
        cwv.WebResourceRequested += (s, e) =>
        {
            if (!_settings.AdBlockEnabled) return;
            try
            {
                if (IsAdUrl(e.Request.Uri))
                {
                    e.Response = cwv.Environment.CreateWebResourceResponse(null, 204, "Blocked by KBrowser", "");
                    StatusText.Text = "Заблокирован рекламный запрос: " + ShortHost(e.Request.Uri);
                }
            }
            catch { }
        };

        cwv.NavigationCompleted += (s, e) =>
        {
            HideLoadingBar();
            var uri = cwv.Source ?? "";
            if (!tab.IsPrivate && e.IsSuccess && !uri.StartsWith("about:") && !uri.StartsWith("data:"))
            {
                _history.Items.Add(new HistoryEntry { Url = uri, Title = tab.Title });
                if (_history.Items.Count > 1000) _history.Items.RemoveRange(0, _history.Items.Count - 1000);
                _history.Save();
                if (SidePanel.Visibility == Visibility.Visible && HistoryRadio.IsChecked == true)
                    RefreshHistoryList();
            }
            UpdateNavButtons();
        };

        // Favicon: событие + асинхронное получение картинки
        cwv.FaviconChanged += async (s, _) =>
        {
            try
            {
                using var stream = await cwv.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                if (stream != null)
                    tab.Favicon = BitmapFrame.Create(stream);
            }
            catch { /* фавиконки иногда недоступны — не критично */ }
        };

        // Новые окна (target=_blank) открываем новыми вкладками
        cwv.NewWindowRequested += (s, ev) =>
        {
            ev.Handled = true;
            _ = CreateTabAsync(ev.Uri);
        };

        // Загрузки: автоматически сохраняем в папку «Загрузки»
        cwv.DownloadStarting += (s, ev) =>
        {
            var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            var op = ev.DownloadOperation;
            string fileName = "file";
            try
            {
                var u = new Uri(op.Uri);
                fileName = Path.GetFileName(Uri.UnescapeDataString(u.AbsolutePath));
                if (string.IsNullOrEmpty(fileName)) fileName = "file";
            }
            catch { }

            ev.ResultFilePath = Path.Combine(downloads, fileName);
            ev.Handled = true;
            StatusText.Text = $"Скачивание: {fileName} → {downloads}";

            op.StateChanged += (s2, _) =>
            {
                if (op.State == CoreWebView2DownloadState.Completed)
                    Dispatcher.Invoke(() => StatusText.Text = $"Загружено: {fileName}");
            };
        };

        // Горячие клавиши из JS-скрипта (postMessage)
        cwv.WebMessageReceived += (s, ev) =>
        {
            try
            {
                var msg = JsonDocument.Parse(ev.WebMessageAsJson);
                if (msg.RootElement.TryGetProperty("cmd", out var cmd))
                    HandleCommand(tab, cmd.GetString() ?? "");
            }
            catch { }
        };

        UpdateNavButtons();
    }

    /// <summary>Передаёт странице флаг включения клавиатурной навигации.</summary>
    private async void ApplyKeyboardNavFlag(CoreWebView2 cwv)
    {
        try
        {
            await cwv.ExecuteScriptAsync(
                $"window.__kbEnabled = {(_settings.KeyboardNavEnabled ? "true" : "false")};");
        }
        catch { }
    }

    private static bool IsAdUrl(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u)) return false;
        var host = u.Host.ToLowerInvariant();
        return AdDomains.Any(d => host.EndsWith(d, StringComparison.OrdinalIgnoreCase) || host.Contains(d));
    }

    private static string ShortHost(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var u) ? u.Host : uri;

    // ---------- Команды (из JS postMessage и из WPF KeyDown) ----------
    private void HandleCommand(BrowserTab tab, string cmd)
    {
        switch (cmd)
        {
            case "newtab":    _ = CreateTabAsync(_settings.HomeUrl); break;
            case "closetab":  CloseTabAsync(tab); break;
            case "address":   FocusAddress(); break;
            case "find":      ShowFindBar(); break;
            case "reload":    tab.View.CoreWebView2?.Reload(); break;
            case "back":      if (tab.View.CoreWebView2?.CanGoBack == true) tab.View.CoreWebView2.GoBack(); break;
            case "forward":   if (tab.View.CoreWebView2?.CanGoForward == true) tab.View.CoreWebView2.GoForward(); break;
            case "zoomin":    ZoomTab(tab, +0.1); break;
            case "zoomout":   ZoomTab(tab, -0.1); break;
            case "zoomreset": tab.View.ZoomFactor = 1.0; break;
        }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        // Работает, когда фокус в элементах самого окна (адресная строка, панели)
        if (ActiveTab == null) return;
        if (e.Key == Key.F5) { HandleCommand(ActiveTab, "reload"); e.Handled = true; }
        else if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.T: HandleCommand(ActiveTab, "newtab");   e.Handled = true; break;
                case Key.W: HandleCommand(ActiveTab, "closetab"); e.Handled = true; break;
                case Key.L: HandleCommand(ActiveTab, "address");  e.Handled = true; break;
                case Key.F: HandleCommand(ActiveTab, "find");     e.Handled = true; break;
                case Key.R: HandleCommand(ActiveTab, "reload");   e.Handled = true; break;
            }
        }
    }

    private void ZoomTab(BrowserTab tab, double delta)
    {
        tab.View.ZoomFactor = Math.Clamp(Math.Round(tab.View.ZoomFactor + delta, 2), 0.25, 5.0);
        StatusText.Text = $"Масштаб: {tab.View.ZoomFactor:P0}";
    }

    private void FocusAddress()
    {
        AddressBox.Focus();
        AddressBox.SelectAll();
    }

    // ---------- Управление вкладками ----------
    public void CloseTabAsync(BrowserTab tab)
    {
        int idx = _tabs.IndexOf(tab);
        if (idx < 0) return;

        _tabs.Remove(tab);
        TabCtrl.Items.Remove(tab.Item);

        if (_tabs.Count == 0)
            _ = CreateTabAsync(_settings.HomeUrl);
        else
            TabCtrl.SelectedIndex = Math.Min(idx, _tabs.Count - 1);
    }

    private void TabCtrl_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count == 0) return;
        var tab = (e.AddedItems[0] as TabItem)?.DataContext as BrowserTab;
        if (tab == null) return;

        _syncingAddress = true;
        AddressBox.Text = tab.View.CoreWebView2?.Source ?? "";
        _syncingAddress = false;

        UpdateNavButtons();
        UpdateWindowTitle();
        tab.View.Focus();
    }

    private void UpdateNavButtons()
    {
        var c = ActiveTab?.View.CoreWebView2;
        BackBtn.IsEnabled = c?.CanGoBack == true;
        ForwardBtn.IsEnabled = c?.CanGoForward == true;
    }

    private void UpdateWindowTitle()
    {
        var t = ActiveTab;
        if (t == null) { Title = "KBrowser"; return; }
        Title = (t.IsPrivate ? "[инкогнито] " : "") + $"{t.Title} — KBrowser";
    }

    // ============================================================
    //  НАВИГАЦИЯ
    // ============================================================
    private void NavigateTo(BrowserTab tab, string url)
    {
        var c = tab.View.CoreWebView2;
        if (c == null) return;

        if (!url.Contains("://") && !url.StartsWith("about:"))
            url = "https://" + url;

        try { c.Navigate(url); }
        catch (Exception ex) { StatusText.Text = "Ошибка перехода: " + ex.Message; }
    }

    private void AddressBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Go_Click(sender, e);
        else if (e.Key == Key.Escape) ActiveTab?.View.Focus();
    }

    private void Go_Click(object sender, RoutedEventArgs e)
    {
        var tab = ActiveTab;
        if (tab == null) return;

        string text = AddressBox.Text.Trim();
        if (text.Length == 0) return;

        string url = LooksLikeUrl(text)
            ? text
            : _settings.SearchTemplate.Replace("{searchTerms}", Uri.EscapeDataString(text));

        NavigateTo(tab, url);
        tab.View.Focus();
    }

    /// <summary>Эвристика: это URL или поисковый запрос?</summary>
    private static bool LooksLikeUrl(string s)
    {
        if (s.StartsWith("http://") || s.StartsWith("https://") ||
            s.StartsWith("file://") || s.StartsWith("about:"))
            return true;
        if (s.Contains(' ')) return false;
        return s.Contains('.');   // наличие точки — типичный домен
    }

    private void Back_Click(object sender, RoutedEventArgs e) { var c = ActiveTab?.View.CoreWebView2; if (c?.CanGoBack == true) c.GoBack(); }
    private void Forward_Click(object sender, RoutedEventArgs e) { var c = ActiveTab?.View.CoreWebView2; if (c?.CanGoForward == true) c.GoForward(); }
    private void Reload_Click(object sender, RoutedEventArgs e) { ActiveTab?.View.CoreWebView2?.Reload(); }
    private void Home_Click(object sender, RoutedEventArgs e) { if (ActiveTab != null) NavigateTo(ActiveTab, _settings.HomeUrl); }
    private void NewTab_Click(object sender, RoutedEventArgs e) => _ = CreateTabAsync(_settings.HomeUrl);

    // ============================================================
    //  ИНДИКАТОР ЗАГРУЗКИ
    // ============================================================
    private void ShowLoadingBar()
    {
        LoadingBar.IsIndeterminate = true;
        LoadingBar.Visibility = Visibility.Visible;
    }

    private void HideLoadingBar()
    {
        LoadingBar.IsIndeterminate = false;
        LoadingBar.Value = 0;
        LoadingBar.Visibility = Visibility.Collapsed;
    }

    // ============================================================
    //  ЗАКЛАДКИ
    // ============================================================
    private void Bookmark_Click(object sender, RoutedEventArgs e)
    {
        var tab = ActiveTab;
        if (tab == null) return;
        var url = tab.View.CoreWebView2?.Source;
        if (string.IsNullOrEmpty(url) || url.StartsWith("about:")) return;

        var existing = _bookmarks.Items.FirstOrDefault(b => b.Url == url);
        if (existing != null)
        {
            _bookmarks.Items.Remove(existing);
            StatusText.Text = "Закладка удалена";
        }
        else
        {
            _bookmarks.Items.Add(new BookmarkEntry { Url = url, Title = tab.Title });
            StatusText.Text = "Закладка добавлена: " + tab.Title;
        }
        _bookmarks.Save();
        if (SidePanel.Visibility == Visibility.Visible && HistoryRadio.IsChecked == false)
            RefreshBookmarkList();
    }

    // ============================================================
    //  БОКОВАЯ ПАНЕЛЬ: ИСТОРИЯ / ЗАКЛАДКИ
    // ============================================================
    private void TogglePanel_Click(object sender, RoutedEventArgs e)
    {
        SidePanel.Visibility = SidePanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed : Visibility.Visible;
        RefreshPanel();
    }

    private void PanelTab_Changed(object sender, RoutedEventArgs e) => RefreshPanel();

    private void RefreshPanel()
    {
        // Во время инициализации XAML списки могут ещё не существовать
        if (HistoryList == null || BookmarkList == null) return;

        if (HistoryRadio.IsChecked == true)
        {
            HistoryList.Visibility = Visibility.Visible;
            BookmarkList.Visibility = Visibility.Collapsed;
            PanelClearBtn.Content = "Очистить историю";
            RefreshHistoryList();
        }
        else
        {
            HistoryList.Visibility = Visibility.Collapsed;
            BookmarkList.Visibility = Visibility.Visible;
            PanelClearBtn.Content = "Удалить все закладки";
            RefreshBookmarkList();
        }
    }

    private void RefreshHistoryList()
    {
        HistoryList.ItemsSource = null;
        HistoryList.ItemsSource = _history.Items
            .OrderByDescending(h => h.Visited)
            .Take(300)
            .ToList();
    }

    private void RefreshBookmarkList()
    {
        BookmarkList.ItemsSource = null;
        BookmarkList.ItemsSource = _bookmarks.Items.ToList();
    }

    private void List_OpenItem(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox lb && lb.SelectedItem != null && ActiveTab != null)
        {
            string url = lb.SelectedItem is HistoryEntry h ? h.Url
                       : lb.SelectedItem is BookmarkEntry b ? b.Url : "";
            if (!string.IsNullOrEmpty(url)) NavigateTo(ActiveTab, url);
        }
    }

    private void Panel_Open_Click(object sender, RoutedEventArgs e)
    {
        var lb = HistoryRadio.IsChecked == true ? (ListBox)HistoryList : BookmarkList;
        if (lb.SelectedItem != null && ActiveTab != null)
        {
            string url = lb.SelectedItem is HistoryEntry h ? h.Url : ((BookmarkEntry)lb.SelectedItem).Url;
            NavigateTo(ActiveTab, url);
        }
    }

    private void Panel_Delete_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryRadio.IsChecked == true)
        {
            if (HistoryList.SelectedItem is HistoryEntry h) { _history.Items.Remove(h); _history.Save(); RefreshHistoryList(); }
        }
        else
        {
            if (BookmarkList.SelectedItem is BookmarkEntry b) { _bookmarks.Items.Remove(b); _bookmarks.Save(); RefreshBookmarkList(); }
        }
    }

    private void Panel_Clear_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryRadio.IsChecked == true)
        {
            _history.Items.Clear(); _history.Save(); RefreshHistoryList();
            StatusText.Text = "История очищена";
        }
        else
        {
            _bookmarks.Items.Clear(); _bookmarks.Save(); RefreshBookmarkList();
            StatusText.Text = "Закладки удалены";
        }
    }

    // ============================================================
    //  ПОИСК ПО СТРАНИЦЕ (Ctrl+F)
    // ============================================================
    private void ShowFindBar()
    {
        FindBar.Visibility = Visibility.Visible;
        FindBox.Focus();
        FindBox.SelectAll();
    }

    private void FindBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _ = FindNextAsync();
        else if (e.Key == Key.Escape) FindClose_Click(sender, e);
    }

    private async void FindNext_Click(object sender, RoutedEventArgs e) => await FindNextAsync();

    private async Task FindNextAsync()
    {
        var cwv = ActiveTab?.View.CoreWebView2;
        if (cwv == null) return;
        string q = FindBox.Text;
        if (q.Length == 0) return;

        try
        {
            if (_findStarted)
            {
                cwv.Find.FindNext();
            }
            else
            {
                var opts = cwv.Environment.CreateFindOptions();
                opts.FindTerm = q;
                opts.SuppressDefaultFindDialog = true;
                opts.ShouldHighlightAllMatches = true;
                await cwv.Find.StartAsync(opts);
                _findStarted = true;
            }
            StatusText.Text = "Поиск: " + q;
        }
        catch (Exception ex) { StatusText.Text = "Ошибка поиска: " + ex.Message; }
    }

    private void FindClose_Click(object sender, RoutedEventArgs e)
    {
        FindBar.Visibility = Visibility.Collapsed;
        _findStarted = false;
        ActiveTab?.View.CoreWebView2?.Find.Stop();
        ActiveTab?.View.Focus();
    }

    // ============================================================
    //  ИНКОГНИТО / НАСТРОЙКИ / ТЕМА
    // ============================================================
    private void Incognito_Click(object sender, RoutedEventArgs e)
        => _ = CreateTabAsync(_settings.HomeUrl, incognito: true);

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var win = new SettingsWindow(_settings) { Owner = this };
        if (win.ShowDialog() == true)
        {
            _settings = win.Settings;
            SaveSettings();
            ApplyTheme();
            foreach (var t in _tabs)
                if (t.View.CoreWebView2 != null) ApplyKeyboardNavFlag(t.View.CoreWebView2);
            StatusText.Text = "Настройки сохранены";
        }
    }

    private void ApplyTheme()
    {
        bool dark = _settings.Theme == "Dark";
        var converter = new BrushConverter();
        ToolbarBorder.Background = (Brush)(dark ? converter.ConvertFromString("#2B2B2B")! : converter.ConvertFromString("#F0F0F0")!);
        Background = (Brush)(dark ? converter.ConvertFromString("#1E1E1E")! : SystemColors.WindowBrush);
        if (dark) Foreground = Brushes.White;
        else ClearValue(ForegroundProperty);
    }
}