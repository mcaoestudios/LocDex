using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LocDex;

internal static class SupervisedWeb
{
    const int MaximumOutput = 12000;
    const int MaximumPage = 1024 * 1024;
    static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    internal static int Run()
    {
        object result;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var input = new byte[32769];
            int count = Console.OpenStandardInput().ReadAtLeast(input, input.Length, false);
            if (count == input.Length) throw new InvalidDataException();
            using var request = JsonDocument.Parse(input.AsMemory(0, count));
            var root = request.RootElement;
            if (root.TryGetProperty("websitePolicy", out var policy) && policy.ValueKind != JsonValueKind.Null)
                throw new InvalidDataException();
            string operation = root.GetProperty("operation").GetString() ?? "";
            string value = root.GetProperty("value").GetString() ?? "";
            if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))
                throw new InvalidDataException();
            string output = Execute(operation, value, timeout.Token).GetAwaiter().GetResult();
            bool truncated = output.Length > MaximumOutput;
            result = new { status = "completed", output = truncated ? output[..11980] + "\n[Output truncated.]" : output,
                outputTruncated = truncated };
        }
        catch (Exception error)
        {
            string output = error is OperationCanceledException ? "LocDex web request timed out." :
                "LocDex could not read the public page or search results. Redirects and pages requiring interaction are unavailable.";
            result = new { status = "failed", output, outputTruncated = false };
        }
        JsonSerializer.Serialize(Console.OpenStandardOutput(), result);
        return 0;
    }

    static async Task<string> Execute(string operation, string value, CancellationToken ct)
    {
        using var handler = new SocketsHttpHandler {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            ConnectCallback = ConnectPublic,
        };
        using var http = new HttpClient(handler);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LocDex/0.25 (public web research)");

        if (operation == "webfetch" && value.Length <= 4096 &&
            Uri.TryCreate(value, UriKind.Absolute, out var uri) && ResearchView.Allowed(uri))
        {
            string page = await ReadPage(http, uri, ct);
            string text = TextFromHtml(page);
            if (text.Length == 0) throw new InvalidDataException();
            return uri.AbsoluteUri + "\n\n" + text;
        }
        if (operation != "websearch" || value.Length > 1000) throw new InvalidDataException();

        string query = Uri.EscapeDataString(value);
        var search = new Uri("https://html.duckduckgo.com/html/?q=" + query);
        try
        {
            var hits = SearchHits(await ReadPage(http, search, ct));
            if (hits.Length != 0) return hits;
        }
        catch (Exception error) when (error is IOException or HttpRequestException or RegexMatchTimeoutException)
        {
            // Continue with the same public encyclopedia provider used by the desktop research view.
        }

        var wiki = new Uri("https://en.wikipedia.org/w/api.php?action=query&list=search&srlimit=5&format=json&srsearch=" + query);
        using var results = JsonDocument.Parse(await ReadPage(http, wiki, ct));
        var entries = results.RootElement.GetProperty("query").GetProperty("search").EnumerateArray()
            .Select(hit => new {
                title = hit.GetProperty("title").GetString(),
                url = "https://en.wikipedia.org/?curid=" + hit.GetProperty("pageid").GetInt32(),
                snippet = TextFromHtml(hit.GetProperty("snippet").GetString() ?? ""),
            }).ToArray();
        if (entries.Length == 0) throw new InvalidDataException();
        return JsonSerializer.Serialize(entries);
    }

    static async Task<string> ReadPage(HttpClient http, Uri uri, CancellationToken ct)
    {
        using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var type = response.Content.Headers.ContentType?.MediaType;
        if (type is not ("text/html" or "text/plain" or "application/json" or "application/xhtml+xml"))
            throw new InvalidDataException();
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        var bytes = new byte[MaximumPage + 1];
        int length = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, ct);
        if (length > MaximumPage) throw new InvalidDataException();
        return Encoding.UTF8.GetString(bytes, 0, length);
    }

    static string SearchHits(string html)
    {
        var hits = new List<object>();
        var links = new HashSet<string>();
        const string pattern = """<a\b(?=[^>]*\bclass=["'][^"']*\bresult__a\b)(?=[^>]*\bhref=["']([^"']+))[^>]*>(.*?)</a>""";
        foreach (Match match in Regex.Matches(html, pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline, RegexTimeout))
        {
            string url = WebUtility.HtmlDecode(match.Groups[1].Value);
            if (url.StartsWith("//duckduckgo.com/l/?", StringComparison.Ordinal))
            {
                string? redirect = url.Split('?')[1].Split('&').FirstOrDefault(part => part.StartsWith("uddg=", StringComparison.Ordinal));
                url = redirect == null ? "" : WebUtility.UrlDecode(redirect[5..]);
            }
            if (!Uri.TryCreate(url, UriKind.Absolute, out var link) || !ResearchView.Allowed(link) || !links.Add(link.AbsoluteUri))
                continue;
            hits.Add(new { title = TextFromHtml(match.Groups[2].Value), url = link.AbsoluteUri });
            if (hits.Count == 5) break;
        }
        return hits.Count == 0 ? "" : JsonSerializer.Serialize(hits);
    }

    static string TextFromHtml(string html)
    {
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.Singleline;
        string body = Regex.Replace(html, @"<(script|style|noscript|template)\b[^>]*>.*?</\1\s*>|<!--.*?-->", " ", options, RegexTimeout);
        string plain = WebUtility.HtmlDecode(Regex.Replace(body, "<[^>]*>", " ", options, RegexTimeout));
        return Regex.Replace(plain, @"\s+", " ", RegexOptions.None, RegexTimeout).Trim();
    }

    static async ValueTask<Stream> ConnectPublic(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var endpoint = context.DnsEndPoint;
        if (endpoint.Port != 443) throw new InvalidDataException();
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, AddressFamily.InterNetwork, ct);
        if (addresses.Length == 0 || addresses.Any(ip => !IsPublic(ip))) throw new InvalidDataException();
        foreach (var address in addresses)
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, endpoint.Port), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException) { socket.Dispose(); }
            catch { socket.Dispose(); throw; }
        }
        throw new IOException("Public address could not be reached.");
    }

    static bool IsPublic(IPAddress ip)
    {
        var bytes = ip.GetAddressBytes();
        int a = bytes[0], b = bytes[1], c = bytes[2];
        return a is > 0 and < 224 && a is not (10 or 127) &&
            !(a == 100 && b is >= 64 and <= 127) && !(a == 169 && b == 254) &&
            !(a == 172 && b is >= 16 and <= 31) &&
            !(a == 192 && (b is 0 or 168 || b == 88 && c == 99)) &&
            !(a == 198 && (b is 18 or 19 || b == 51 && c == 100)) &&
            !(a == 203 && b == 0 && c == 113);
    }
}
