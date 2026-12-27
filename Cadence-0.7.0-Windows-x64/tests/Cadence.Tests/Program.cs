using System.Net;
using System.Text;
using Cadence.Core;

int passed = 0, failed = 0;
var results = new List<object>();
async Task Check(string name, Func<Task> action)
{
    try { await action(); passed++; Console.WriteLine("PASS " + name); results.Add(new { name, status = "PASS" }); }
    catch (Exception error) { failed++; Console.WriteLine("FAIL " + name + ": " + error.Message); results.Add(new { name, status = "FAIL", error = error.Message }); }
}
void Assert(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
Task Sync(Action action) { action(); return Task.CompletedTask; }

await Check("Clock interpolates smoothly between media events", () => Sync(() =>
{
    var clock = new PlaybackClock(); clock.Update(20, 180, true, 10);
    Assert(Math.Abs(clock.Position(10.5) - 20.5) < .001, "half second interpolation");
    Assert(Math.Abs(clock.Position(13) - 23) < .001, "three seconds interpolation");
}));
await Check("Pause, resume, seek and endpoint clamping", () => Sync(() =>
{
    var clock = new PlaybackClock(); clock.Update(40, 100, false, 0); Assert(clock.Position(60) == 40, "pause holds");
    clock.Update(40, 100, true, 60); Assert(clock.Position(65) == 45, "resume advances");
    clock.Update(5, 100, true, 65); Assert(clock.Position(65) == 5, "seek resets anchor");
    Assert(clock.Position(500) == 100, "clamp at duration"); Assert(clock.Position(64) == 5, "no clock reversal");
    clock.Update(double.NaN, double.NaN, true, 0); Assert(clock.Position(5) == 0, "invalid input safe");
}));
await Check("Position formatting handles hours and invalid inputs", () => Sync(() =>
{
    Assert(PlaybackClock.Format(65) == "1:05", "minutes"); Assert(PlaybackClock.Format(3605) == "1:00:05", "hours");
    Assert(PlaybackClock.Format(-2) == "0:00" && PlaybackClock.Format(double.NaN) == "0:00", "invalid");
}));
await Check("LRC supports timestamps, fractions, multiple stamps and metadata", () => Sync(() =>
{
    var lrc = LrcParser.Parse("[ar:Fixture]\n[00:01.5][00:03.050]A line\n[00:02.12]Another line\n[00:04.000]\n");
    Assert(lrc.Lines.Count == 4, "line count"); Assert(lrc.Lines[0].Seconds == 1.5, "tenths");
    Assert(lrc.Lines[1].Seconds == 2.12 && lrc.Lines[2].Seconds == 3.05, "sort and hundredths");
    Assert(lrc.Lines[3].Text == "", "blank lyric preserved");
    var mixed = LrcParser.Parse("[00:01]One\r[00:02]Two\r\n[00:03]Three");
    Assert(mixed.Lines.Select(line => line.Text).SequenceEqual(["One", "Two", "Three"]), "mixed line endings");
}));
await Check("LRC offsets and duplicate timestamps stay deterministic", () => Sync(() =>
{
    var lrc = LrcParser.Parse("[offset:500]\n[00:01.00]First\n[00:01.00]First\n[00:02.00]Second");
    Assert(lrc.Lines.Count == 2 && lrc.Lines[0].Seconds == .5, "positive offset advances");
    Assert(lrc.ActiveIndex(.49) == -1 && lrc.ActiveIndex(.5) == 0 && lrc.ActiveIndex(1.5) == 1, "boundary search");
    var later = LrcParser.Parse("[offset:-500]\n[00:01.00]Later"); Assert(later.Lines[0].Seconds == 1.5, "negative offset delays");
}));
await Check("Unsynced and malformed lyrics have usable fallback", () => Sync(() =>
{
    var plain = LrcParser.Parse("Just words\nMore words"); Assert(!plain.IsSynced && plain.PlainText == "Just words\nMore words", "plain text");
    var invalid = LrcParser.Parse("[00:99.00]bad timestamp"); Assert(!invalid.IsSynced, "reject invalid seconds");
    Assert(!LrcParser.Parse("[\uFF10\uFF10:01]bad digits").IsSynced, "non-ASCII timestamp falls back safely");
    Assert(new LyricDocument([]).ActiveIndex(4) == -1, "empty lookup");
}));
await Check("Lyrics matching rejects different recording, artist and duration", () => Sync(() =>
{
    var track = new TrackIdentity("A Song", "An Artist", "Album", 180);
    Assert(LyricMatch.Accept(track, "a song", " an   artist ", 182), "minor formatting tolerated");
    Assert(!LyricMatch.Accept(track, "A Song (Live)", "An Artist", 180), "different title");
    Assert(!LyricMatch.Accept(track, "A Song", "Someone Else", 180), "different artist");
    Assert(!LyricMatch.Accept(track, "A Song", "An Artist", 183), "different duration");
    var fractional = new TrackIdentity("Mr. Know It All", "Teddy Swims", "Mr. Know It All", 198.4);
    Assert(LyricMatch.Accept(fractional, "Mr. Know It All", "Teddy Swims", 196), "rounded two-second LRCLIB match accepted");
    Assert(LyricMatch.Accept(fractional, "Mr Know It All", "Teddy Swims", 198), "period abbreviation difference tolerated");
    Assert(!LyricMatch.Accept(fractional, "Mr. Know It All", "Teddy Swims", 195), "beyond two rounded seconds rejected");
}));

await Check("Lyrics client falls back to /api/search when /api/get misses or mismatches", async () =>
{
    string searchBody = "[" +
        "{\"trackName\":\"Mr. Know It All\",\"artistName\":\"Teddy Swims\",\"albumName\":\"Other\",\"duration\":196,\"instrumental\":false,\"syncedLyrics\":null,\"plainLyrics\":\"Plain only\"}," +
        "{\"trackName\":\"Mr. Know It All\",\"artistName\":\"Teddy Swims\",\"albumName\":\"Mr. Know It All - Single\",\"duration\":198,\"instrumental\":false,\"syncedLyrics\":\"[00:16.50]She like the low\",\"plainLyrics\":null}," +
        "{\"trackName\":\"Mr. Know It All\",\"artistName\":\"Teddy Swims\",\"albumName\":\"Wrong\",\"duration\":120,\"instrumental\":false,\"syncedLyrics\":\"[00:01.00]Too short\",\"plainLyrics\":null}" +
        "]";
    var handler = new FakeHandler((request, cancellation) =>
    {
        if (request.RequestUri!.AbsolutePath == "/api/get")
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"trackName\":\"Mr. Know It All\",\"artistName\":\"Teddy Swims\",\"duration\":186,\"instrumental\":false,\"syncedLyrics\":\"[00:01.00]Wrong cut\"}", Encoding.UTF8, "application/json")
            });
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(searchBody, Encoding.UTF8, "application/json") });
    });
    using var http = new HttpClient(handler);
    var result = await new LyricsClient(http).GetAsync(new("Mr. Know It All", "Teddy Swims", "Mr. Know It All", 198.4), default);
    Assert(result.Document?.IsSynced == true && result.Document.Lines[0].Text == "She like the low", "fallback picks closest synced match");
    Assert(handler.Count == 2, "one fallback search after mismatch");
});

