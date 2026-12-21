using System.Text;
using System.Text.RegularExpressions;
using Whisper.net;

namespace VoiceTyper;

class Transcriber : IDisposable
{
    const string BaseUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/";
    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    static readonly SemaphoreSlim DownloadLock = new(1);

    WhisperFactory? factory;
    string? loaded;

    public async Task<string> Run(float[] audio, Settings settings, Action<string> status)
    {
        // Whisper is unreliable on clips shorter than about a second.
        if (audio.Length < 20_000) Array.Resize(ref audio, 20_000);

        var model = settings.Model;
        if (loaded != model)
        {
            var path = await Download(model, percent => status($"Downloading model (once)... {percent}%"));
            status("Loading model...");
            factory?.Dispose();
            factory = null;
            loaded = null;
            factory = await Task.Run(() => WhisperFactory.FromPath(path));
            loaded = model;
        }

        status("Transcribing...");
        return await Task.Run(async () =>
        {
            var builder = factory!.CreateBuilder()
                .WithLanguage(settings.Language)
                .WithThreads(Math.Clamp(Environment.ProcessorCount - 2, 1, 8));
            if (settings.Translate) builder.WithTranslate();
            await using var processor = builder.Build();

            var text = new StringBuilder();
            await foreach (var segment in processor.ProcessAsync(audio)) text.Append(segment.Text);

            // Drops markers such as [BLANK_AUDIO], and line breaks, which could send a message.
            var clean = Regex.Replace(text.ToString(), @"\[[^\]]*\]", "");
            return Regex.Replace(clean, @"\s+", " ").Trim();
        });
    }

    public static bool Downloading => DownloadLock.CurrentCount == 0;

    public static string ModelPath(string file) => Path.Combine(Settings.Folder, file);

    // Returns the model's path, downloading it first when needed.
    public static async Task<string> Download(string file, Action<int> progress)
    {
        await DownloadLock.WaitAsync();
        try { return await DownloadCore(file, progress); }
        finally { DownloadLock.Release(); }
    }

    static async Task<string> DownloadCore(string file, Action<int> progress)
    {
        var path = ModelPath(file);
        if (File.Exists(path)) return path;

        Directory.CreateDirectory(Settings.Folder);
        progress(0);
        var temp = path + ".part";

        using (var response = await Http.GetAsync(BaseUrl + file, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength;
            await using var source = await response.Content.ReadAsStreamAsync();
            await using var target = File.Create(temp);

            var buffer = new byte[1 << 17];
            long done = 0;
            var shown = 0;
            int read;
            while ((read = await source.ReadAsync(buffer)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read));
                done += read;
                if (total is not > 0) continue;
                var percent = (int)(done * 100 / total.Value);
                if (percent == shown) continue;
                shown = percent;
                progress(percent);
            }
            if (total is not null && done != total) throw new IOException("The model download was cut off.");
        }

        File.Move(temp, path, true);
        return path;
    }

    public void Dispose() => factory?.Dispose();
}
