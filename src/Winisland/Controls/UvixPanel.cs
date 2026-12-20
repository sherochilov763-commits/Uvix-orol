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
using NAudio.CoreAudioApi;

namespace Winisland.Controls;

// UVIX Orol: kundalik ishlar paneli (ruscha interfeys) (Winisland'ning Control Center o'rnida).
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
        public bool Fayl { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    internal static string ConfigDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UVIX Orol");
    internal static string ConfigPath => Path.Combine(ConfigDirectory, "ishlar-v2.json");

    private readonly UniformGrid _grid = new() { Columns = 4, Rows = 2 };
    private DateTime _loadedStamp;

    public event EventHandler? Launched;
    public event EventHandler<string[]>? ShelfRequested;

    private readonly DockPanel _normal = new() { LastChildFill = true };
    private readonly StackPanel _chooser = new() { Visibility = Visibility.Collapsed };
    private readonly UniformGrid _chooserGrid = new() { Rows = 1 };
    private readonly TextBlock _chooserTitle = new() { Text = "Куда отправить?", Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeights.Bold, Margin = new Thickness(6, 2, 0, 8) };
    private bool _dropMode;

    private readonly Slider _volume = new() { Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
    private readonly TextBlock _volumeText = new() { Width = 40, Foreground = Brushes.White, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
    private readonly TextBlock _deviceText = new() { Foreground = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150 };
    private readonly NotchIcon _soundGlyph = new() { Kind = NotchIconKind.Speaker, Width = 18, Height = 18, Foreground = Brushes.White };
    private readonly Button _muteButton = new() { Width = 34, Height = 30 };
    private bool _syncingVolume;

    public UvixPanel()
    {
        var sound = SoundRow();
        DockPanel.SetDock(sound, Dock.Bottom);
        _normal.Children.Add(sound);
        _normal.Children.Add(_grid);
        _chooser.Children.Add(_chooserTitle);
        _chooser.Children.Add(_chooserGrid);
        _chooser.Children.Add(new TextBlock { Text = "Отпустите файл на нужной кнопке", Foreground = new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF)), FontSize = 11, Margin = new Thickness(6, 8, 0, 0) });
        var root = new Grid();
        root.Children.Add(_normal);
        root.Children.Add(_chooser);
        Content = root;
        Margin = new Thickness(0, 6, 0, 0);
        Refresh();
    }

    // Звук: системная громкость Windows, выключение звука, устройство вывода и микшер.
    private FrameworkElement SoundRow()
    {
        var bar = new Border { Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)), CornerRadius = new CornerRadius(14), Margin = new Thickness(4, 4, 4, 0), Padding = new Thickness(10, 4, 10, 4) };
        var row = new DockPanel { LastChildFill = true };
        if (TryFindResource("NotchIconButton") is Style iconStyle) _muteButton.Style = iconStyle;
        _muteButton.Foreground = Brushes.White;
        _muteButton.Content = _soundGlyph;
        System.Windows.Automation.AutomationProperties.SetName(_muteButton, "Выключить звук");
        _muteButton.Click += (_, _) => WriteSound(device => device.AudioEndpointVolume.Mute = !device.AudioEndpointVolume.Mute);
        DockPanel.SetDock(_muteButton, Dock.Left);
        row.Children.Add(_muteButton);

        var output = SmallButton("Вывод звука", "ms-settings:sound");
        var mixer = SmallButton("Микшер", "ms-settings:apps-volume");
        DockPanel.SetDock(mixer, Dock.Right); DockPanel.SetDock(output, Dock.Right); DockPanel.SetDock(_deviceText, Dock.Right); DockPanel.SetDock(_volumeText, Dock.Right);
        row.Children.Add(mixer); row.Children.Add(output); row.Children.Add(_deviceText); row.Children.Add(_volumeText);

        if (TryFindResource("VolumeSliderStyle") is Style sliderStyle) _volume.Style = sliderStyle;
        System.Windows.Automation.AutomationProperties.SetName(_volume, "Системная громкость");
        _volume.ToolTip = "Громкость Windows";
        _volume.ValueChanged += (_, e) =>
        {
            _volumeText.Text = $"{e.NewValue:0}%";
            if (_syncingVolume) return;
            var value = (float)(e.NewValue / 100.0);
            WriteSound(device => device.AudioEndpointVolume.MasterVolumeLevelScalar = value, refresh: false);
        };
        row.Children.Add(_volume);
        bar.Child = row;
        return bar;
    }

    private Button SmallButton(string text, string target)
    {
        var button = new Button { Content = text, FontSize = 11, Height = 28, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(6, 0, 0, 0), Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2E)), BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
        if (TryFindResource("NotchButton") is Style style) button.Style = style;
        button.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); Launched?.Invoke(this, EventArgs.Empty); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "UVIX Orol"); }
        };
        return button;
    }

    private void ReadSound()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            _syncingVolume = true;
            _volume.Value = Math.Round(device.AudioEndpointVolume.MasterVolumeLevelScalar * 100);
            _volumeText.Text = $"{_volume.Value:0}%";
            _syncingVolume = false;
            var muted = device.AudioEndpointVolume.Mute;
            _soundGlyph.Kind = muted ? NotchIconKind.MutedSpeaker : NotchIconKind.Speaker;
            _muteButton.ToolTip = muted ? "Включить звук" : "Выключить звук";
            _deviceText.Text = device.FriendlyName;
            _deviceText.ToolTip = device.FriendlyName;
            _volume.IsEnabled = _muteButton.IsEnabled = true;
        }
        catch (Exception)
        {
            _syncingVolume = false;
            _deviceText.Text = "Нет устройства вывода";
            _volume.IsEnabled = _muteButton.IsEnabled = false;
        }
    }

    private void WriteSound(Action<MMDevice> write, bool refresh = true)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            write(device);
        }
        catch (Exception) { _deviceText.Text = "Не удалось изменить звук"; }
        if (refresh) ReadSound();
    }

    // Режим «Куда отправить?»: показываются только кнопки, принимающие файлы.
    public event EventHandler? DropDone;

    public void ShowDropChooser(bool show)
    {
        if (show == _dropMode) return;
        _dropMode = show;
        if (!show) DropDone?.Invoke(this, EventArgs.Empty);
        if (show) BuildChooser();
        _chooser.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _normal.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
    }

    private void BuildChooser()
    {
        _chooserGrid.Children.Clear();
        List<Ish> list;
        try { list = Load(); } catch { list = Defaults(); }
        foreach (var ish in list.Where(i => i.Fayl).Take(5))
        {
            var target = ish;
            _chooserGrid.Children.Add(Tile(ish.Nomi, Resolve(ish) is null ? "Путь не указан" : "Отпустите здесь", ish.Rang,
                files => { ShowDropChooser(false); if (files is { Length: > 0 }) Ishga(target, files); }, true, 84));
        }
        _chooserGrid.Children.Add(Tile("На полку", "Оставить на полке", "#7FB2FF",
            files => { ShowDropChooser(false); if (files is { Length: > 0 }) ShelfRequested?.Invoke(this, files); }, true, 84));
        _chooserGrid.Children.Add(Tile("Отмена", "", "#8E8E93", _ => ShowDropChooser(false), true, 84));
        _chooserGrid.Columns = _chooserGrid.Children.Count;
    }

    public void Refresh(bool keepDropChooser = false)
    {
        if (!keepDropChooser && _dropMode) ShowDropChooser(false);
        ReadSound();
        try
        {
            var stamp = File.Exists(ConfigPath) ? File.GetLastWriteTimeUtc(ConfigPath) : DateTime.MinValue;
            if (_grid.Children.Count > 0 && stamp == _loadedStamp) return;
            var ishlar = Load();
            _loadedStamp = File.Exists(ConfigPath) ? File.GetLastWriteTimeUtc(ConfigPath) : DateTime.MinValue;
            _grid.Children.Clear();
            foreach (var ish in ishlar.Take(7)) _grid.Children.Add(Tile(ish.Nomi, Holat(ish), ish.Rang, files => Ishga(ish, files), ish.Fayl));
            _grid.Children.Add(Tile("Настроить", "Изменить список", "#8E8E93", _ => OpenConfig(), false));
        }
        catch (Exception ex)
        {
            _grid.Children.Clear();
            _grid.Children.Add(Tile("Ошибка", ex.Message, "#FF6B5A", _ => OpenConfig(), false));
        }
    }

    private static string Holat(Ish ish) => Resolve(ish) is null ? "Путь не указан" : ish.Izoh;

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
        new() { Nomi = "Telegram файлы", Izoh = "Папка загрузок", Rang = "#7FB2FF",
            Yollar = { @"%USERPROFILE%\Downloads\Telegram Desktop" } },
        new() { Nomi = "LAN Transfer", Izoh = "Перетащите файл сюда", Rang = "#4FD6D0", Fayl = true,
            Yollar = { @"%LOCALAPPDATA%\Programs\UVIX\UVIX.exe", @"%ProgramFiles%\UVIX\UVIX.exe", @"%ProgramFiles(x86)%\UVIX\UVIX.exe" } },
        new() { Nomi = "iPhone", Izoh = "LocalSend", Rang = "#5BD08A", Fayl = true,
            Yollar = { @"%LOCALAPPDATA%\Programs\LocalSend\localsend_app.exe", @"%ProgramFiles%\LocalSend\localsend_app.exe", @"%LOCALAPPDATA%\LocalSend\localsend_app.exe" } },
        new() { Nomi = "Gigapixel", Izoh = "Перетащите картинку", Rang = "#F5A524", Fayl = true,
            Yollar = { @"%ProgramFiles%\Topaz Labs LLC\Topaz Gigapixel AI\Topaz Gigapixel AI.exe", @"%ProgramFiles%\Topaz Labs LLC\Topaz Gigapixel\Topaz Gigapixel.exe" } },
        new() { Nomi = "Яндекс Музыка", Izoh = "music.yandex.ru", Rang = "#FFCC00",
            Yollar = { "https://music.yandex.ru" } },
        new() { Nomi = "YouTube", Izoh = "youtube.com", Rang = "#FF4E45",
            Yollar = { "https://www.youtube.com" } },
    };

    private static Border Tile(string title, string subtitle, string color, Action<string[]?> run, bool acceptsFiles, double height = 58)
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
            Margin = new Thickness(4), Height = height, Cursor = Cursors.Hand, AllowDrop = acceptsFiles, Focusable = true,
            ToolTip = acceptsFiles ? title + " — нажмите или перетащите файл" : title
        };
        AutomationPropertiesHelper(tile, title);
        tile.MouseEnter += (_, _) => tile.Background = hover;
        tile.MouseLeave += (_, _) => tile.Background = idle;
        tile.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(null); };
        tile.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; run(null); } };
        if (acceptsFiles)
        {
            tile.DragEnter += (_, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { tile.Background = drop; e.Effects = DragDropEffects.Copy; } };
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
