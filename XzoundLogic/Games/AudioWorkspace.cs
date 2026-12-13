using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Xzound;

namespace MRAudioKit.Games;

/// <summary>One sound in a game's audio, as the shared browser shows it.</summary>
public sealed class AudioItem
{
    /// <summary>Stable within the workspace: what staging, projects and builds refer to.</summary>
    public required string Key { get; init; }
    /// <summary>The bank or folder it is in, relative to the workspace root.</summary>
    public required string Container { get; init; }
    public required string Name { get; init; }
    /// <summary>The engine's own id: a Wwise media id, or an FMOD sample number.</summary>
    public required string Id { get; init; }
    public string Codec { get; init; } = "";
    public int Channels { get; init; }
    public int SampleRate { get; init; }
    public double? Seconds { get; init; }
    public long Bytes { get; init; }
    public string Where { get; init; } = "";
    /// <summary>Null when it can be replaced, otherwise why not.</summary>
    public string CannotReplace { get; init; }
    internal int Index { get; init; }

    public string Length => Seconds is { } s ? (s >= 60 ? $"{(int)s / 60}:{s % 60:00.0}" : $"{s:0.00} s") : "";
    public string Format => Channels > 0 ? $"{Codec} · {SampleRate / 1000.0:0.#} kHz · {(Channels == 1 ? "mono" : Channels == 2 ? "stereo" : Channels + " ch")}" : Codec;
}

public sealed record AudioContainer(string Path, string Name, int Count, string Note);

public sealed record WorkspaceBuild(string OutDir, List<string> Written, List<string> Notes, int Replaced, int Failed)
{
    public string Summary =>
        Failed == 0
            ? $"{Replaced} sound(s) replaced in {Written.Count} file(s)."
            : $"{Replaced} sound(s) replaced in {Written.Count} file(s); {Failed} could not be built.";
}

/// <summary>
/// The shared core every non-Rivals game runs on: a folder of a game's audio, opened by an
/// engine module. Browsing, search, preview caching, staging, projects, build output and
/// install/restore are written once here; a module supplies only how to list, decode and
/// rebuild its own files.
/// </summary>
public abstract class AudioWorkspace
{
    public GameProfile Profile { get; }
    public string Root { get; }
    public List<AudioItem> Items { get; } = [];
    public List<AudioContainer> Containers { get; } = [];
    /// <summary>Things worth telling the user about what was found (encrypted banks, skipped files).</summary>
    public List<string> Notes { get; } = [];

    protected AudioWorkspace(GameProfile profile, string root)
    {
        Profile = profile;
        Root = Path.GetFullPath(root);
    }

    public static AudioWorkspace Open(GameProfile profile, string folder) =>
        profile.Engine == AudioEngine.Fmod
            ? new FmodWorkspace(profile, profile.AudioDirFor(folder))
            : new WwiseFolderWorkspace(profile, profile.AudioDirFor(folder));

    public abstract void Load(Action<string> progress);

    /// <summary>A wav of the original sound, decoded once and cached.</summary>
    public abstract string OriginalWav(AudioItem item);

    protected abstract WorkspaceBuild BuildInto(IReadOnlyDictionary<string, string> staged, string outDir, Action<string> progress);

    public IEnumerable<AudioItem> In(string container) =>
        string.IsNullOrEmpty(container) ? Items : Items.Where(i => i.Container == container);

    public AudioItem Find(string key) => Items.FirstOrDefault(i => i.Key == key);

    /// <summary>
    /// Build every staged replacement into <paramref name="outDir"/>, laid out exactly like the
    /// game's own audio folder, so installing is copying the tree over it.
    /// </summary>
    public WorkspaceBuild Build(IReadOnlyDictionary<string, string> staged, string outDir, Action<string> progress)
    {
        var missing = staged.Where(kv => !File.Exists(kv.Value)).Select(kv => kv.Value).ToList();
        if (missing.Count > 0)
            throw new FileNotFoundException("Staged file(s) no longer exist: " + string.Join(", ", missing.Select(Path.GetFileName)));
        var unknown = staged.Keys.Where(k => Find(k) is null).ToList();
        if (unknown.Count > 0)
            throw new InvalidOperationException($"{unknown.Count} staged sound(s) are not in this folder any more (was it updated?).");
        Directory.CreateDirectory(outDir);
        return BuildInto(staged, outDir, progress);
    }

