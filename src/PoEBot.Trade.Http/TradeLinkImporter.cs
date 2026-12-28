using System.Buffers;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Trade.Http;

public sealed class TradeLinkImporter : ITradeLinkImporter
{
    private readonly TradeHttpOptions _options;

    public TradeLinkImporter(TradeHttpOptions options)
    {
        _options = options;
    }

    public TradeLinkImportResult Import(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return TradeLinkImportResult.Failure(TradeLinkImportError.EmptyUrl);
        }

        var trimmed = url.Trim();
        if (trimmed.Length > _options.MaxEncodedStateLength * 2)
        {
            return TradeLinkImportResult.Failure(TradeLinkImportError.QueryTooLarge);
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !uri.IsDefaultPort)
        {
            return TradeLinkImportResult.Failure(TradeLinkImportError.InvalidUrl);
        }

        var source = FindSource(uri);
        if (source is null)
        {
            return TradeLinkImportResult.Failure(TradeLinkImportError.UnsupportedSite);
        }

        var path = ParsePath(uri, source.Value.Endpoint);
        if (path is null)
        {
            return TradeLinkImportResult.Failure(TradeLinkImportError.InvalidPath);
        }

        var (league, state) = path.Value;
        if (state.Length > _options.MaxEncodedStateLength)
        {
            return TradeLinkImportResult.Failure(TradeLinkImportError.QueryTooLarge);
        }

        var decodedState = DecodeStateQuery(state);
        if (!decodedState.IsSuccess)
        {
            return TradeLinkImportResult.Failure(decodedState.Error!.Value);
        }

        var queryJson = decodedState.QueryJson!;
        var queryParameter = ReadQueryParameter(uri, "q");
        if (queryParameter is not null)
        {
            if (queryParameter.Length > _options.MaxQueryBytes)
            {
                return TradeLinkImportResult.Failure(TradeLinkImportError.QueryTooLarge);
            }

            var fromQuery = NormalizeQuery(queryParameter, truncatedJsonError: TradeLinkImportError.QueryTooLarge);
            if (!fromQuery.IsSuccess)
            {
                return TradeLinkImportResult.Failure(fromQuery.Error!.Value);
            }

            if (!string.Equals(queryJson, fromQuery.QueryJson, StringComparison.Ordinal))
            {
                return TradeLinkImportResult.Failure(TradeLinkImportError.ConflictingQueries);
            }
        }

