using System.Diagnostics;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace VoiceTyper;

// Gets new versions from the GitHub releases of the repository this exe was built from.
class Updater
{
    record Asset(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("browser_download_url")] string Url,
        [property: JsonPropertyName("digest")] string? Digest);
    record Release(
        [property: JsonPropertyName("tag_name")] string Tag,
        [property: JsonPropertyName("assets")] Asset[] Assets);

    const string AssetName = "VoiceTyper.exe";
    static readonly HttpClient Http = CreateClient();
    static readonly string Exe = Environment.ProcessPath!;
    static readonly string ReleaseUrl = Assembly.GetExecutingAssembly()
        .GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "ReleaseUrl").Value ?? "";

    public static readonly Version Current = Trim(Assembly.GetExecutingAssembly().GetName().Version!);

    bool checking;
    FileStream? verified; // stays open until exit, so nothing can lock or change the new exe before it starts

    public string Status { get; private set; } = ReleaseUrl == "" ? "This copy wasn't built on GitHub, so it can't update itself." : "";
    public bool Enabled => ReleaseUrl != "";
    public bool Ready { get; private set; }
    public event Action? Changed;

    static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        client.DefaultRequestHeaders.Add("User-Agent", "VoiceTyper");
        return client;
    }

    static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    void Set(string status)
    {
        Status = status;
        Changed?.Invoke();
    }

    public async Task Check(bool download)
    {
        if (!Enabled || checking || Ready) return;
        checking = true;
        try
        {
            Set("Checking...");
            using var response = await Http.GetAsync(ReleaseUrl);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) { Set("No releases yet."); return; }
            response.EnsureSuccessStatusCode();
            var release = (await response.Content.ReadFromJsonAsync<Release>())!;
            if (!Version.TryParse(release.Tag.TrimStart('v'), out var parsed)) throw new InvalidDataException($"Unknown version {release.Tag}.");
            var latest = Trim(parsed);
            if (latest <= Current) { Set("You have the newest version."); return; }
            if (!download) { Set($"Version {latest} is available."); return; }

            var asset = release.Assets.FirstOrDefault(a => a.Name == AssetName)
                ?? throw new InvalidDataException($"Version {latest} has no {AssetName}.");
            Set($"Downloading version {latest}...");
            await Download(asset);
            Ready = true;
            Set($"Version {latest} is ready.");
        }
        catch (Exception e)
        {
            Set("Update failed: " + e.Message);
        }
        finally
        {
            checking = false;
        }
    }

    async Task Download(Asset asset)
    {
        var path = Exe + ".new";
        await using (var source = await Http.GetStreamAsync(asset.Url))
        await using (var target = File.Create(path)) await source.CopyToAsync(target);

        var file = await OpenWhenFree(path);
        var hash = "sha256:" + Convert.ToHexStringLower(await SHA256.HashDataAsync(file));
        if (hash == asset.Digest)
        {
            verified = file;
            return;
        }
        file.Close();
        File.Delete(path);
        throw new InvalidDataException("The download doesn't match the file on GitHub.");
    }

    // Antivirus often holds a new exe for a moment.
    static async Task<FileStream> OpenWhenFree(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
            catch (IOException) when (attempt < 40) { await Task.Delay(500); }
        }
    }

    // Windows allows renaming an exe while it runs, so the new one can take its place.
    // The caller has to exit right after this.
    public static void SwapAndRestart(bool showWindow)
    {
        File.Move(Exe, Exe + ".old", true);
        try
        {
            File.Move(Exe + ".new", Exe);
            string[] args = ["--updated", Environment.ProcessId.ToString(), .. showWindow ? Array.Empty<string>() : ["--tray"]];
            Process.Start(Exe, args);
        }
        catch
        {
            File.Move(Exe + ".old", Exe, true);
            throw;
        }
    }

    public static void FinishUpdate(int oldProcess)
    {
        try
        {
            using var old = Process.GetProcessById(oldProcess);
            old.WaitForExit(15_000);
        }
        catch (ArgumentException) { } // already gone
        try { File.Delete(Exe + ".old"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // replaced by the next update
    }
}
