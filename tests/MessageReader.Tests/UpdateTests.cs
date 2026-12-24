using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using MessageReader.App;

internal static class UpdateTests
{
    private sealed class Server(Func<HttpRequestMessage, int, HttpResponseMessage> response) : HttpMessageHandler
    {
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(response(request, ++Requests));
        }
    }

    internal static async Task Run()
    {
        byte[] bytes = [1, 2, 3, 4, 5, 6, 7];
        var release = new ReleaseInfo(new Version(2, 0, 0), "MessageReader-2.0.0-Setup.exe", Convert.ToHexString(SHA256.HashData(bytes)), bytes.Length);
        static HttpResponseMessage Full(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
        static HttpResponseMessage Tail(byte[] data, long offset, long total)
        {
            var reply = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(data) };
            reply.Content.Headers.ContentRange = new ContentRangeHeaderValue(offset, offset + data.Length - 1, total);
            return reply;
        }

        async Task Interrupted(bool supportsRange)
        {
            var handler = new Server((request, count) =>
            {
                if (count == 1) return Full(bytes[..3]); // EOF before the declared release size
                if (count != 2 || request.Headers.Range?.Ranges.Single().From != 3) throw new Exception("Incorrect resume offset.");
                return supportsRange ? Tail(bytes[3..], 3, bytes.Length) : Full(bytes);
            });
            using var client = new HttpClient(handler);
            using var output = new MemoryStream();
            await release.DownloadVerified(client, output, new Progress<string>(), CancellationToken.None);
            if (handler.Requests != 2 || !output.ToArray().SequenceEqual(bytes)) throw new Exception("Incomplete or duplicated installer.");
        }

        async Task Reject(HttpResponseMessage response)
        {
            var handler = new Server((_, _) => response);
            using var client = new HttpClient(handler);
            using var output = new MemoryStream();
            try { await release.DownloadVerified(client, output, new Progress<string>(), CancellationToken.None); }
            catch (InvalidDataException) when (handler.Requests == 1) { return; }
            throw new Exception("Invalid installer or range was accepted.");
        }

        await Task.WhenAll(Interrupted(true), Interrupted(false));
        await Reject(Tail(bytes[1..], 1, bytes.Length));
        await Reject(Full([1, 2, 3, 4, 5, 6, 0]));
        await Reject(Full([.. bytes, 8]));
        using var cancellation = new CancellationTokenSource();
        var offline = new Server((_, _) =>
        {
            cancellation.Cancel();
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        });
        using var http = new HttpClient(offline);
        using var dest = new MemoryStream();
        try { await release.DownloadVerified(http, dest, new Progress<string>(), cancellation.Token); }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException && offline.Requests == 1) { return; }
        throw new Exception("Cancellation did not stop retry.");
    }
}