        return TradeLinkImportResult.Success(
            new ImportedTradeLink(
                new SourceId(source.Value.SourceId),
                league,
                queryJson,
                IsInstantBuyoutOnly: true));
    }

    private (string SourceId, TradeSourceEndpoint Endpoint)? FindSource(Uri uri)
    {
        foreach (var pair in _options.Sources)
        {
            if (pair.Value.Hosts.Any(host =>
                    string.Equals(host, uri.Host, StringComparison.OrdinalIgnoreCase)))
            {
                return (pair.Key, pair.Value);
            }
        }

        return null;
    }

    private static (LeagueId League, string State)? ParsePath(Uri uri, TradeSourceEndpoint endpoint)
    {
        var trimmedPath = uri.AbsolutePath.Trim('/');
        if (trimmedPath.Length == 0)
        {
            return null;
        }

        var rawSegments = trimmedPath.Split('/');
        if (rawSegments.Any(string.IsNullOrEmpty))
        {
            return null;
        }

        var decodedPrefix = endpoint.PathPrefix.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (rawSegments.Length < decodedPrefix.Length + 4)
        {
            return null;
        }

        for (var i = 0; i < decodedPrefix.Length; i++)
        {
            if (!string.Equals(rawSegments[i], decodedPrefix[i], StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        var rest = rawSegments[decodedPrefix.Length..];
        if (rest.Length is not (4 or 5) ||
            !string.Equals(rest[0], "search", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(rest[1], "poe2", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (rest.Length == 5 && !string.Equals(rest[4], "live", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string league;
        try
        {
            league = Uri.UnescapeDataString(rest[2]).Trim();
        }
        catch (UriFormatException)
        {
            return null;
        }

        if (league.Length is 0 or > 200 || league.Contains('/') || league.Contains('\\'))
        {
            return null;
        }

        var state = rest[3];
        if (state.Length < 16 || !state.All(IsBase64UrlCharacter))
        {
            return null;
        }

        return (new LeagueId(league), state);
    }

    private (bool IsSuccess, string? QueryJson, TradeLinkImportError? Error) DecodeStateQuery(string state)
    {
        byte[] compressed;
        try
        {
            var normalized = state.Replace('-', '+').Replace('_', '/');
            normalized += new string('=', (4 - normalized.Length % 4) % 4);
            compressed = Convert.FromBase64String(normalized);
        }
        catch (FormatException)
        {
            return (false, null, TradeLinkImportError.MalformedSearchState);
        }

        string json;
        try
        {
            using var input = new MemoryStream(compressed, writable: false);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[8192];
            int read;
            while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (output.Length + read > _options.MaxQueryBytes)
                {
                    return (false, null, TradeLinkImportError.QueryTooLarge);
                }

                output.Write(buffer, 0, read);
            }

            json = Encoding.UTF8.GetString(output.GetBuffer(), 0, checked((int)output.Length));
        }
        catch (InvalidDataException)
        {
            return (false, null, TradeLinkImportError.MalformedSearchState);
        }
        catch (IOException)
        {
            return (false, null, TradeLinkImportError.MalformedSearchState);
        }

        return NormalizeQuery(json, truncatedJsonError: TradeLinkImportError.MalformedSearchState);
    }

    private (bool IsSuccess, string? QueryJson, TradeLinkImportError? Error) NormalizeQuery(
        string json,
        TradeLinkImportError truncatedJsonError)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(
                json,
                new JsonDocumentOptions
                {
                    MaxDepth = Math.Max(1, _options.MaxJsonDepth),
                });
        }
        catch (JsonException)
        {
            return (false, null, truncatedJsonError);
        }

        using (document)
        {
            var query = document.RootElement;
            if (query.ValueKind != JsonValueKind.Object)
            {
                return (false, null, TradeLinkImportError.InvalidQuery);
            }

            if (!query.TryGetProperty("status", out _) &&
                query.TryGetProperty("query", out var wrapped))
            {
                if (wrapped.ValueKind != JsonValueKind.Object)
                {
                    return (false, null, TradeLinkImportError.InvalidQuery);
                }

                query = wrapped;
            }

            if (!query.TryGetProperty("status", out var status) ||
                status.ValueKind != JsonValueKind.Object ||
                !status.TryGetProperty("option", out var option) ||
                option.ValueKind != JsonValueKind.String)
            {
                return (false, null, TradeLinkImportError.InvalidQuery);
            }

            if (!string.Equals(option.GetString(), "securable", StringComparison.Ordinal))
            {
                return (false, null, TradeLinkImportError.InstantBuyoutOnlyRequired);
            }

            return (true, Canonicalize(query), null);
        }
    }

    private static string Canonicalize(JsonElement element)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteCanonical(writer, element);
            writer.Flush();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonical(writer, item);
                }

                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static string? ReadQueryParameter(Uri uri, string name)
    {
        if (string.IsNullOrEmpty(uri.Query))
        {
            return null;
        }

        foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = part.IndexOf('=');
            var rawName = separator < 0 ? part : part[..separator];
            var rawValue = separator < 0 ? string.Empty : part[(separator + 1)..];
            string key;
            string value;
            try
            {
                key = Uri.UnescapeDataString(rawName.Replace('+', ' '));
                value = Uri.UnescapeDataString(rawValue.Replace('+', ' '));
            }
            catch (UriFormatException)
            {
                continue;
            }

            if (string.Equals(key, name, StringComparison.Ordinal))
            {
                return value;
            }
        }

        return null;
    }

    private static bool IsBase64UrlCharacter(char value) =>
        (value >= 'A' && value <= 'Z') ||
        (value >= 'a' && value <= 'z') ||
        (value >= '0' && value <= '9') ||
        value is '-' or '_';
}
