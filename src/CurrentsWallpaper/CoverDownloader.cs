using System.Net.Http;
using System.Text.Json;

namespace CurrentsWallpaper;

/// <summary>
/// Fetches the album artwork from Apple's public iTunes Search API on first run, so users do not have to
/// find it themselves. The image is never shipped with the app or stored in the repository.
/// </summary>
internal static class CoverDownloader
{
    /// <summary>Apple Music / iTunes id of the album "Currents" (Tame Impala, 2015).</summary>
    private const long AlbumId = 1440838039;

    /// <summary>Downloads the artwork to %APPDATA%\CurrentsWallpaper\cover.jpg. Returns its path, or null on failure.</summary>
    public static string? TryDownload()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("CurrentsWallpaper/1.0");
            string json = http.GetStringAsync($"https://itunes.apple.com/lookup?id={AlbumId}").GetAwaiter().GetResult();
            using var doc = JsonDocument.Parse(json);
            var results = doc.RootElement.GetProperty("results");
            if (results.GetArrayLength() == 0) return null;
            string? small = results[0].GetProperty("artworkUrl100").GetString();
            if (string.IsNullOrEmpty(small)) return null;
            string url = small.Replace("100x100bb", "1200x1200bb");

            byte[] image = http.GetByteArrayAsync(url).GetAwaiter().GetResult();
            Directory.CreateDirectory(Settings.Folder);
            string path = Path.Combine(Settings.Folder, "cover.jpg");
            File.WriteAllBytes(path, image);
            return path;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or JsonException
                                      or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