string payload = "{\"trackName\":\"A Song\",\"artistName\":\"An Artist\",\"duration\":180,\"instrumental\":false,\"syncedLyrics\":\"[00:01.00]Original fixture words\",\"plainLyrics\":null}";
var identity = new TrackIdentity("A Song", "An Artist", "An Album", 180);
await Check("Online lookup encodes metadata, identifies client and caches per track", async () =>
{
    var handler = new FakeHandler((request, cancellation) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload, Encoding.UTF8, "application/json") }));
    using var http = new HttpClient(handler); var client = new LyricsClient(http);
    var result = await client.GetAsync(identity, default); var cached = await client.GetAsync(identity, default);
    Assert(result.Document?.IsSynced == true && cached.Document == result.Document, "synced response");
    Assert(handler.Count == 1, "only one request");
    Assert(handler.Uri!.Host == "lrclib.net" && handler.Uri.Query.Contains("duration=180"), "exact provider and duration");
    Assert(handler.UserAgent.Contains("Cadence/0.8.0"), "client identified");
    await client.GetAsync(identity, default, refresh: true);
    Assert(handler.Count == 2, "explicit retry bypasses a cached result");
});
await Check("Provider 404 is a normal unavailable state", async () =>
{
    var handler = new FakeHandler((request, cancellation) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
    using var http = new HttpClient(handler); var result = await new LyricsClient(http).GetAsync(identity, default);
    Assert(result.Document is null && result.Status.Contains("No matching lyrics"), "graceful missing track");
});
await Check("429 honors provider cooldown without repeated requests", async () =>
{
    var handler = new FakeHandler((request, cancellation) => { var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests); response.Headers.RetryAfter = new(TimeSpan.FromSeconds(120)); return Task.FromResult(response); });
    using var http = new HttpClient(handler); var client = new LyricsClient(http);
    await client.GetAsync(identity, default); await client.GetAsync(identity with { Title = "Next song" }, default);
    Assert(handler.Count == 1, "no request during cooldown");
});
await Check("Malformed, oversized and mismatched responses cannot become lyrics", async () =>
{
    foreach (string body in new[] { "not-json", payload.Replace("An Artist", "Wrong Artist"), new string('x', 1_000_001) })
    {
        using var http = new HttpClient(new FakeHandler((request, cancellation) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) })));
        Assert((await new LyricsClient(http).GetAsync(identity, default)).Document is null, "bad provider response rejected");
    }
});
await Check("Track-change cancellation stops the old request", async () =>
{
    var handler = new FakeHandler(async (request, cancellation) => { await Task.Delay(5000, cancellation); return new HttpResponseMessage(HttpStatusCode.OK); });
    using var http = new HttpClient(handler); using var cancellation = new CancellationTokenSource(30);
    bool canceled = false;
    try { await new LyricsClient(http).GetAsync(identity, cancellation.Token); } catch (OperationCanceledException) { canceled = true; }
    Assert(canceled, "request canceled");
});
await Check("Invalid metadata never triggers an external lyrics request", async () =>
{
    var handler = new FakeHandler((request, cancellation) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
    using var http = new HttpClient(handler); var client = new LyricsClient(http);
    foreach (var track in new[] { identity with { Title = "" }, identity with { Artist = "" }, identity with { Duration = double.NaN }, identity with { Duration = 0 } })
        Assert((await client.GetAsync(track, default)).Document is null, "invalid metadata rejected");
    Assert(handler.Count == 0, "no external request");
});
await Check("Provider instrumental and plain lyrics states are preserved", async () =>
{
    foreach (bool instrumental in new[] { true, false })
    {
        string body = "{\"trackName\":\"A Song\",\"artistName\":\"An Artist\",\"duration\":180,\"instrumental\":" + (instrumental ? "true" : "false") + ",\"syncedLyrics\":null,\"plainLyrics\":\"Original plain-text fixture\"}";
        using var http = new HttpClient(new FakeHandler((request, cancellation) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) })));
        var result = await new LyricsClient(http).GetAsync(identity, default);
        Assert(instrumental ? result.Document?.Instrumental == true : result.Document?.PlainText == "Original plain-text fixture", "correct lyrics mode");
    }
});
await Check("Settings preserve earlier values and recover from partial final write", async () =>
{
    string directory = Path.Combine(AppContext.BaseDirectory, "verification-data", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
    string path = Path.Combine(directory, "settings.jsonl"); var journal = new SettingsJournal(path);
    Assert(!journal.Load().OnlineLyrics, "online off by default");
    await journal.SaveAsync(new() { Mode = "Mini", Width = 999, Left = -900 });
    await journal.SaveAsync(new() { Mode = "Artwork", AlwaysOnTop = false });
    await File.AppendAllTextAsync(path, "{incomplete");
    var recovered = journal.Load(); Assert(recovered.Mode == "Artwork" && !recovered.AlwaysOnTop, "last complete snapshot");
    Assert(File.ReadAllLines(path).Length == 3, "old data preserved");
    var safe = new WidgetSettings { Mode = "invalid", Width = double.NaN, LyricOffsetSeconds = 999 }.Sanitize();
    Assert(safe.Mode == "Mini" && safe.Width == 560 && safe.LyricOffsetSeconds == 10, "invalid preferences sanitized");
    Assert(new WidgetSettings().Mode == "Mini" && new WidgetSettings().BackgroundStyle == "Album", "compact artwork defaults");
    Assert(safe.MiniWidth == 360 && new WidgetSettings { MiniWidth = 250, Width = 640 }.Sanitize() is { MiniWidth: 300, Width: 640 },
        "Mini width is sanitized independently of the expanded views");
    Assert(new WidgetSettings { BackgroundStyle = "invalid" }.Sanitize().BackgroundStyle == "Album", "background preference sanitized");
    await journal.SaveAsync(new() { BackgroundStyle = "Glass", ReducedMotion = true, ShowRemainingTime = true });
    Assert(journal.Load() is { BackgroundStyle: "Glass", ReducedMotion: true, ShowRemainingTime: true }, "appearance and time display preferences persist without losing earlier rows");
    await journal.SaveAsync(new() { WaveIntensity = "Subtle", CompactPlayer = true, AnimatedWaveform = false, StartHidden = true, MarkedTracks = ["demo"] });
    Assert(journal.Load() is { WaveIntensity: "Subtle", CompactPlayer: true, AnimatedWaveform: false, StartHidden: true, MarkedTracks: ["demo"] },
        "overflow and startup preferences survive reload");
    Assert(new WidgetSettings { WaveIntensity = "invalid" }.Sanitize().WaveIntensity == "Normal", "unknown wave intensity falls back");
    Assert(journal.Load().WaveColors == "Album", "older settings load the album palette");
    await journal.SaveAsync(journal.Load() with { WaveColors = "Aurora" });
    Assert(journal.Load().WaveColors == "Aurora" && !journal.Load().AnimatedWaveform, "palette persists independently of waveform visibility");
    Assert(new WidgetSettings { WaveColors = "invalid" }.Sanitize().WaveColors == "Album", "unknown wave palette falls back");
    Assert(new WidgetSettings { Mode = "Strip", StripWidth = 200 }.Sanitize() is { Mode: "Strip", StripWidth: 320 }, "strip mode and min width sanitized");
    var withOffsets = new WidgetSettings { TrackOffsets = new() { ["track-a"] = 2.5, ["track-b"] = 99 } }.Sanitize();
    Assert(withOffsets.EffectiveLyricOffset("track-a") == 2.5 && withOffsets.EffectiveLyricOffset("track-b") == 10, "per-track lyric offsets clamp and resolve cleanly");
});
await Check("Disk lyric cache stores and serves repeat lookups offline", async () =>
{
    string cacheDir = Path.Combine(AppContext.BaseDirectory, "verification-data", "lyrics-" + Guid.NewGuid().ToString("N"));
    var diskCache = new LyricDiskCache(cacheDir);
    var handler = new FakeHandler((request, cancellation) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload, Encoding.UTF8, "application/json") }));
    using var http1 = new HttpClient(handler);
    var client1 = new LyricsClient(http1, diskCache);
    var first = await client1.GetAsync(identity, default);
    Assert(first.Document?.IsSynced == true && handler.Count == 1, "initial fetch hits provider once");

    // Second fresh LyricsClient instance (empty RAM cache, failing network) should still hit disk cache
    var offlineHandler = new FakeHandler((request, cancellation) => throw new HttpRequestException("offline"));
    using var http2 = new HttpClient(offlineHandler);
    var client2 = new LyricsClient(http2, diskCache);
    var second = await client2.GetAsync(identity, default);
    Assert(second.Document?.IsSynced == true && offlineHandler.Count == 0 && second.Status.Contains("cached"), "disk cache serves offline repeat");
});
await Check("AudioSpectrumAnalyzer extracts non-zero frequency bands from sine audio and resets on silence", () => Sync(() =>
{
    var analyzer = new AudioSpectrumAnalyzer();
    var bands = new double[AudioSpectrumAnalyzer.BandCount];
    Assert(!analyzer.TryCopyBands(bands, out _), "no bands before audio arrives");

    var pcm = new float[AudioSpectrumAnalyzer.FftSize];
    for (int i = 0; i < pcm.Length; i++)
        pcm[i] = (float)(0.6 * Math.Sin(2 * Math.PI * 12 * i / pcm.Length));
    analyzer.PushMonoSamples(pcm);

    Assert(analyzer.TryCopyBands(bands, out double energy) && energy > 0.2 && bands.Max() > 0.2, "live tone produces spectrum energy");
    analyzer.Reset();
    Assert(!analyzer.TryCopyBands(bands, out _), "reset clears stale spectrum");
}));

