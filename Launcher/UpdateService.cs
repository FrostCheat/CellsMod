using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CellToSingularityLauncher;

internal sealed class UpdateManifest
{
    [JsonPropertyName("launcher_version")] public string LauncherVersion { get; set; } = "1.0.0";
    [JsonPropertyName("minimum_launcher_version")] public string MinimumLauncherVersion { get; set; } = "1.0.0";
    [JsonPropertyName("game_min_version")] public string GameMinVersion { get; set; } = "52.46";
    [JsonPropertyName("game_max_version")] public string GameMaxVersion { get; set; } = "52.46";
    [JsonPropertyName("update_type")] public string UpdateType { get; set; } = "optional";
    [JsonPropertyName("download_url")] public string DownloadUrl { get; set; } = "";
    [JsonPropertyName("release_notes")] public string ReleaseNotes { get; set; } = "";
    [JsonPropertyName("release_name")] public string ReleaseName { get; set; } = "CellsMod";
}

internal static class UpdateService
{
    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    public static async Task<UpdateManifest> GetManifestAsync(CancellationToken token = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, UpdateSettings.ManifestUrl);
        request.Headers.UserAgent.ParseAdd("CellsModLauncher/1.0");
        request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
        using HttpResponseMessage response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using Stream stream = await response.Content.ReadAsStreamAsync(token);
        var manifest = await JsonSerializer.DeserializeAsync<UpdateManifest>(stream, cancellationToken: token)
            ?? throw new InvalidDataException("GitHub devolvió un version.json vacío o inválido.");

        if (!VersionNumber.TryParse(manifest.LauncherVersion, out _) ||
            !VersionNumber.TryParse(manifest.MinimumLauncherVersion, out _) ||
            !VersionNumber.TryParse(manifest.GameMinVersion, out _) ||
            !VersionNumber.TryParse(manifest.GameMaxVersion, out _))
            throw new InvalidDataException("version.json contiene una versión con formato incorrecto.");

        if (manifest.UpdateType is not ("optional" or "required"))
            throw new InvalidDataException("update_type debe ser 'optional' o 'required'.");

        if (string.IsNullOrWhiteSpace(manifest.DownloadUrl) ||
            !Uri.TryCreate(manifest.DownloadUrl, UriKind.Absolute, out Uri? uri) ||
            uri is null || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("download_url debe ser una URL HTTPS válida.");

        return manifest;
    }

    public static bool IsNewer(string remote, string local) =>
        VersionNumber.Compare(remote, local) > 0;

    public static bool IsAtLeast(string current, string minimum) =>
        VersionNumber.Compare(current, minimum) >= 0;

    public static bool IsGameCompatible(string installed, UpdateManifest manifest) =>
        VersionNumber.Compare(installed, manifest.GameMinVersion) >= 0 &&
        VersionNumber.Compare(installed, manifest.GameMaxVersion) <= 0;

    public static async Task DownloadAndInstallAsync(UpdateManifest manifest, CancellationToken token = default)
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "CellsModUpdate_" + Guid.NewGuid().ToString("N"));
        string zipPath = Path.Combine(tempRoot, "update.zip");
        string extractPath = Path.Combine(tempRoot, "staged");
        Directory.CreateDirectory(extractPath);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, manifest.DownloadUrl);
            request.Headers.UserAgent.ParseAdd("CellsModLauncher/1.0");
            using HttpResponseMessage response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            await using (var source = await response.Content.ReadAsStreamAsync(token))
            await using (var destination = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await source.CopyToAsync(destination, token);

            ZipFile.ExtractToDirectory(zipPath, extractPath, overwriteFiles: true);
            string payload = FindPayloadDirectory(extractPath);

            string[] required = { "CellsMod.exe", "NativeBootstrap.dll", "CellToSingularityMod.dll" };
            foreach (string file in required)
                if (!File.Exists(Path.Combine(payload, file)))
                    throw new InvalidDataException("El ZIP de actualización no contiene " + file + ".");

            string installDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            int currentPid = Environment.ProcessId;
            string script = Path.Combine(tempRoot, "apply-update.ps1");
            string escapedPayload = payload.Replace("'", "''");
            string escapedInstall = installDir.Replace("'", "''");
            string escapedExe = Path.Combine(installDir, "CellsMod.exe").Replace("'", "''");
            string scriptText = $@"
$ErrorActionPreference = 'Stop'
$pidToWait = {currentPid}
while (Get-Process -Id $pidToWait -ErrorAction SilentlyContinue) {{ Start-Sleep -Milliseconds 500 }}
$source = '{escapedPayload}'
$target = '{escapedInstall}'
Copy-Item -Path (Join-Path $source '*') -Destination $target -Recurse -Force
Start-Process -FilePath '{escapedExe}' -WorkingDirectory $target
";
            await File.WriteAllTextAsync(script, scriptText, token);

            Process? updater = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });

            if (updater is null)
                throw new InvalidOperationException("No se pudo iniciar el instalador de la actualización.");
        }
        catch
        {
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            throw;
        }
    }

    private static string FindPayloadDirectory(string extractPath)
    {
        if (HasPayload(extractPath)) return extractPath;
        foreach (string directory in Directory.GetDirectories(extractPath, "*", SearchOption.AllDirectories))
            if (HasPayload(directory)) return directory;
        throw new InvalidDataException("No se encontró la carpeta de CellsMod dentro del ZIP.");
    }

    private static bool HasPayload(string directory) =>
        File.Exists(Path.Combine(directory, "CellsMod.exe")) &&
        File.Exists(Path.Combine(directory, "NativeBootstrap.dll")) &&
        File.Exists(Path.Combine(directory, "CellToSingularityMod.dll"));
}

internal static class VersionNumber
{
    public static bool TryParse(string? value, out Version version)
    {
        version = new Version(0, 0);
        if (string.IsNullOrWhiteSpace(value)) return false;
        Match match = Regex.Match(value.Trim(), @"^\s*(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?\s*$");
        if (!match.Success) return false;
        int major = int.Parse(match.Groups[1].Value);
        int minor = int.Parse(match.Groups[2].Value);
        int build = match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 0;
        int revision = match.Groups[4].Success ? int.Parse(match.Groups[4].Value) : 0;
        version = new Version(major, minor, build, revision);
        return true;
    }

    public static int Compare(string left, string right)
    {
        if (!TryParse(left, out Version a) || !TryParse(right, out Version b))
            throw new FormatException("Formato de versión no válido.");
        return a.CompareTo(b);
    }
}
