using Xzound;
using System.Buffers.Binary;
using System.Text;

namespace MRAudioKit.Games;

/// <summary>
/// The game layer's checks. <see cref="Run"/> needs no game: it builds FMOD banks and Wwise banks
/// of its own and checks every step through vgmstream, an independent reader. <see cref="RealGame"/>
/// does the same against an installed game's own files, building into a temporary folder and never
/// touching the install.
/// </summary>
public static class GamesSelfTest
{
    private static int _fails;
    private static void Check(string what, bool ok, string detail = null)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}" + (detail is null ? "" : $"   {detail}"));
        if (!ok) _fails++;
    }

    private static int Done()
    {
        Console.WriteLine();
        Console.WriteLine(_fails == 0 ? "ALL CHECKS PASSED" : $"{_fails} CHECK(S) FAILED");
        return _fails == 0 ? 0 : 1;
    }

    /// <summary>XzoundWave --games</summary>
    public static int List()
    {
        foreach (var p in GameRegistry.All)
        {
            var found = p.DetectInstall();
            Console.WriteLine($"{p.Name}  [{p.EngineLabel}, {p.SupportLabel}]  id={p.Id}");
            Console.WriteLine($"    {p.Summary}");
            Console.WriteLine($"    can: {string.Join(", ", p.CapabilityNames())}");
            if (!p.IsGeneric) Console.WriteLine($"    install: {found ?? "not found"}");
        }
        return 0;
    }

    /// <summary>XzoundWave --inspect &lt;folder&gt;</summary>
    public static int Inspect(string folder)
    {
        var r = GameDetect.Inspect(folder);
        Console.WriteLine(r.Text);
        Console.WriteLine(r.SuggestedProfileId is null ? "No module fits." : $"Suggested profile: {GameRegistry.Find(r.SuggestedProfileId)?.Name}");
        return r.Workable ? 0 : 1;
    }

    /// <summary>XzoundWave --folderlist &lt;profile&gt; &lt;folder&gt; [container]</summary>
    public static int FolderList(string profileId, string folder, string container)
    {
        var profile = GameRegistry.Find(profileId);
        if (profile is null || profile.IsMarvelRivals) { Console.WriteLine("Unknown folder profile: " + profileId); return 2; }
        var ws = AudioWorkspace.Open(profile, folder);
        ws.Load(_ => { });
        foreach (var n in ws.Notes) Console.WriteLine("note: " + n);
        foreach (var i in ws.In(container))
            Console.WriteLine($"{i.Key}\t{i.Name}\t{i.Length}\t{i.Format}{(i.CannotReplace is null ? "" : "\t(cannot replace)")}");
        return 0;
    }

    /// <summary>XzoundWave --folderbuild &lt;profile&gt; &lt;folder&gt; &lt;out&gt; key=audio ...</summary>
    public static int FolderBuild(string profileId, string folder, string outDir, List<string> pairs)
    {
        var profile = GameRegistry.Find(profileId);
        if (profile is null || profile.IsMarvelRivals) { Console.WriteLine("Unknown folder profile: " + profileId); return 2; }
        var ws = AudioWorkspace.Open(profile, folder);
        ws.Load(Console.WriteLine);
        var staged = new Dictionary<string, string>();
        foreach (var p in pairs)
        {
            var eq = p.LastIndexOf('=');
            if (eq <= 0) { Console.WriteLine($"Expected key=file, got {p}"); return 2; }
            staged[p[..eq]] = p[(eq + 1)..];
        }
        var r = ws.Build(staged, outDir, Console.WriteLine);
        Console.WriteLine(r.Summary);
        foreach (var n in r.Notes) Console.WriteLine("  " + n);
        return r.Failed == 0 ? 0 : 1;
    }

    // ---- synthetic audio -------------------------------------------------------------------------

    private static WwiseWem.WavData Tone(int rate, int channels, double seconds, double hz)
    {
        var frames = (int)(rate * seconds);
        var pcm = new byte[frames * channels * 2];
        for (var f = 0; f < frames; f++)
            for (var c = 0; c < channels; c++)
            {
                var v = (short)(Math.Sin(2 * Math.PI * hz * (c + 1) * f / rate) * 12000);
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan((f * channels + c) * 2), v);
            }
        return new WwiseWem.WavData(rate, (short)channels, 16, pcm);
    }

    private static byte[] Wav(WwiseWem.WavData d)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + d.Pcm.Length); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write(d.Channels); w.Write(d.SampleRate);
        w.Write(d.SampleRate * d.Channels * 2); w.Write((short)(d.Channels * 2)); w.Write((short)16);
        w.Write("data"u8); w.Write(d.Pcm.Length); w.Write(d.Pcm);
        return ms.ToArray();
    }

    private static double Snr(byte[] reference, byte[] test)
    {
        var n = Math.Min(reference.Length, test.Length) / 2;
        double sig = 0, noise = 0;
        for (var i = 0; i < n; i++)
        {
            double a = BinaryPrimitives.ReadInt16LittleEndian(reference.AsSpan(i * 2));
            double b = BinaryPrimitives.ReadInt16LittleEndian(test.AsSpan(i * 2));
            sig += a * a; noise += (a - b) * (a - b);
        }
        return noise == 0 ? 999 : 10 * Math.Log10(sig / noise);
    }

    /// <summary>A minimal FMOD Studio bank: FMT and LIST chunks before a padded SND chunk.</summary>
    private static byte[] FevBank(byte[] fsb, int padBefore)
    {
        var ms = new MemoryStream();
        ms.Write("RIFF"u8); ms.Write(new byte[4]); ms.Write("FEV "u8);
        ms.Write("FMT "u8); ms.Write(BitConverter.GetBytes(8)); ms.Write(new byte[8]);
        ms.Write("LIST"u8); ms.Write(BitConverter.GetBytes(4 + padBefore)); ms.Write("PROJ"u8); ms.Write(new byte[padBefore]);
        if ((padBefore & 1) != 0) ms.WriteByte(0);   // RIFF pads an odd chunk to even
        var sndAt = ms.Length + 8;
        var pad = (int)((32 - sndAt % 32) % 32);
        ms.Write("SND "u8); ms.Write(BitConverter.GetBytes(pad + fsb.Length)); ms.Write(new byte[pad]); ms.Write(fsb);
        var b = ms.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), b.Length - 8);
        return b;
    }

    private static byte[] WwiseBank(params (uint Id, byte[] Wem)[] media)
    {
        var didx = new MemoryStream();
        var data = new MemoryStream();
        foreach (var (id, wem) in media)
        {
            while (data.Length % 16 != 0) data.WriteByte(0);
            didx.Write(BitConverter.GetBytes(id)); didx.Write(BitConverter.GetBytes((uint)data.Length)); didx.Write(BitConverter.GetBytes((uint)wem.Length));
            data.Write(wem);
        }
        var ms = new MemoryStream();
        void Section(string tag, byte[] body) { ms.Write(Encoding.ASCII.GetBytes(tag)); ms.Write(BitConverter.GetBytes(body.Length)); ms.Write(body); }
        Section("BKHD", [.. BitConverter.GetBytes(113u), .. BitConverter.GetBytes(12345u), .. new byte[8]]);
        Section("DIDX", didx.ToArray());
        Section("DATA", data.ToArray());
        return ms.ToArray();
    }

    private static byte[] Decode(string file, int subsong = 0)
    {
        var outWav = Path.Combine(Path.GetTempPath(), "xzw-dec-" + Guid.NewGuid().ToString("N")[..8] + ".wav");
        var psi = new System.Diagnostics.ProcessStartInfo(AudioDecode.VgmstreamPath ?? Bundled.EnsureVgmstream(out _))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add(AudioDecode.NoLoop);
        if (subsong > 0) { psi.ArgumentList.Add("-s"); psi.ArgumentList.Add(subsong.ToString()); }
        psi.ArgumentList.Add("-o"); psi.ArgumentList.Add(outWav); psi.ArgumentList.Add(file);
        using (var p = System.Diagnostics.Process.Start(psi)!) { p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); p.WaitForExit(); }
        if (!File.Exists(outWav)) return [];
        var pcm = WwiseWem.ReadWav(File.ReadAllBytes(outWav)).Pcm;
        File.Delete(outWav);
        return pcm;
    }

    /// <summary>XzoundWave --gametest</summary>
    public static int Run()
    {
        _fails = 0;
        var dir = Path.Combine(Path.GetTempPath(), "xzw-games-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        Bundled.EnsureVgmstream(out _);
        try
        {
            Console.WriteLine("profiles:");
            var ids = GameRegistry.All.Select(p => p.Id).ToList();
            Check("every profile id is unique", ids.Distinct().Count() == ids.Count);
            Check("Marvel Rivals is the default and keeps every capability",
                  GameRegistry.Default.IsMarvelRivals && GameRegistry.Default.Can(Capability.ModMerge | Capability.VoiceLines | Capability.Install));
            Check("both engines have a generic folder profile",
                  GameRegistry.Find(GameRegistry.AnyFmodId)?.Engine == AudioEngine.Fmod && GameRegistry.Find(GameRegistry.AnyWwiseId)?.Engine == AudioEngine.Wwise);
            Check("no profile but Rivals claims full support",
                  GameRegistry.All.Where(p => p.Support == SupportLevel.Full).All(p => p.IsMarvelRivals));

            Console.WriteLine("FSB5:");
            var a = Tone(44100, 1, 0.5, 440);
            var b = Tone(48000, 2, 0.3, 220);
            var c = Tone(32000, 1, 0.2, 660);
            var template = new Fsb5();
            var samples = new List<Fsb5.Sample>
            {
                new() { Index = 0, Name = "ui_click", Channels = 1, SampleRate = 44100, SampleCount = (uint)(a.Pcm.Length / 2), Data = a.Pcm },
                new() { Index = 1, Name = "music_loop", Channels = 2, SampleRate = 48000, SampleCount = (uint)(b.Pcm.Length / 4), Data = b.Pcm,
                        Chunks = [new Fsb5.Chunk(Fsb5.ChunkLoop, [.. BitConverter.GetBytes(100u), .. BitConverter.GetBytes(9000u)])] },
                new() { Index = 2, Name = "odd_rate", Channels = 1, SampleRate = 12345, SampleCount = (uint)(c.Pcm.Length / 2), Data = c.Pcm },
            };
            var fsb = Fsb5.WritePcm16(template, samples);
            var parsed = Fsb5.Parse(fsb);
            Check("writes and reads back three samples", parsed.Samples.Count == 3 && parsed.Codec == Fsb5.CodecPcm16);
            Check("names survive", parsed.Samples.Select(s => s.Name).SequenceEqual(["ui_click", "music_loop", "odd_rate"]));
            Check("rates and channels survive, including a rate outside FMOD's table",
                  parsed.Samples[0].SampleRate == 44100 && parsed.Samples[1].Channels == 2 && parsed.Samples[2].SampleRate == 12345,
                  string.Join(",", parsed.Samples.Select(s => $"{s.SampleRate}/{s.Channels}")));
            Check("the loop survives", parsed.Samples[1].Loop == (100u, 9000u));
            Check("sample data is byte-exact", parsed.Samples[1].Data.AsSpan(0, b.Pcm.Length).SequenceEqual(b.Pcm));

            var bankPath = Path.Combine(dir, "fmod", "Test.bank");
            Directory.CreateDirectory(Path.GetDirectoryName(bankPath)!);
            File.WriteAllBytes(bankPath, FevBank(fsb, 5));
            var located = FmodBank.Locate(bankPath);
            Check("finds the FSB inside a .bank, 32-byte aligned", located.HasAudio && located.FsbOffset % 32 == 0, located.FsbOffset.ToString());
            Check("swapping the FSB keeps it 32-byte aligned and the RIFF size right",
                  FmodBank.Locate(bankPath) is var lb && lb.WithFsb(fsb) is var again && again.AsSpan().SequenceEqual(File.ReadAllBytes(bankPath)));
            File.Delete(bankPath);
            // vgmstream checks a real bank's metadata chunks, which this stub does not carry, so the
            // decode checks read the same FSB as a loose .fsb; real banks are covered by --gamecheck.
            bankPath = Path.Combine(dir, "fmod", "Test.fsb");
            File.WriteAllBytes(bankPath, fsb);
            File.WriteAllBytes(Path.Combine(dir, "fmod", "Wrapped.bank"), FevBank(fsb, 5));
            Check("vgmstream reads sample 2 as written", Decode(bankPath, 2).AsSpan().SequenceEqual(b.Pcm));
            Check("vgmstream reads the odd-rate sample as written", Decode(bankPath, 3).AsSpan().SequenceEqual(c.Pcm));

            File.WriteAllBytes(Path.Combine(dir, "fmod", "Master.strings.bank"), [.. "RIFF"u8, .. BitConverter.GetBytes(4), .. "FEV "u8]);
            File.WriteAllBytes(Path.Combine(dir, "fmod", "Locked.bank"), FevBank(new byte[200], 0));
            var detect = GameDetect.Inspect(Path.Combine(dir, "fmod"));
            Check("the detector suggests the FMOD folder profile", detect.SuggestedProfileId == GameRegistry.AnyFmodId);
            Check("and says one bank is encrypted", detect.Text.Contains("1 encrypted"), detect.Lines.ElementAtOrDefault(1));

            Console.WriteLine("FMOD workspace:");
            var fw = AudioWorkspace.Open(GameRegistry.Find(GameRegistry.AnyFmodId), Path.Combine(dir, "fmod"));
            fw.Load(_ => { });
            Check("lists the named sounds of the .fsb and the .bank", fw.Items.Count == 6 && fw.In("Test.fsb").First().Name == "ui_click", string.Join(" / ", fw.Notes));
            Check("reports the encrypted bank rather than failing", fw.Notes.Any(n => n.Contains("Locked.bank")));
            var fsbItems = fw.In("Test.fsb").ToList();
            var orig = fw.OriginalWav(fsbItems[0]);
            Check("previews an original", WwiseWem.ReadWav(File.ReadAllBytes(orig)).Pcm.AsSpan().SequenceEqual(a.Pcm));
            var newSound = Tone(22050, 1, 0.4, 330);
            var srcWav = Path.Combine(dir, "replacement.wav");
            File.WriteAllBytes(srcWav, Wav(newSound));
            var outDir = Path.Combine(dir, "fmod-out");
            var build = fw.Build(new Dictionary<string, string> { [fsbItems[1].Key] = srcWav }, outDir, _ => { });
            Check("builds one bank with one replacement", build.Replaced == 1 && build.Failed == 0 && build.Written.Count == 1, build.Summary);
            var built = Path.Combine(outDir, "Test.fsb");
            var rebuilt = FmodBank.Locate(built).ReadFsb();
            Check("the rebuilt bank keeps order and names", rebuilt.Samples.Select(s => s.Name).SequenceEqual(["ui_click", "music_loop", "odd_rate"]));
            Check("the replaced sample is the new sound", Decode(built, 2).AsSpan().SequenceEqual(newSound.Pcm));
            Check("the untouched samples are unchanged", Decode(built, 1).AsSpan().SequenceEqual(a.Pcm) && Decode(built, 3).AsSpan().SequenceEqual(c.Pcm));
            Check("a looping sound still loops, over the new sound", rebuilt.Samples[1].Loop == (0u, (uint)(newSound.Pcm.Length / 2 - 1)));

            Console.WriteLine("Wwise:");
            var tone = Tone(44100, 2, 0.5, 300);
            var adpcm = WwiseAdpcm.Encode(tone);
            var adpcmFile = Path.Combine(dir, "adpcm.wem");
            File.WriteAllBytes(adpcmFile, adpcm);
            var adpcmBack = Decode(adpcmFile);
            var snr = Snr(tone.Pcm, adpcmBack);
            Check("IMA ADPCM decodes through vgmstream close to the source", snr > 25 && adpcmBack.Length >= tone.Pcm.Length, $"{snr:0.0} dB");
            Check("and is recognised as IMA ADPCM", BnkBuilder.Inspect(adpcm).FormatTag == 0x0002);

            var wdir = Path.Combine(dir, "wwise");
            Directory.CreateDirectory(Path.Combine(wdir, "English(US)"));
            var vorbis = XzoundCore.Encode(Tone(48000, 1, 0.4, 500));
            File.WriteAllBytes(Path.Combine(wdir, "Sfx.bnk"), WwiseBank((111, WwiseWem.Write(Tone(44100, 1, 0.2, 440))), (222, adpcm), (333, vorbis)));
            File.WriteAllBytes(Path.Combine(wdir, "English(US)", "444.wem"), WwiseAdpcm.Encode(Tone(22050, 1, 0.3, 200)));
            File.WriteAllText(Path.Combine(wdir, "Sfx.xml"),
                "<?xml version=\"1.0\"?><SoundBanksInfo><SoundBanks><SoundBank><IncludedMemoryFiles>" +
                "<File Id=\"111\"><ShortName>UI\\click.wav</ShortName></File></IncludedMemoryFiles></SoundBank></SoundBanks></SoundBanksInfo>");
            var ww = AudioWorkspace.Open(GameRegistry.Find(GameRegistry.AnyWwiseId), wdir);
            ww.Load(_ => { });
            Check("lists three embedded sounds and one streamed", ww.Items.Count == 4, ww.Items.Count.ToString());
            Check("names come from SoundbanksInfo", ww.Items.Any(i => i.Name == @"UI\click"));
            Check("codecs are read from each sound", string.Join(",", ww.Items.Select(i => i.Codec)) == "PCM,IMA ADPCM,Vorbis,IMA ADPCM",
                  string.Join(",", ww.Items.Select(i => i.Codec)));
            Check("previews an embedded ADPCM original", Snr(tone.Pcm, WwiseWem.ReadWav(File.ReadAllBytes(ww.OriginalWav(ww.Items[1]))).Pcm) > 25);

            var wout = Path.Combine(dir, "wwise-out");
            var staged = new Dictionary<string, string> { [ww.Items[1].Key] = srcWav, [ww.Items[2].Key] = srcWav, [ww.Items[3].Key] = srcWav };
            var wb = ww.Build(staged, wout, _ => { });
            Check("builds the bank and the loose wem", wb.Replaced == 3 && wb.Written.Count == 2, wb.Summary + " " + string.Join(" | ", wb.Notes));
            var rebuiltBank = File.ReadAllBytes(Path.Combine(wout, "Sfx.bnk"));
            var entries = BnkBuilder.ReadDidx(BnkBuilder.ReadSections(rebuiltBank).First(s => s.Tag == "DIDX").Body);
            Check("the rebuilt bank keeps all three media ids", entries.Select(e => e.Id).SequenceEqual([111u, 222u, 333u]));
            var w2 = AudioWorkspace.Open(GameRegistry.Find(GameRegistry.AnyWwiseId), wout);
            w2.Load(_ => { });
            Check("each replacement kept its sound's codec", string.Join(",", w2.Items.Select(i => i.Codec)) == "PCM,IMA ADPCM,Vorbis,IMA ADPCM",
                  string.Join(",", w2.Items.Select(i => i.Codec)));
            var back = WwiseWem.ReadWav(File.ReadAllBytes(w2.OriginalWav(w2.Items.First(i => i.Id == "222")))).Pcm;
            Check("the replaced ADPCM sound decodes as the new sound", Snr(newSound.Pcm, back) > 20, $"{Snr(newSound.Pcm, back):0.0} dB");

            Console.WriteLine("projects and install:");
            var proj = new FolderProject { Game = "x", Folder = wdir, Staged = new() { ["k"] = srcWav } };
            var pp = Path.Combine(dir, "p.json");
            proj.Save(pp);
            Check("a folder project saves and loads", FolderProject.Load(pp)?.Staged["k"] == srcWav);

            var fakeGame = Path.Combine(dir, "game");
            Directory.CreateDirectory(fakeGame);
            File.Copy(Path.Combine(wdir, "Sfx.bnk"), Path.Combine(fakeGame, "Sfx.bnk"));
            var gameId = "selftest-" + Guid.NewGuid().ToString("N")[..6];
            try
            {
                var vanilla = File.ReadAllBytes(Path.Combine(fakeGame, "Sfx.bnk"));
                FolderInstall.Install(gameId, wout, fakeGame);
                Check("install copies the build over the game", File.ReadAllBytes(Path.Combine(fakeGame, "Sfx.bnk")).SequenceEqual(rebuiltBank));
                FolderInstall.Install(gameId, wout, fakeGame);
                FolderInstall.Restore(gameId, fakeGame);
                Check("restore brings back the shipped file, even after installing twice",
                      File.ReadAllBytes(Path.Combine(fakeGame, "Sfx.bnk")).SequenceEqual(vanilla));
            }
            finally { try { Directory.Delete(FolderInstall.BackupDir(gameId), true); } catch { } }
        }
        catch (Exception ex) { Check("ran without an exception", false, ex.ToString()); }
        finally { try { Directory.Delete(dir, true); } catch { } }
        return Done();
    }

    /// <summary>
    /// XzoundWave --gamecheck &lt;profile id&gt; [folder] -- against a real game's files. Builds a
    /// replacement for one sound of the smallest container into a temp folder and checks the
    /// result decodes as the replacement while the rest of that container is unchanged.
    /// </summary>
    public static int RealGame(string profileId, string folder)
    {
        _fails = 0;
        var profile = GameRegistry.Find(profileId);
        if (profile is null || profile.IsMarvelRivals) { Console.WriteLine("Name a folder profile: " + string.Join(", ", GameRegistry.All.Where(p => !p.IsMarvelRivals).Select(p => p.Id))); return 2; }
        folder ??= profile.DetectInstall();
        if (folder is null) { Console.WriteLine($"{profile.Name} is not installed here; pass its folder."); return 2; }
        Bundled.EnsureVgmstream(out _);
        var dir = Path.Combine(Path.GetTempPath(), "xzw-gamecheck-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var ws = AudioWorkspace.Open(profile, folder);
            var t0 = DateTime.UtcNow;
            ws.Load(_ => { });
            Console.WriteLine($"{profile.Name}: {ws.Items.Count:N0} sounds in {ws.Containers.Count} containers, read in {(DateTime.UtcNow - t0).TotalSeconds:0.0} s");
            foreach (var n in ws.Notes.Take(5)) Console.WriteLine("  note: " + n);
            Check("found sounds", ws.Items.Count > 0);
            Check("most sounds are named", ws.Items.Count(i => !i.Name.StartsWith("media ") && !i.Name.StartsWith("sample ")) > ws.Items.Count / 2);

            var target = ws.Containers.Where(c => c.Count >= 2).OrderBy(c => new FileInfo(Path.Combine(ws.Root, c.Path)).Exists ? new FileInfo(Path.Combine(ws.Root, c.Path)).Length : long.MaxValue).First();
            var inIt = ws.In(target.Path).Where(i => i.CannotReplace is null).ToList();
            Console.WriteLine($"  testing in {target.Path} ({target.Count} sounds): replacing \"{inIt[0].Name}\" ({inIt[0].Format})");
            var originalOther = File.ReadAllBytes(ws.OriginalWav(inIt[1]));
            Check("previews an original", originalOther.Length > 44);

            Directory.CreateDirectory(dir);
            var newSound = Tone(inIt[0].SampleRate > 0 ? inIt[0].SampleRate : 44100, Math.Clamp(inIt[0].Channels, 1, 2), 1.0, 523);
            var src = Path.Combine(dir, "replacement.wav");
            File.WriteAllBytes(src, Wav(newSound));
            var outDir = Path.Combine(dir, "out");
            var build = ws.Build(new Dictionary<string, string> { [inIt[0].Key] = src }, outDir, _ => { });
            Console.WriteLine("  " + build.Summary + "  " + string.Join(" | ", build.Notes));
            Check("built", build.Replaced == 1 && build.Failed == 0);

            var outWs = AudioWorkspace.Open(GameRegistry.Find(profile.Engine == AudioEngine.Fmod ? GameRegistry.AnyFmodId : GameRegistry.AnyWwiseId), outDir);
            outWs.Load(_ => { });
            var mine = outWs.Items.First(i => i.Id == inIt[0].Id && i.Container.EndsWith(Path.GetFileName(target.Path)) || i.Id == inIt[0].Id);
            var heard = WwiseWem.ReadWav(File.ReadAllBytes(outWs.OriginalWav(mine))).Pcm;
            var snr = Snr(newSound.Pcm, heard);
            Check("the built sound decodes as the replacement", snr > 15, $"{snr:0.0} dB ({mine.Codec})");
            if (profile.Engine == AudioEngine.Fmod)
            {
                var other = outWs.Items.First(i => i.Id == inIt[1].Id);
                var otherNow = WwiseWem.ReadWav(File.ReadAllBytes(outWs.OriginalWav(other))).Pcm;
                var was = WwiseWem.ReadWav(originalOther).Pcm;
                Check("an untouched sound in the same bank is sample-identical to the original decode", otherNow.AsSpan().SequenceEqual(was));
                Check("the bank keeps its sample count and names",
                      outWs.Items.Count == target.Count && outWs.Items.Select(i => i.Name).SequenceEqual(ws.In(target.Path).Select(i => i.Name)));
            }
            Check("the install was not touched", !Directory.EnumerateFiles(ws.Root, "*", SearchOption.AllDirectories).Any(f => File.GetLastWriteTimeUtc(f) > t0));
        }
        catch (Exception ex) { Check("ran without an exception", false, ex.ToString()); }
        finally { try { Directory.Delete(dir, true); } catch { } }
        return Done();
    }
}