await Check("English subtitles retain timestamp alignment and skip repeats and silent lines", () => Sync(() =>
{
    var song = LrcParser.Parse("[00:00]雨\n[00:01]\n[00:02]風\n[00:03]雨\n[00:04]星\n[00:05]月");
    var lines = new EnglishLines(song);
    Assert(lines.Pending(5).SequenceEqual(new[] { 3, 4, 5, 2 }), "visible range, next lines and one copy per phrase");
    lines.ApplyAutomatic(3, "Rain");
    Assert(lines.Captions[0] == "Rain" && lines.Captions[3] == "Rain" && lines.Captions[1] == null, "repeated translations aligned");
    lines.ApplyReviewed("wrong length");
    Assert(lines.Captions[0] == "Rain", "misaligned translation rejected");
    lines.ApplyReviewed("The rain\nWind\nRain again\nStars\nMoon");
    lines.ApplyAutomatic(3, "Never overwrite this phrase");
    Assert(lines.Captions[0] == "The rain" && lines.Captions[3] == "Rain again" && lines.Pending(0).Length == 0,
        "reviewed translations take precedence");
    Assert(!lines.Set(4, "星") && !lines.Set(42, "bad") && !lines.Set(1, "invalid"), "no duplicate, invalid or instrumental rows");
    var plain = new EnglishLines(new([], "Una luz\r\n\r\nEl mar"));
    plain.ApplyReviewed("A light\nThe sea");
    Assert(plain.Captions[2] == "The sea" && plain.Captions[1] == null, "plain text respects paragraph breaks");
    Assert(new WidgetSettings().EnglishSubtitles && !new WidgetSettings { EnglishSubtitles = false }.Sanitize().EnglishSubtitles,
        "translation preference starts enabled and can be disabled");
}));
await Check("Immersive visualizer preference is independent of the widget background", () => Sync(() =>
{
    var setting = new WidgetSettings { BackgroundStyle = "Glass", Visualizer = "Opal" }.Sanitize();
    Assert(setting.BackgroundStyle == "Glass" && setting.Visualizer == "Opal", "scene selection");
    Assert((setting with { Visualizer = "missing" }).Sanitize().Visualizer == "Afterglow", "unknown scene recovery");
    var single = (setting with { Visualizer = "Midnight", ImmersiveLayout = "Focus" }).Sanitize();
    Assert(single.Visualizer == "Midnight" && single.ImmersiveLayout == "Focus", "Midnight remembers Focus");
    Assert((single with { ImmersiveLayout = "unknown" }).Sanitize().ImmersiveLayout == "Flow", "unknown layout recovery");
    Assert((single with { ImmersiveLayout = "Scene" }).Sanitize().ImmersiveLayout == "Scene", "scene-only preference");
}));
await Check("Phrase timing aligns short, translated and final lines with the playback clock", () => Sync(() =>
{
    var song = LrcParser.Parse("[00:00]First\n[00:01]A\n[00:01]Translation\n[00:04]Last");
    Assert(song.Phrase(0, -.5, 30) == (0, .5), "negative offset clipped to playback");
    Assert(song.Phrase(0, 0, 30, 2) == (0, 4), "very short phrases grouped for loop safety");
    Assert(song.Phrase(1, .5, 30) == (1.5, 4.5), "simultaneous lines share a duration");
    Assert(song.Phrase(3, 0, 30) == (4, 10) && song.Phrase(3, 0, 5, 2) == null, "bounded outro and short ending");
    Assert(song.Phrase(-1, 0, 20) == null && song.Phrase(3, 0, double.NaN) == null, "invalid inputs");
}));
await Check("Immersive color modes and new scenes survive settings sanitation", () => Sync(() =>
{
    foreach (string name in new[] { "Prism", "Album", "Sweep", "White" })
    foreach (string scene in new[] { "Eclipse", "Vinyl" })
    {
        var clean = new WidgetSettings { Visualizer = scene, LyricInk = name }.Sanitize();
        Assert(clean.Visualizer == scene && clean.LyricInk == name, "scene and ink are independent");
    }
    Assert(new WidgetSettings { LyricInk = "unknown" }.Sanitize().LyricInk == "Prism", "default ink");
}));
await Check("Immersive bass attacks decay on sustained tones and rearm on a new rise", () => Sync(() =>
{
    var rhythm = new ImmersiveRhythm();
    var bands = new double[AudioSpectrumAnalyzer.BandCount];
    bands[0] = 0.1;
    rhythm.Sample(0, bands, 0.3, false);
    bands[0] = 0.7;
    var strike = rhythm.Sample(0.04, bands, 0.8, false);
    var tail = rhythm.Sample(0.24, bands, 0.8, false);
    Assert(strike.Hit > 0.9 && tail.Hit is > 0 and < 0.3, "one attack, then a time-based falloff");
    Assert(rhythm.Sample(0.54, bands, 0.8, false).Hit < 0.05, "sustained bass stays calm");
    bands[0] = 0.1;
    rhythm.Sample(0.74, bands, 0.3, false);
    bands[0] = 0.65;
    Assert(rhythm.Sample(0.78, bands, 0.7, false).Hit > 0.8, "next rise fires after a quieter passage");
    Assert(rhythm.Sample(0.2, bands, 0.7, false).Hit == 0, "seeking resets the envelope");
    rhythm.Reset();
    Assert(rhythm.Sample(0.25, bands, 0.7, false).Hit == 0, "a track starts without a false beat");
}));
await Check("Immersive high frequencies, silence and demo rhythm stay independent", () => Sync(() =>
{
    var analyzer = new AudioSpectrumAnalyzer();
    var samples = new float[AudioSpectrumAnalyzer.FftSize];
    for (int i = 0; i < samples.Length; i++)
        samples[i] = (float)(0.5 * Math.Sin(2 * Math.PI * 32 * i / samples.Length));
    analyzer.PushMonoSamples(samples);
    var bands = new double[AudioSpectrumAnalyzer.BandCount];
    Assert(analyzer.TryCopyBands(bands, out double energy), "tone reaches analyzer");
    var rhythm = new ImmersiveRhythm();
    Assert(rhythm.Sample(0, [], 1, false) == default, "no invented beat without capture");
    var high = rhythm.Sample(0.04, bands, energy, false);
    Assert(high.Treble is > 0.5 and <= 1 && high.Bass < 0.01 && high.Hit == 0, "sparkle without a bass hit");
    Assert(rhythm.Sample(0.08, bands, 0, false) == default, "silence discards stale bands");
    var downbeat = rhythm.Sample(0, [], 0, true);
    var offbeat = rhythm.Sample(0.24, [], 0, true);
    Assert(downbeat.Hit > offbeat.Hit && downbeat.Treble < offbeat.Treble, "preview alternates kick and hats");
    Assert(rhythm.Sample(0.24, [], 0, true) == offbeat, "paused preview holds its frame");
}));

