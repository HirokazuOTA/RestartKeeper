using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace RestartKeeper;

/// <summary>
/// 自動アップデート。
/// 配布サーバーに置いた version.json を確認し、新しいインストーラーをダウンロード・検証して
/// サイレントインストールする。
/// </summary>
public static class Updater
{
    // build.ps1 の -BaseUrl、deploy.ps1 の -PublicUrl と同じ場所（docs\DEPLOY.md）
    public const string ManifestUrl = "https://www.next-age.co.jp/restartkeeper/version.json";

    public record Manifest(string Version, string Url, string Sha256, string Notes);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        // .NET Framework 4.7.2 は OS の既定に従うが、Windows 8.1 では TLS 1.2 が既定で無効のことがあるため明示する
        try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
        return new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
    }

    public static Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0, 0);

    public static string CurrentVersionText => Normalize(CurrentVersion).ToString(3);

    /// <summary>新しいバージョンがあれば Manifest を返す。なければ null</summary>
    public static async Task<Manifest?> CheckAsync(CancellationToken ct = default)
    {
        string json;
        using (var res = await Http.GetAsync(ManifestUrl + "?t=" + DateTime.UtcNow.Ticks, ct)) // キャッシュ回避
        {
            res.EnsureSuccessStatusCode();
            json = await res.Content.ReadAsStringAsync();
        }
        var m = JsonSerializer.Deserialize<Manifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidOperationException("version.json を読み取れません");

        if (!System.Version.TryParse(m.Version, out var latest))
            throw new InvalidOperationException($"version.json のバージョン形式が不正です: {m.Version}");

        ValidateDownloadUrl(m.Url);

        return Normalize(latest) > Normalize(CurrentVersion) ? m : null;
    }

    /// <summary>インストーラーをダウンロードし、SHA-256 を検証する</summary>
    public static async Task<string> DownloadAndVerifyAsync(Manifest m, CancellationToken ct = default)
    {
        ValidateDownloadUrl(m.Url);

        var dir = Path.Combine(Path.GetTempPath(), "RestartKeeper-Update");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"RestartKeeper-Setup-{m.Version}.exe");

        using (var res = await Http.GetAsync(m.Url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            res.EnsureSuccessStatusCode();
            using var fs = File.Create(path);
            await res.Content.CopyToAsync(fs);
        }

        string actual;
        using (var fs = File.OpenRead(path))
        using (var sha = SHA256.Create())
            actual = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");

        if (!actual.Equals((m.Sha256 ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(path);
            throw new InvalidOperationException("ダウンロードしたインストーラーのハッシュ値が一致しません。更新を中止しました。");
        }
        return path;
    }

    /// <summary>インストーラーを起動する。呼び出し側は直後にアプリを終了すること</summary>
    public static void LaunchInstaller(string setupPath)
    {
        var log = Path.Combine(Logger.Folder, $"update_{DateTime.Now:yyyyMMdd_HHmmss}.log");
        Directory.CreateDirectory(Logger.Folder);
        Process.Start(new ProcessStartInfo(setupPath)
        {
            // 完了後はインストーラーが /tray 付きでアプリを再起動する（.iss の [Run] 参照）
            Arguments = $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /LOG=\"{log}\"",
            UseShellExecute = true,
        });
    }

    /// <summary>ダウンロード先は version.json と同じホストの https に限定する</summary>
    private static void ValidateDownloadUrl(string url)
    {
        var manifestHost = new Uri(ManifestUrl).Host;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps ||
            !u.Host.Equals(manifestHost, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"ダウンロードURLが不正です: {url}");
    }

    private static Version Normalize(Version v) =>
        new(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0));
}
