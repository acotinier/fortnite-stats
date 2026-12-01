using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace FortniteStats;

/// Vérifie sur GitHub si une release plus récente existe, et l'installe à la place de l'exe en cours.
public static class Updater
{
    const string Repo = "acotinier/fortnite-stats";
    const string Asset = "FortniteStats.exe";

    public record Release(Version Version, string Page, string Download);

    public static Version Current { get; } = Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0));
    public static string CurrentText => $"{Current.Major}.{Current.Minor}.{Current.Build}";

    static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    static HttpClient Client()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"FortniteStats/{CurrentText}");   // GitHub refuse les requêtes sans User-Agent
        return http;
    }

    /// La dernière release, si elle est plus récente que cette version et contient l'exe ; sinon null.
    public static async Task<Release?> Check()
    {
        using var http = Client();
        http.Timeout = TimeSpan.FromSeconds(15);
        using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
        var root = doc.RootElement;
        if (!Version.TryParse(root.GetProperty("tag_name").GetString()?.TrimStart('v'), out var latest)) return null;
        var url = root.GetProperty("assets").EnumerateArray()
            .Where(a => a.GetProperty("name").GetString() == Asset)
            .Select(a => a.GetProperty("browser_download_url").GetString()).FirstOrDefault();
        return url is not null && Normalize(latest) > Current
            ? new Release(Normalize(latest), root.GetProperty("html_url").GetString() ?? $"https://github.com/{Repo}/releases/latest", url)
            : null;
    }

    /// Télécharge le nouvel exe, prend la place de l'actuel et relance l'app.
    /// Windows permet de renommer un exe en cours d'exécution : l'ancien devient « .old » et sera effacé au prochain lancement.
    public static async Task Install(Release release, IProgress<double> progress)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Emplacement de l'app introuvable.");
        var download = exe + ".download";
        using (var http = Client())
        using (var response = await http.GetAsync(release.Download, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? 0;
            await using var source = await response.Content.ReadAsStreamAsync();
            await using var target = File.Create(download);
            var buffer = new byte[1 << 16];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read));
                done += read;
                if (total > 0) progress.Report((double)done / total);
            }
        }

        // Garde-fou : un exe Windows commence par « MZ » ; une page d'erreur ou un fichier tronqué ne remplace rien.
        var head = new byte[2];
        await using (var check = File.OpenRead(download)) await check.ReadExactlyAsync(head);
        if (head[0] != 'M' || head[1] != 'Z' || new FileInfo(download).Length < 1_000_000)
        {
            File.Delete(download);
            throw new InvalidDataException("Le fichier téléchargé n'est pas l'app.");
        }

        var old = exe + ".old";
        File.Delete(old);
        File.Move(exe, old);
        try { File.Move(download, exe); }
        catch { File.Move(old, exe); throw; }   // on remet l'ancien exe en place plutôt que de laisser l'app sans exe
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
    }

    /// Efface l'exe remplacé lors de la dernière mise à jour.
    public static void Cleanup()
    {
        if (Environment.ProcessPath is not { } exe) return;
        try { File.Delete(exe + ".old"); File.Delete(exe + ".download"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public static void OpenPage(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}