await Check("Relaxed lyrics matching cleans Spotify tags, matches multi-artists and guards variants", () => Sync(() =>
{
    var remastered = new TrackIdentity("A Song - Remastered 2011", "Artist A, Artist B", "Album", 200);
    Assert(!LyricMatch.Accept(remastered, "A Song", "Artist A & Artist B", 200), "strict mode rejects cleaned differences");
    Assert(LyricMatch.Accept(remastered, "A Song", "Artist A & Artist B", 200, relaxed: true), "remastered suffix and & multi-artist accepted");
    Assert(LyricMatch.Accept(remastered, "A Song", "Artist A", 205, relaxed: true), "primary artist and +5s duration accepted");
    Assert(LyricMatch.Accept(remastered, "A Song", "Artist A", 195, relaxed: true), "primary artist and -5s duration accepted");
    Assert(!LyricMatch.Accept(remastered, "A Song", "Artist A", 206, relaxed: true), "+6s duration rejected");
    Assert(!LyricMatch.Accept(remastered, "A Song", "Artist A", 194, relaxed: true), "-6s duration rejected");
    Assert(!LyricMatch.Accept(remastered, "A Song", "Someone Else", 200, relaxed: true), "unrelated artist rejected");

    var featured = new TrackIdentity("A Song (feat. Other)", "Artist A", "Album", 180);
    Assert(LyricMatch.Accept(featured, "A Song", "Artist A", 180, relaxed: true), "feat suffix cleaned");
    var withTrack = new TrackIdentity("A Song (with Other)", "Artist A", "Album", 180);
    Assert(LyricMatch.Accept(withTrack, "A Song", "Artist A", 180, relaxed: true), "with suffix cleaned");
    var radioEdit = new TrackIdentity("A Song - Radio Edit", "Artist A", "Album", 180);
    Assert(LyricMatch.Accept(radioEdit, "A Song", "Artist A", 180, relaxed: true), "radio edit suffix cleaned");
    var fromMovie = new TrackIdentity("A Song (From \"The Film\")", "Artist A", "Album", 180);
    Assert(LyricMatch.Accept(fromMovie, "A Song", "Artist A", 180, relaxed: true), "from soundtrack suffix cleaned");

    var studio = new TrackIdentity("A Song", "An Artist", "Album", 180);
    Assert(!LyricMatch.Accept(studio, "A Song (Live)", "An Artist", 180, relaxed: true), "live variant rejected");
    Assert(!LyricMatch.Accept(studio, "A Song (Remix)", "An Artist", 180, relaxed: true), "remix variant rejected");
    Assert(!LyricMatch.Accept(studio, "A Song (Acoustic)", "An Artist", 180, relaxed: true), "acoustic variant rejected");
    Assert(!LyricMatch.Accept(studio, "A Song - Sped Up", "An Artist", 180, relaxed: true), "sped up variant rejected");
    Assert(!LyricMatch.Accept(studio, "A Song (Karaoke)", "An Artist", 180, relaxed: true), "karaoke variant rejected");
    Assert(!LyricMatch.Accept(studio, "A Song (Live - Remastered 2011)", "An Artist", 180, relaxed: true), "live remaster variant rejected");
}));

