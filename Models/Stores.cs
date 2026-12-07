using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace KBrowser.Models;

public class HistoryEntry
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime Visited { get; set; } = DateTime.Now;
    public override string ToString() =>
        $"{(string.IsNullOrWhiteSpace(Title) ? Url : Title)}\n{Url}  ·  {Visited:dd.MM.yyyy HH:mm}";
}

public class BookmarkEntry
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime Added { get; set; } = DateTime.Now;
    public override string ToString() =>
        string.IsNullOrWhiteSpace(Title) ? Url : Title;
}

/// <summary>Настройки приложения.</summary>
public class AppSettings
{
    public string HomeUrl { get; set; } = "https://www.google.com";
    public string SearchTemplate { get; set; } = "https://www.google.com/search?q={searchTerms}";
    public bool KeyboardNavEnabled { get; set; } = true;
    public string Theme { get; set; } = "Light";   // Light | Dark
    public bool AdBlockEnabled { get; set; } = true;
}

/// <summary>Простейшее JSON-хранилище списка записей в %APPDATA%\KBrowser.</summary>
public class JsonStore<T>
{
    private readonly string _path;
    private static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };

    public List<T> Items { get; private set; } = new();

    public JsonStore(string fileName)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KBrowser");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, fileName);
        Load();
    }

    public void Load()
    {
        try
        {
            if (File.Exists(_path))
                Items = JsonSerializer.Deserialize<List<T>>(File.ReadAllText(_path)) ?? new();
        }
        catch { Items = new(); }
    }

    public void Save()
    {
        try { File.WriteAllText(_path, JsonSerializer.Serialize(Items, Opt)); }
        catch { /* игнорируем ошибки записи */ }
    }
}