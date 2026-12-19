using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Winisland.Controls;

// UVIX Orol: kundalik ishlar paneli (Winisland'ning Control Center o'rnida).
// Har bir tugma dastur, papka yoki havolani ochadi. Faylni tugma ustiga tashlasangiz,
// fayl o'sha dasturda ochiladi. Ro'yxat %AppData%\UVIX Orol\ishlar.json faylida.
public sealed class UvixPanel : UserControl
{
    public sealed class Ish
    {
        public string Nomi { get; set; } = "";
        public string Izoh { get; set; } = "";
        public string Rang { get; set; } = "#F5A524";
        public List<string> Yollar { get; set; } = new();
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    internal static string ConfigDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UVIX Orol");
    internal static string ConfigPath => Path.Combine(ConfigDirectory, "ishlar.json");

    private readonly UniformGrid _grid = new() { Columns = 4, Rows = 2 };
    private DateTime _loadedStamp;

    public event EventHandler? Launched;

    public UvixPanel()
    {
        Content = _grid;
        Margin = new Thickness(0, 6, 0, 0);
        Refresh();
    }

    public void Refresh()
    {
        try
        {
            var stamp = File.Exists(ConfigPath) ? File.GetLastWriteTimeUtc(ConfigPath) : DateTime.MinValue;
            if (_grid.Children.Count > 0 && stamp == _loadedStamp) return;
            var ishlar = Load();
            _loadedStamp = File.Exists(ConfigPath) ? File.GetLastWriteTimeUtc(ConfigPath) : DateTime.MinValue;
            _grid.Children.Clear();
            foreach (var ish in ishlar.Take(7)) _grid.Children.Add(Tile(ish.Nomi, Holat(ish), ish.Rang, files => Ishga(ish, files), true));
            _grid.Children.Add(Tile("Sozlash", "Ro'yxatni tahrirlash", "#8E8E93", _ => OpenConfig(), false));
        }
        catch (Exception ex)
        {
            _grid.Children.Clear();
            _grid.Children.Add(Tile("Xato", ex.Message, "#FF6B5A", _ => OpenConfig(), false));
        }
    }

    private static string Holat(Ish ish) => Resolve(ish) is null ? "Yo'l ko'rsatilmagan" : ish.Izoh;

    private static string? Resolve(Ish ish)
    {
        foreach (var raw in ish.Yollar)
        {
            var path = Environment.ExpandEnvironmentVariables(raw ?? "").Trim();
            if (path.Length == 0) continue;
            if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return path;
            if (File.Exists(path) || Directory.Exists(path)) return path;
        }
        return null;
    }

    private void Ishga(Ish ish, string[]? files)
    {
        var path = Resolve(ish);
        if (path is null) { OpenConfig(); return; }
        try
        {
            var info = new ProcessStartInfo(path) { UseShellExecute = true };
            if (files is { Length: > 0 } && File.Exists(path))
                info.Arguments = string.Join(" ", files.Select(f => "\"" + f + "\""));
            Process.Start(info);
            Launched?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "UVIX Orol"); }
    }

    private void OpenConfig()
    {
        try
        {
            if (!File.Exists(ConfigPath)) Save(Defaults());
            Process.Start(new ProcessStartInfo("notepad.exe", "\"" + ConfigPath + "\"") { UseShellExecute = true });
            Launched?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "UVIX Orol"); }
    }

    private static List<Ish> Load()
    {
        if (!File.Exists(ConfigPath)) { var d = Defaults(); Save(d); return d; }
        return JsonSerializer.Deserialize<List<Ish>>(File.ReadAllText(ConfigPath), JsonOptions) ?? new List<Ish>();
    }

    private static void Save(List<Ish> list)
    {
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(list, JsonOptions));
    }

    internal static List<Ish> Defaults() => new()
    {
        new() { Nomi = "Telegram fayllar", Izoh = "Yuklanganlar papkasi", Rang = "#7FB2FF",
            Yollar = { @"%USERPROFILE%\Downloads\Telegram Desktop" } },
        new() { Nomi = "LAN Transfer", Izoh = "Faylni shu yerga tashlang", Rang = "#4FD6D0",
            Yollar = { @"%LOCALAPPDATA%\Programs\UVIX\UVIX.exe", @"%ProgramFiles%\UVIX\UVIX.exe", @"%ProgramFiles(x86)%\UVIX\UVIX.exe" } },
        new() { Nomi = "Gigapixel", Izoh = "Rasmni tashlang", Rang = "#F5A524",
            Yollar = { @"%ProgramFiles%\Topaz Labs LLC\Topaz Gigapixel AI\Topaz Gigapixel AI.exe", @"%ProgramFiles%\Topaz Labs LLC\Topaz Gigapixel\Topaz Gigapixel.exe" } },
        new() { Nomi = "CorelDRAW", Izoh = "Faylni tashlang", Rang = "#5BD08A",
            Yollar = { @"%ProgramFiles%\Corel\CorelDRAW Graphics Suite 2022\Programs64\CorelDRW.exe" } },
        new() { Nomi = "CapCut", Izoh = "Montaj", Rang = "#C49BFF",
            Yollar = { @"%LOCALAPPDATA%\CapCut\Apps\CapCut.exe" } },
        new() { Nomi = "UVIX RIP Arxiv", Izoh = "UV Onyx hisobot", Rang = "#FF9A85",
            Yollar = { "" } },
        new() { Nomi = "Zakazlar", Izoh = "Asosiy papka", Rang = "#AEAEB2",
            Yollar = { @"D:\Zakazlar" } },
    };

    private static Border Tile(string title, string subtitle, string color, Action<string[]?> run, bool acceptsFiles)
    {
        Brush accent;
        try { accent = (Brush)new BrushConverter().ConvertFromString(color)!; } catch { accent = Brushes.Orange; }
        var idle = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
        var hover = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2E));
        var drop = new SolidColorBrush(Color.FromRgb(0x3A, 0x32, 0x1C));

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = accent, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        stack.Children.Add(head);
        stack.Children.Add(new TextBlock { Text = subtitle, Foreground = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)), FontSize = 11, Margin = new Thickness(15, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });

        var tile = new Border
        {
            Child = stack, Background = idle, CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 8, 10, 8),
            Margin = new Thickness(4), Height = 58, Cursor = Cursors.Hand, AllowDrop = acceptsFiles, Focusable = true,
            ToolTip = acceptsFiles ? title + " — bosing yoki faylni ustiga tashlang" : title
        };
        AutomationPropertiesHelper(tile, title);
        tile.MouseEnter += (_, _) => tile.Background = hover;
        tile.MouseLeave += (_, _) => tile.Background = idle;
        tile.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(null); };
        tile.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; run(null); } };
        if (acceptsFiles)
        {
            tile.DragEnter += (_, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { tile.Background = drop; e.Effects = DragDropEffects.Copy; e.Handled = true; } };
            tile.DragOver += (_, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.Copy; e.Handled = true; } };
            tile.DragLeave += (_, _) => tile.Background = idle;
            tile.Drop += (_, e) =>
            {
                tile.Background = idle;
                if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) { e.Handled = true; run(files); }
            };
        }
        return tile;
    }

    private static void AutomationPropertiesHelper(DependencyObject element, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(element, name);
}