await Check("Lyrics client falls back to broad /api/search?q= on LRCLIB", async () =>
{
    var seenQueries = new List<string>();
    var handler = new FakeHandler((request, cancellation) =>
    {
        seenQueries.Add(request.RequestUri!.AbsoluteUri);
        if (request.RequestUri.Host == "lrclib.net" && request.RequestUri.AbsolutePath == "/api/get")
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        if (request.RequestUri.Host == "lrclib.net" && request.RequestUri.Query.Contains("track_name="))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]", Encoding.UTF8, "application/json") });
        if (request.RequestUri.Host == "lrclib.net" && request.RequestUri.Query.Contains("q="))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[{\"trackName\":\"Neon Sky\",\"artistName\":\"Artist A\",\"albumName\":\"Single\",\"duration\":203,\"instrumental\":false,\"syncedLyrics\":\"[00:05.00]Broad query line\",\"plainLyrics\":null}]", Encoding.UTF8, "application/json")
            });
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    });
    using var http = new HttpClient(handler);
    var result = await new LyricsClient(http).GetAsync(new("Neon Sky - Remastered 2011", "Artist A, Artist B", "Deluxe", 200), default);
    Assert(result.Document?.IsSynced == true && result.Document.Lines[0].Text == "Broad query line", "broad search returned synced lyrics");
    Assert(result.Status == "Synced lyrics · LRCLIB", "LRCLIB status preserved");
    Assert(seenQueries.Any(q => q.Contains("/api/search?q=")), "broad /api/search?q= executed");
    Assert(handler.Count == 3, "stopped once broad search found synced lyrics");
});

