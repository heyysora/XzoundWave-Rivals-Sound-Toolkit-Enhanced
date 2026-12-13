using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using MRAudioKit.Games;

namespace MRAudioKit.UI;

/// <summary>
/// Choosing a game: the list on the left, and on the right what the application can do with the
/// chosen one, where it is, and -- for a folder that has not been tried -- what is in it. One
/// dialog, no wizard: pick, check the folder, Open.
/// </summary>
public sealed class GamePickerWindow : Window
{
    private readonly ListBox _list = new() { Width = 260, Background = Brushes.Transparent };
    private readonly StackPanel _info = new() { Spacing = 8 };
    private readonly TextBox _folder = new() { PlaceholderText = "Game or audio folder" };
    private readonly TextBlock _report = new() { TextWrapping = TextWrapping.Wrap, Foreground = Palette.Muted, FontSize = 12 };
    private readonly Button _open = new() { Content = "Open", Width = 110, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly Settings _settings;

    public (GameProfile Profile, string Folder)? Result { get; private set; }

    public GamePickerWindow(Settings settings, string currentId)
    {
        _settings = settings;
        Title = "Choose a game";
        Width = 820; Height = 520; MinWidth = 700; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.Bind(BackgroundProperty, this.GetResourceObservable("Bg"));

        _list.ItemsSource = GameRegistry.All;
        _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<GameProfile>((p, _) =>
        {
            var s = new StackPanel { Margin = new Thickness(2, 4) };
            s.Children.Add(new TextBlock { Text = p?.Name, FontWeight = FontWeight.SemiBold });
            s.Children.Add(new TextBlock { Text = p is null ? "" : $"{p.EngineLabel} · {p.SupportLabel}", FontSize = 11, Foreground = Palette.Muted });
            return s;
        });
        _list.SelectionChanged += (_, _) => ShowProfile();
        _folder.TextChanged += (_, _) => _report.Text = "";

        var browse = new Button { Content = "Browse…" };
        browse.Classes.Add("tool");
        browse.Click += async (_, _) =>
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions { Title = "Game or audio folder" });
            if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path) { _folder.Text = path; Inspect(); }
        };
        var inspect = new Button { Content = "Check folder" };
        inspect.Classes.Add("tool");
        ToolTip.SetTip(inspect, "Look at what audio the folder holds and whether this application can work with it");
        inspect.Click += (_, _) => Inspect();
        var cancel = new Button { Content = "Cancel", Width = 110, HorizontalContentAlignment = HorizontalAlignment.Center };
        cancel.Click += (_, _) => Close();
        _open.Classes.Add("accent");
        _open.Click += (_, _) => Accept();

        var folderRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var fb = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 0, 0, 0) };
        fb.Children.Add(browse); fb.Children.Add(inspect);
        DockPanel.SetDock(fb, Dock.Right);
        folderRow.Children.Add(fb);
        folderRow.Children.Add(_folder);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel); buttons.Children.Add(_open);

        var right = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        right.Children.Add(buttons);
        right.Children.Add(new ScrollViewer
        {
            Content = new StackPanel { Spacing = 10, Children = { _info, folderRow, _report } },
        });

        var root = new DockPanel();
        var left = new Border { BorderBrush = Palette.Line, BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(8), Child = _list };
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(left);
        root.Children.Add(right);
        Content = root;

        _list.SelectedItem = GameRegistry.Find(currentId) ?? GameRegistry.Default;
    }

    private GameProfile Picked => _list.SelectedItem as GameProfile;

    private void ShowProfile()
    {
        _info.Children.Clear();
        var p = Picked;
        if (p is null) return;
        _info.Children.Add(new TextBlock { Text = p.Name, FontSize = 20, FontWeight = FontWeight.SemiBold });
        _info.Children.Add(new TextBlock
        {
            Text = $"{p.EngineLabel}   ·   {p.SupportLabel}",
            Foreground = p.Support switch { SupportLevel.Full => Palette.TagGreen, SupportLevel.Supported => Palette.Accent, _ => Palette.Muted },
        });
        _info.Children.Add(new TextBlock { Text = p.Summary, TextWrapping = TextWrapping.Wrap });
        _info.Children.Add(new TextBlock { Text = "Can: " + string.Join(", ", p.CapabilityNames()), TextWrapping = TextWrapping.Wrap, Foreground = Palette.Muted, FontSize = 12 });
        var caveat = p.Support switch
        {
            SupportLevel.Supported => "Built banks are checked against the game's own files and runtime; a modded game has not been played through.",
            SupportLevel.Experimental => "Experimental: the files this builds are checked with an independent decoder, but have not been tested in the game.",
            _ => null,
        };
        if (caveat is not null) _info.Children.Add(new TextBlock { Text = caveat, TextWrapping = TextWrapping.Wrap, Foreground = Palette.Muted, FontSize = 12 });

        _folder.IsEnabled = !p.IsMarvelRivals;
        if (p.IsMarvelRivals)
        {
            _folder.Text = _settings.PaksDir;
            _report.Text = "Marvel Rivals uses the full workspace: Setup takes its Paks folder, AES key and mappings.";
        }
        else
        {
            _folder.Text = _settings.GameFolders.GetValueOrDefault(p.Id) ?? p.DetectInstall() ?? "";
            _report.Text = p.IsGeneric ? "Choose the folder the game's .bank/.fsb (FMOD) or .bnk/.wem (Wwise) files are in." :
                           string.IsNullOrEmpty(_folder.Text) ? $"{p.Name} was not found in the usual places. Choose its install folder." : "";
        }
        _open.Content = p.IsMarvelRivals ? "Switch" : "Open";
    }

    private void Inspect()
    {
        if (string.IsNullOrWhiteSpace(_folder.Text)) return;
        var p = Picked;
        var dir = p is null ? _folder.Text : p.AudioDirFor(_folder.Text);
        var r = GameDetect.Inspect(dir);
        _report.Text = r.Text;
        if (r.SuggestedProfileId is { } s && p is { IsGeneric: true } && GameRegistry.Find(s) is { IsGeneric: false } known)
            _report.Text += $"\n\nTip: pick {known.Name} on the left for its own profile.";
    }

    private void Accept()
    {
        var p = Picked;
        if (p is null) return;
        if (p.IsMarvelRivals) { Result = (p, null); Close(); return; }
        var folder = _folder.Text?.Trim();
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) { _report.Text = "Choose a folder that exists."; return; }
        var r = GameDetect.Inspect(p.AudioDirFor(folder));
        var engineOk = p.Engine == AudioEngine.Fmod ? r.Counts[".bank"] + r.Counts[".fsb"] > 0 : r.Counts[".bnk"] + r.Counts[".wem"] > 0;
        if (!engineOk)
        {
            _report.Text = $"No {p.EngineLabel} audio files there.\n\n" + r.Text;
            return;
        }
        Result = (p, folder);
        Close();
    }
}
