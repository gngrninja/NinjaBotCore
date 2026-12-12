using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#if NINJABOT_HELPERS
namespace NinjaBotHelpers.WarcraftLogs.Auth;
#else
namespace NinjaBot.WarcraftLogs;
#endif

internal static class WclResponseBody
{
    private const int MaxResponseBytes = 4 * 1024 * 1024;
        internal static async Task<string> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            using var raw = await response.Content.ReadAsStreamAsync(cancellationToken);
            Stream decoded = raw;
            var wrappers = new List<Stream>();
            try
            {
                // Handler automatic decompression removes its encoding header. Decode remaining
                // encodings before counting bytes, so compressed/chunked payloads cannot evade the cap.
                foreach (var encoding in response.Content.Headers.ContentEncoding.Reverse())
                {
                    decoded = encoding.ToLowerInvariant() switch
                    {
                        "gzip" => new GZipStream(decoded, CompressionMode.Decompress, leaveOpen: true),
                        "deflate" => new ZLibStream(decoded, CompressionMode.Decompress, leaveOpen: true),
                        "br" => new BrotliStream(decoded, CompressionMode.Decompress, leaveOpen: true),
                        "identity" => decoded,
                        _ => throw new InvalidOperationException("Unsupported WCL response encoding.")
                    };
                    if (!encoding.Equals("identity", StringComparison.OrdinalIgnoreCase)) wrappers.Add(decoded);
                }
                using var body = new MemoryStream();
                var buffer = new byte[8192];
                while (true)
                {
                    var remaining = MaxResponseBytes + 1 - (int)body.Length;
                    var read = await decoded.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining)), cancellationToken);
                    if (read == 0) break;
                    if (body.Length + read > MaxResponseBytes)
                        throw new InvalidOperationException("WCL response exceeds the 4 MiB limit.");
                    body.Write(buffer, 0, read);
                }
                cancellationToken.ThrowIfCancellationRequested();
                return Encoding.UTF8.GetString(body.GetBuffer(), 0, (int)body.Length);
            }
            finally
            {
                for (var i = wrappers.Count - 1; i >= 0; i--) wrappers[i].Dispose();
            }
        }

#nullable enable
    /// <summary>The longest refusal text worth a log line.</summary>
    internal const int MaxRefusalReason = 200;

    /// <summary>
    /// What a site said when it refused a request: the "error" or "message" text of a JSON body, on
    /// one line and cut short, or null when there is none to read. A status alone doesn't say what is
    /// wrong with a key. Warcraft Logs' Forever site answers 401 to a key that hasn't been opted in to
    /// its new rate limits and says so only in the body, which went unseen for two weeks.
    /// Never throws: the caller reports the status either way, as it did before it asked for this.
    /// </summary>
    internal static async Task<string?> RefusalReasonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return RefusalReason(await ReadAsync(response, cancellationToken));
        }
        catch (Exception)
        {
            // A body that can't be read, or isn't read in time, says nothing.
            return null;
        }
    }

    internal static string? RefusalReason(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        Newtonsoft.Json.Linq.JToken json;
        try { json = Newtonsoft.Json.Linq.JToken.Parse(body); }
        catch (Newtonsoft.Json.JsonException) { return null; }
        if (json is not Newtonsoft.Json.Linq.JObject refusal) return null;

        foreach (var field in new[] { "error", "message" })
        {
            if (refusal[field] is not { Type: Newtonsoft.Json.Linq.JTokenType.String } value) continue;
            var text = new StringBuilder();
            foreach (var c in value.ToString())
            {
                // One line, whatever the site sent.
                var printable = char.IsControl(c) || char.IsWhiteSpace(c) ? ' ' : c;
                if (printable == ' ' && (text.Length == 0 || text[^1] == ' ')) continue;
                text.Append(printable);
            }
            var reason = text.ToString().TrimEnd();
            if (reason.Length == 0) continue;
            return reason.Length <= MaxRefusalReason ? reason : reason[..MaxRefusalReason] + "…";
        }
        return null;
    }

    /// <summary>"X failed with HTTP 401: why", or without the why when the site gave none.</summary>
    internal static string RefusalMessage(string what, int status, string? reason)
        => reason == null ? $"{what} failed with HTTP {status}." : $"{what} failed with HTTP {status}: {reason}";
#nullable restore
}