await Check("Lyrics client falls back to NetEase Cloud Music when LRCLIB misses", async () =>
{
    var handler = new FakeHandler((request, cancellation) =>
    {
        if (request.RequestUri!.Host == "lrclib.net")
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        if (request.RequestUri.Host == "music.163.com" && request.RequestUri.AbsolutePath == "/api/cloudsearch/pc")
        {
            Assert(request.Method == HttpMethod.Post, "NetEase search uses POST");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":{\"songs\":[{\"id\":998877,\"name\":\"Midnight Train\",\"dt\":211000,\"ar\":[{\"name\":\"Haruka\"}],\"al\":{\"name\":\"Night\"}}]}}", Encoding.UTF8, "application/json")
            });
        }
        if (request.RequestUri.Host == "music.163.com" && request.RequestUri.AbsolutePath == "/api/song/lyric")
        {
            Assert(request.RequestUri.Query.Contains("id=998877"), "NetEase lyric fetches matched song id");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"lrc\":{\"lyric\":\"[00:02.50]Leaving the station\"}}", Encoding.UTF8, "application/json")
            });
        }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    });
    using var http = new HttpClient(handler);
    var result = await new LyricsClient(http).GetAsync(new("Midnight Train", "Haruka", "Night", 210), default);
    Assert(result.Document?.IsSynced == true && result.Document.Lines[0].Text == "Leaving the station", "NetEase synced lyrics parsed");
    Assert(result.Status == "Synced lyrics · NetEase", "NetEase status label");
});

