using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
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

    private static bool Transient(Exception error) => error switch
    {
        HttpRequestException request => request.StatusCode is null or HttpStatusCode.RequestTimeout or
            HttpStatusCode.TooManyRequests || (int)request.StatusCode >= 500,
        OperationCanceledException => true,
        _ => false
    };

    public static async Task<ReleaseInfo?> Latest()
    {
        for (int attempt = 0; ; attempt++)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
            request.Headers.UserAgent.ParseAdd($"MessageReader/{Current}");
            try
            {
                using var response = await Client.SendAsync(request, timeout.Token);
                response.EnsureSuccessStatusCode();
                return Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            }
            catch (Exception ex) when (attempt < 2 && Transient(ex))
            {
                await Task.Delay(TimeSpan.FromSeconds(1 << attempt));
            }
        }
    }

    internal async Task DownloadVerified(HttpClient client, Stream output, IProgress<string> progress, CancellationToken token)
    {
        const int retries = 4;
        var buffer = new byte[131072];
        var idle = TimeSpan.FromSeconds(35);
        int last = -1;
        for (int attempt = 0; output.Position < Size; attempt++)
        {
            long offset = output.Position;
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{Home}/releases/download/v{Version}/{FileName}");
            request.Headers.UserAgent.ParseAdd($"MessageReader/{Current}");
            if (offset != 0) request.Headers.Range = new RangeHeaderValue(offset, null);
            using var activity = CancellationTokenSource.CreateLinkedTokenSource(token);
            try
            {
                activity.CancelAfter(idle);
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, activity.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                if (response.StatusCode == HttpStatusCode.PartialContent)
                {
                    var range = response.Content.Headers.ContentRange;
                    if (range?.Unit != "bytes" || range.From != offset || range.To != Size - 1 || range.Length != Size)
                        throw new InvalidDataException("服务器返回的续传范围与安装包不一致。");
                }
                else if (response.StatusCode == HttpStatusCode.OK)
                {
                    // The origin or an intervening cache may ignore Range and return the whole file.
                    if (offset != 0) { output.SetLength(0); output.Position = 0; last = -1; }
                }
                else throw new InvalidDataException("服务器未返回安装包。");

                using var input = await response.Content.ReadAsStreamAsync(activity.Token).ConfigureAwait(false);
                while (output.Position < Size)
                {
                    activity.CancelAfter(idle);
                    int n;
                    try { n = await input.ReadAsync(buffer, activity.Token).ConfigureAwait(false); }
                    catch (IOException ex) { throw new HttpRequestException("下载连接中断。", ex); }
                    if (n == 0) throw new HttpRequestException("下载提前中断。");
                    if (output.Position + n > Size) throw new InvalidDataException("安装包大小异常。");
                    await output.WriteAsync(buffer.AsMemory(0, n), token).ConfigureAwait(false);
                    int percent = (int)(100 * output.Position / Size);
                    if (last != percent)
                    {
                        last = percent;
                        progress.Report($"正在下载 v{Version}   {percent}%");
                    }
                }
                long expected = Size - (response.StatusCode == HttpStatusCode.PartialContent ? offset : 0);
                if (response.Content.Headers.ContentLength is long length ? length != expected :
                    await input.ReadAsync(buffer.AsMemory(0, 1), activity.Token).ConfigureAwait(false) != 0)
                    throw new InvalidDataException("安装包长度异常。");
            }
            catch (Exception ex) when (attempt < retries && !token.IsCancellationRequested && Transient(ex))
            {
                progress.Report($"连接中断，正在重试 {attempt + 1}/{retries} · 已下载 {100 * output.Position / Size}%");
                await Task.Delay(TimeSpan.FromSeconds(1 << attempt), token).ConfigureAwait(false);
            }
        }
        token.ThrowIfCancellationRequested();
        progress.Report("正在校验安装包…");
        output.Position = 0;
        byte[] hash = await SHA256.HashDataAsync(output, token).ConfigureAwait(false);
        if (output.Length != Size || !Convert.ToHexString(hash).Equals(Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("安装包校验失败。");
    }

    public async Task DownloadAndStart(IProgress<string> progress, CancellationToken token)
    {
        string target = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        string dir = Directory.CreateTempSubdirectory("MessageReader-").FullName;
        string file = Path.Combine(dir, FileName);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(15));
            await using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 131072, true))
                await DownloadVerified(Client, output, progress, timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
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
