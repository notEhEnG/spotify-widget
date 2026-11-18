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
    Assert(new LyricDocument([]).ActiveIndex(4) == -1, "empty lookup");
}));
await Check("Lyrics matching rejects different recording, artist and duration", () => Sync(() =>
{
    var track = new TrackIdentity("A Song", "An Artist", "Album", 180);
    Assert(LyricMatch.Accept(track, "a song", " an   artist ", 182), "minor formatting tolerated");
    Assert(!LyricMatch.Accept(track, "A Song (Live)", "An Artist", 180), "different title");
    Assert(!LyricMatch.Accept(track, "A Song", "Someone Else", 180), "different artist");
    Assert(!LyricMatch.Accept(track, "A Song", "An Artist", 183), "different duration");
}));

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
    Assert(handler.UserAgent.Contains("Cadence/0.2.0"), "client identified");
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
});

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
