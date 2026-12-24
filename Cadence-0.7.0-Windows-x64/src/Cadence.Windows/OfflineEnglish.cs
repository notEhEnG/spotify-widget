using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Cadence.Core;

namespace Cadence.Windows;

// Per-window, with one cancellable CPU worker for the current document. Lyrics
// travel over anonymous pipes only, never the command line, a socket or a log.
internal sealed class OfflineEnglish(ImmersiveLyrics lyrics, ImmersivePicker picker) : IDisposable
{
    private CancellationTokenSource? _job;
    private LyricDocument? _song;
    private bool? _enabled;
    private EnglishLines? _english;
    private bool _finished;
    internal Task Ready { get; private set; } = Task.CompletedTask;

    internal void Sync(LyricDocument? song, int active, bool enabled, bool useModel)
    {
        if (ReferenceEquals(song, _song) && _enabled == enabled) return;
        Dispose();
        if (!ReferenceEquals(song, _song))
        {
            _song = song;
            _english = null;
            _finished = false;
        }
        _enabled = enabled;
        lyrics.SetEnglish(null);
        picker.EnglishStatus(enabled, enabled ? "On" : "Off");
        if (!enabled || song == null || song.Instrumental) return;
        if (_english != null && _finished)
        {
            lyrics.SetEnglish(_english);
            return;
        }
        _job = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        Ready = TranslateAsync(song, active, useModel, _job);
    }

    private async Task TranslateAsync(LyricDocument song, int active, bool useModel, CancellationTokenSource job)
    {
        var token = job.Token;
        try
        {
            var english = _english ??= new EnglishLines(song);
            var path = Path.Combine(AppContext.BaseDirectory, "data", "translations", english.FileName);
            if (File.Exists(path) && new FileInfo(path).Length <= 1_000_000)
            {
                var text = await File.ReadAllTextAsync(path, token);
                token.ThrowIfCancellationRequested();
                english.ApplyReviewed(text);
                lyrics.SetEnglish(english);
            }
            var pending = english.Pending(active);
            if (pending.Length == 0 || !useModel)
            {
                _finished = true;
                picker.EnglishStatus(true, pending.Length == 0 ? "Ready" : "On");
                return;
            }
            picker.EnglishStatus(true, "Translating…");
            string status = await RunAsync(english, pending, () =>
            {
                if (_job == job && song.IsSynced) lyrics.SetEnglish(english);
            }, token);
            token.ThrowIfCancellationRequested();
            _finished = true;
            lyrics.SetEnglish(english);
            picker.EnglishStatus(true, status switch
            {
                "english" => "Already English",
                "unsupported" => "Unavailable",
                _ => "Ready"
            });
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or JsonException or UnauthorizedAccessException
            or OperationCanceledException or InvalidOperationException or FormatException)
        {
            if (_job == job) picker.EnglishStatus(true, "Unavailable");
        }
    }

    private static async Task<string> RunAsync(EnglishLines english, int[] pending, Action changed, CancellationToken token)
    {
        string app = AppContext.BaseDirectory;
        string runtime = Path.GetFullPath(Path.Combine(app, "..", "Translator", "runtime", "python.exe"));
        var start = new ProcessStartInfo(runtime)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            CreateNoWindow = true, WorkingDirectory = app,
            ArgumentList = { "-I", "-B", "-X", "utf8", Path.Combine(app, "english.py") }
        };
        using var process = Process.Start(start) ?? throw new IOException("Translation worker unavailable.");
        using var cancel = token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
        });
        // Drain diagnostics without storing potentially identifying text.
        var drain = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        await JsonSerializer.SerializeAsync(process.StandardInput.BaseStream,
            pending.ToDictionary(i => i, i => english.Originals[i]), cancellationToken: token);
        process.StandardInput.Close();
        string status = "unsupported";
        while (await process.StandardOutput.ReadLineAsync(token) is { } row)
        {
            token.ThrowIfCancellationRequested();
            using var data = JsonDocument.Parse(row);
            if (data.RootElement.TryGetProperty("status", out var result)) status = result.GetString() ?? status;
            if (!data.RootElement.TryGetProperty("lines", out var batch)) continue;
            foreach (var item in batch.EnumerateObject())
                if (int.TryParse(item.Name, out int index) && item.Value.GetString() is string text)
                    english.ApplyAutomatic(index, text);
            changed();
        }
        await process.WaitForExitAsync(token);
        await drain;
        if (process.ExitCode != 0) throw new IOException("Translation did not complete.");
        return status;
    }

    public void Dispose()
    {
        var job = _job;
        _job = null;
        job?.Cancel();
        job?.Dispose();
    }
}
