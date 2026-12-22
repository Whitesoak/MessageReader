using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MessageReader.App;

internal sealed record ReleaseInfo(Version Version, string FileName, string Digest, long Size)
{
    private const string Repo = "Whitesoak/MessageReader";
    public const string Home = "https://github.com/" + Repo;
    public static readonly Version Current = new(typeof(ReleaseInfo).Assembly.GetName().Version!.ToString(3));
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(15) };

    internal static ReleaseInfo? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.GetProperty("prerelease").GetBoolean() || root.GetProperty("draft").GetBoolean()) return null;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!tag.StartsWith('v') || !Version.TryParse(tag[1..], out var version) ||
            version.Build < 0 || version.Revision >= 0 || tag != $"v{version}" || version <= Current) return null;
        string name = $"MessageReader-{version}-Setup.exe";
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != name || asset.GetProperty("state").GetString() != "uploaded") continue;
            long size = asset.GetProperty("size").GetInt64();
            var digest = asset.GetProperty("digest").GetString() ?? "";
            if (size is > 0 and < 536870912 && Regex.IsMatch(digest, @"\Asha256:[0-9a-fA-F]{64}\z"))
                return new(version, name, digest[7..], size);
        }
        return null;
    }

    public static async Task<ReleaseInfo?> Latest()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
        request.Headers.UserAgent.ParseAdd($"MessageReader/{Current}");
        using var response = await Client.SendAsync(request, timeout.Token);
        if (!response.IsSuccessStatusCode) return null;
        return Parse(await response.Content.ReadAsStringAsync(timeout.Token));
    }

    public async Task DownloadAndStart(IProgress<int> progress)
    {
        string target = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        string dir = Directory.CreateTempSubdirectory("MessageReader-").FullName;
        string file = Path.Combine(dir, FileName);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
            using var response = await Client.GetAsync($"{Home}/releases/download/v{Version}/{FileName}", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
            using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[131072];
                int n, last = -1;
                while ((n = await input.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    if (output.Position + n > Size) throw new InvalidDataException("安装包大小异常");
                    hash.AppendData(buffer, 0, n);
                    await output.WriteAsync(buffer.AsMemory(0, n), timeout.Token);
                    int percent = (int)(100 * output.Position / Size);
                    if (last != percent) progress.Report(last = percent);
                }
                if (output.Length != Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(Digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("安装包校验失败");
            }
            var start = new ProcessStartInfo(file) { UseShellExecute = false, WorkingDirectory = dir };
            start.ArgumentList.Add("--update");
            start.ArgumentList.Add(target);
            start.ArgumentList.Add(Environment.ProcessId.ToString());
            if (Process.Start(start) == null) throw new IOException("无法启动更新程序");
        }
        catch
        {
            File.Delete(file);
            Directory.Delete(dir);
            throw;
        }
    }
}