await Check("Lyrics client falls back to Lyrics.ovh when LRCLIB and NetEase miss", async () =>
{
    var handler = new FakeHandler((request, cancellation) =>
    {
        if (request.RequestUri!.Host == "api.lyrics.ovh")
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"lyrics\":\"Line one from ovh\\nLine two from ovh\"}", Encoding.UTF8, "application/json")
            });
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    });
    using var http = new HttpClient(handler);
    var result = await new LyricsClient(http).GetAsync(new("Quiet Harbor", "North Wind", "Album", 190), default);
    Assert(result.Document is { IsSynced: false } && result.Document.PlainText == "Line one from ovh\nLine two from ovh", "Lyrics.ovh plain lyrics returned");
    Assert(result.Status == "Unsynced lyrics · Lyrics.ovh", "Lyrics.ovh status label");
});

await Check("Local lyric library auto-loads Artist - Title, Title - Artist, sanitized names and takes priority with zero HTTP calls", async () =>
{
    string libDir = Path.Combine(AppContext.BaseDirectory, "verification-data", "local-lib-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(libDir);
    await File.WriteAllTextAsync(Path.Combine(libDir, "Artist One - First Song.lrc"), "[00:01.00]From artist-title lrc");
    await File.WriteAllTextAsync(Path.Combine(libDir, "Artist One - First Song.txt"), "Plain txt should lose to lrc");
    await File.WriteAllTextAsync(Path.Combine(libDir, "Second Song - Artist Two.lrc"), "[00:02.00]From title-artist lrc");
    await File.WriteAllTextAsync(Path.Combine(libDir, "Who - What Why.lrc"), "[00:03.00]Sanitized chars matched");
    await File.WriteAllTextAsync(Path.Combine(libDir, "Solo Title.txt"), "Plain local fallback");

    var library = new LocalLyricLibrary(libDir);
    var handler = new FakeHandler((request, cancellation) => throw new InvalidOperationException("HTTP should not be called when local library hits"));
    using var http = new HttpClient(handler);
    var client = new LyricsClient(http, localLibrary: library);

    var hit1 = await client.GetAsync(new("First Song - Remastered 2011", "Artist One", "Album", 200), default);
    Assert(hit1.Document?.IsSynced == true && hit1.Document.Lines[0].Text == "From artist-title lrc" && hit1.Status == "Synced lyrics · Local library", "Artist - Title .lrc preferred over .txt");

    var hit2 = await client.GetAsync(new("Second Song", "Artist Two", "Album", 200), default);
    Assert(hit2.Document?.IsSynced == true && hit2.Document.Lines[0].Text == "From title-artist lrc", "Title - Artist .lrc matched");

    var hit3 = await client.GetAsync(new("What? / Why:", "Who?", "Album", 200), default);
    Assert(hit3.Document?.IsSynced == true && hit3.Document.Lines[0].Text == "Sanitized chars matched", "Invalid Windows filename chars stripped cleanly");

    var hit4 = await client.GetAsync(new("Solo Title", "Any Artist", "Album", 200), default);
    Assert(hit4.Document is { IsSynced: false } && hit4.Document.PlainText == "Plain local fallback" && hit4.Status == "Unsynced lyrics · Local library", "Title-only .txt matched");

    Assert(handler.Count == 0, "zero HTTP calls when local library serves tracks");
    Assert(new LocalLyricLibrary(Path.Combine(libDir, "does-not-exist")).TryLoad(identity) is null, "missing directory returns null safely");
});

await Check("Valid web and URI pins normalize without tracking parameters", () => Sync(() =>
{
    const string id = "12345678901234567890Ab";
    foreach (var kind in new[] { "album", "track", "playlist" })
    {
        string canonical = $"spotify:{kind}:{id}";
        Assert(PinnedPlaylistStore.ParseUri($" https://open.spotify.com/{kind}/{id}?si=discard ") == canonical, "web");
        Assert(PinnedPlaylistStore.ParseUri(canonical) == canonical, "app");
    }
    foreach (var bad in new[] { "spotify:track:short", $"https://open.spotify.com.evil/track/{id}",
        $"https://open.spotify.com@other.com/track/{id}", $"spotify:track:{id}\n", $"spotify:artist:{id}", $"http://open.spotify.com/album/{id}" })
        Assert(PinnedPlaylistStore.ParseUri(bad) is null, "must reject invalid links");
}));
await Check("Pin ordering, rename, removal, rejection and recovery survive reload", () => Sync(() =>
{
    string file = Path.Combine(Path.GetTempPath(), $"cadence-pins-{Guid.NewGuid():N}.json");
    var pins = new PinnedPlaylistStore(file);
    try
    {
        pins.Pin("First", "spotify:playlist:0000000000000000000001");
        pins.Pin("Second", "spotify:track:0000000000000000000002");
        pins.Move(1, 0);
        pins.Rename(0, " One ");
        var saved = new PinnedPlaylistStore(file);
        saved.Reload();
        Assert(saved.Items[0].Name == "One" && saved.Items[1].Name == "First", "order");
        try { saved.Pin("Again", saved.Items[0].Uri); throw new Exception("duplicate accepted"); }
        catch (ArgumentException) { }
        saved.Remove(1);
        pins.Reload();
        Assert(pins.Items.Count == 1, "remove");
        File.WriteAllText(file, "[");
        try { pins.Reload(); throw new Exception("bad file accepted"); }
        catch (System.Text.Json.JsonException) { }
        Assert(pins.Items.Count == 1 && File.ReadAllText(file) == "[", "preserve malformed file");
    }
    finally { File.Delete(file); }
}));
await Check("0.7.x journal migration, display bounds and opt-in defaults", async () =>
{
    var path = Path.Combine(Path.GetTempPath(), $"cadence-migration-{Guid.NewGuid():N}.jsonl");
    try
    {
        await File.WriteAllTextAsync(path, "{\"Mode\":\"Strip\",\"MarkedTracks\":[\"abc\"],\"GhostMode\":true}\n{");
        var journal = new SettingsJournal(path);
        var prior = journal.Load();
        Assert(prior.GhostMode && prior.MarkedTracks.Single() == "abc" && prior.Mode == "Strip", "legacy");
        Assert(prior.GhostOpacity == .78 && prior.LyricScale == "Medium" && !prior.PinHud && !prior.SyncSpotifyLikes, "defaults");
        await journal.SaveAsync(prior with { LyricScale = "ExtraLarge", BackgroundDim = 2,
            ImmersiveMonitor = "  DISPLAY2 ", GhostOpacity = .05, CardOpacity = 1.7, PinHud = true, SyncSpotifyLikes = true });
        var next = journal.Load();
        Assert(next.LyricScale == "ExtraLarge" && next.GhostOpacity == .35 && next.CardOpacity == 1 &&
            next.BackgroundDim == .65 && next.ImmersiveMonitor == "DISPLAY2" && next.PinHud && next.SyncSpotifyLikes, "roundtrip");
        var invalid = (next with { LyricScale = "XXS", BackgroundDim = double.NaN, CardOpacity = double.PositiveInfinity,
            GhostOpacity = 1, ImmersiveMonitor = "\0" }).Sanitize();
        Assert(invalid is { LyricScale:"Medium", BackgroundDim:0, CardOpacity:.86, GhostOpacity:.90, ImmersiveMonitor:"" }, "sanitize");
    }
    finally { File.Delete(path); }
});
await Check("Spotify authorization, session encryption, API behavior and offline fixtures", SpotifyTests.Run);
await Check("Immersive shortcut dispatch and adaptive readability", () => Sync(ImmersiveTests.Run));
Console.WriteLine($"RESULT: {passed} passed, {failed} failed. No network or live playback commands used.");
if (args.Contains("--live-lyrics"))
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
    var result = await new LyricsClient(http).GetAsync(new("I Want to Live", "Borislav Slavov", "Baldur's Gate 3 (Original Game Soundtrack)", 233), default);
    Console.WriteLine("PUBLIC_SAMPLE_LYRICS: " + System.Text.Json.JsonSerializer.Serialize(new { hasLyrics = result.Document is not null, synced = result.Document?.IsSynced ?? false, status = result.Status, userPlaybackMetadataSent = false }));
    if (result.Document is null) failed++;
}
if (args.Length == 2 && args[0] == "--report")
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
    using var file = new FileStream(args[1], FileMode.CreateNew);
    await System.Text.Json.JsonSerializer.SerializeAsync(file, new { passed, failed, tests = results }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
}
return failed == 0 ? 0 : 1;

sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    public int Count { get; private set; }
    public Uri? Uri { get; private set; }
    public string UserAgent { get; private set; } = "";
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        Count++; Uri = request.RequestUri; UserAgent = request.Headers.UserAgent.ToString(); return respond(request, cancellation);
    }
}