    // ---- decoding, shared by both engines -------------------------------------------------------

    protected string CacheDir => Path.Combine(Path.GetTempPath(), "XzoundWave", "games", Profile.Id);

    protected static string Key(params object[] parts) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(string.Join("|", parts))))[..16];

    protected static string Vgmstream()
    {
        var exe = AudioDecode.VgmstreamPath;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) exe = Bundled.EnsureVgmstream(out _);
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            throw new InvalidOperationException("vgmstream is not available; Settings > Tools can point at a copy.");
        return exe;
    }

    /// <summary>Run vgmstream, loops ignored so the length is the sound's own.</summary>
    protected static void RunVgmstream(params string[] args)
    {
        var psi = new ProcessStartInfo(Vgmstream())
        {
            RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
        };
        psi.ArgumentList.Add(AudioDecode.NoLoop);
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new InvalidDataException($"vgmstream could not decode it (exit {p.ExitCode}): {err.Result.Trim()}");
    }

    protected string Cached(string key, Action<string> decodeTo)
    {
        Directory.CreateDirectory(CacheDir);
        var wav = Path.Combine(CacheDir, key + ".wav");
        if (File.Exists(wav) && new FileInfo(wav).Length > 44) return wav;
        var temp = wav + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp.wav";
        decodeTo(temp);
        if (!File.Exists(temp)) throw new InvalidDataException("the decoder produced no audio");
        File.Move(temp, wav, overwrite: true);
        return wav;
    }

    protected static WwiseWem.WavData ReplacementPcm(string file) => AudioDecode.ToPcm(file);
}

/// <summary>
/// Staged replacements for one game folder, kept between sessions and savable as a project.
/// </summary>
public sealed class FolderProject
{
    public int Version { get; set; } = 1;
    public string Game { get; set; } = "";
    public string Folder { get; set; } = "";
    /// <summary>item key -> the replacement file.</summary>
    public Dictionary<string, string> Staged { get; set; } = [];
    public Dictionary<string, string> Notes { get; set; } = [];
    public string LastOutput { get; set; } = "";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Where staging is kept between sessions; a self-test points it at a temp folder.</summary>
    public static string AutoDir { get; set; } = Path.Combine(Settings.AppDataDir, "workspaces");

    public static string AutoPath(string gameId) => Path.Combine(AutoDir, gameId + ".json");

    public static FolderProject Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<FolderProject>(File.ReadAllText(path));
        }
        catch
        {
            SafeFile.SetAside(path);
            return null;
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SafeFile.WriteAllText(path, JsonSerializer.Serialize(this, Json), keepBackup: true);
    }
}

/// <summary>
/// Copying a build into the game, and putting the game back. The first time a file is
/// overwritten, the shipped copy is kept under %AppData%\XzoundWave\backups\&lt;game&gt;, and only
/// the first time: reinstalling never backs up a modded file over the original.
/// </summary>
public static class FolderInstall
{
    public static string BackupDir(string gameId) => Path.Combine(Settings.AppDataDir, "backups", gameId);

    public static List<string> Install(string gameId, string buildDir, string gameAudioDir)
    {
        var done = new List<string>();
        var backups = BackupDir(gameId);
        foreach (var built in Directory.EnumerateFiles(buildDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(buildDir, built);
            var target = Path.Combine(gameAudioDir, rel);
            var backup = Path.Combine(backups, rel);
            if (File.Exists(target) && !File.Exists(backup))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                File.Copy(target, backup);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(built, target, overwrite: true);
            done.Add(rel);
        }
        return done;
    }

    public static List<string> Restore(string gameId, string gameAudioDir)
    {
        var done = new List<string>();
        var backups = BackupDir(gameId);
        if (!Directory.Exists(backups)) return done;
        foreach (var b in Directory.EnumerateFiles(backups, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(backups, b);
            File.Copy(b, Path.Combine(gameAudioDir, rel), overwrite: true);
            done.Add(rel);
        }
        return done;
    }

    public static int BackedUp(string gameId) =>
        Directory.Exists(BackupDir(gameId)) ? Directory.EnumerateFiles(BackupDir(gameId), "*", SearchOption.AllDirectories).Count() : 0;
}
