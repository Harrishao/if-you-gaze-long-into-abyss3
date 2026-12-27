using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using IfYouGazeLongIntoAbyss3.Loot.Core;

namespace IfYouGazeLongIntoAbyss3.WebApi.Core;

public static class HttpWireCodec
{
    public const int MaxHeaderBytes = 64 * 1024;
    public const int MaxBodyBytes = 4 * 1024 * 1024;

    public static ApiRequest? TryParseRequest(Stream stream, out string? error)
    {
        error = null;
        if (stream == null)
        {
            error = "Stream is null.";
            return null;
        }

        byte[]? headerBytes = ReadHeadersBytes(stream, out byte[] leftover, out error);
        if (headerBytes == null)
        {
            return null;
        }

        if (headerBytes.Length == 0)
        {
            return null;
        }

        string headerText = Encoding.ASCII.GetString(headerBytes);
        string[] lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
        if (lines.Length == 0 || string.IsNullOrWhiteSpace(lines[0]))
        {
            error = "Empty HTTP request line.";
            return null;
        }

        string[] requestLineParts = lines[0].Split(' ');
        if (requestLineParts.Length < 2)
        {
            error = "Malformed HTTP request line.";
            return null;
        }

        string method = requestLineParts[0].Trim().ToUpperInvariant();
        string rawTarget = requestLineParts[1].Trim();
        ParseTarget(rawTarget, out string path, out Dictionary<string, string> query);

        int contentLength = 0;
        string? origin = null;
        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i];
            if (string.IsNullOrEmpty(line))
            {
                continue;
            }

            int colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            string name = line.Substring(0, colon).Trim();
            string value = line.Substring(colon + 1).Trim();
            if (string.Equals(name, "Origin", StringComparison.OrdinalIgnoreCase))
                origin = origin == null ? value : "multiple";
            if (string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(value, out contentLength) || contentLength < 0 || contentLength > MaxBodyBytes)
                {
                    error = $"Invalid Content-Length: {value}";
                    return null;
                }
            }
        }

        string body = string.Empty;
        if (contentLength > 0)
        {
            var bodyBytes = new byte[contentLength];
            int copied = Math.Min(leftover.Length, contentLength);
            if (copied > 0)
            {
                Buffer.BlockCopy(leftover, 0, bodyBytes, 0, copied);
            }

            int offset = copied;
            while (offset < contentLength)
            {
                int read = stream.Read(bodyBytes, offset, contentLength - offset);
                if (read <= 0)
                {
                    error = "Unexpected EOF while reading HTTP request body.";
                    return null;
                }

                offset += read;
            }

            body = LootJsonOptions.Utf8NoBom.GetString(bodyBytes);
        }

        return new ApiRequest(method, path, query, body, origin);
    }

    public static byte[] FormatResponse(ApiResponse response)
    {
        int status = response?.StatusCode ?? 500;
        string reason = GetReasonPhrase(status);
        string bodyText = status == 204 ? string.Empty : (response?.BodyJson ?? string.Empty);
        byte[] bodyBytes = LootJsonOptions.Utf8NoBom.GetBytes(bodyText);

        var sb = new StringBuilder(256);
        sb.Append("HTTP/1.1 ").Append(status).Append(' ').Append(reason).Append("\r\n");
        if (status != 204)
        {
            sb.Append("Content-Type: application/json; charset=utf-8\r\n");
        }

        sb.Append("Content-Length: ").Append(bodyBytes.Length).Append("\r\n");
        sb.Append("Access-Control-Allow-Origin: *\r\n");
        sb.Append("Access-Control-Allow-Methods: GET, POST, PUT, PATCH, DELETE, OPTIONS\r\n");
        sb.Append("Access-Control-Allow-Headers: Content-Type\r\n");
        sb.Append("Cache-Control: no-store\r\n");
        sb.Append("Connection: close\r\n");
        sb.Append("\r\n");

        byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
        if (bodyBytes.Length == 0)
        {
            return headerBytes;
        }

        var result = new byte[headerBytes.Length + bodyBytes.Length];
        Buffer.BlockCopy(headerBytes, 0, result, 0, headerBytes.Length);
        Buffer.BlockCopy(bodyBytes, 0, result, headerBytes.Length, bodyBytes.Length);
        return result;
    }

    public static void ParseTarget(string rawTarget, out string path, out Dictionary<string, string> query)
    {
        query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(rawTarget))
        {
            path = "/";
            return;
        }

        string rawPath = rawTarget;
        int qIdx = rawTarget.IndexOf('?');
        if (qIdx >= 0)
        {
            rawPath = rawTarget.Substring(0, qIdx);
            string queryPart = rawTarget.Substring(qIdx + 1);
            if (!string.IsNullOrEmpty(queryPart))
            {
                string[] pairs = queryPart.Split('&', StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < pairs.Length; i++)
                {
                    int eq = pairs[i].IndexOf('=');
                    string k = eq >= 0 ? pairs[i].Substring(0, eq) : pairs[i];
                    string v = eq >= 0 ? pairs[i].Substring(eq + 1) : string.Empty;
                    query[DecodeComponent(k)] = DecodeComponent(v);
                }
            }
        }

        path = DecodePath(rawPath);
    }

    private static string DecodePath(string rawPath)
    {
        try
        {
            string decoded = Uri.UnescapeDataString(rawPath);
            return string.IsNullOrEmpty(decoded) ? "/" : decoded;
        }
        catch
        {
            return string.IsNullOrEmpty(rawPath) ? "/" : rawPath;
        }
    }

    private static string DecodeComponent(string raw)
    {
        try
        {
            return Uri.UnescapeDataString(raw.Replace('+', ' '));
        }
        catch
        {
            return raw;
        }
    }

    private static byte[]? ReadHeadersBytes(Stream stream, out byte[] leftover, out string? error)
    {
        leftover = Array.Empty<byte>();
        error = null;
        var ms = new MemoryStream();
        var chunk = new byte[1024];

        while (true)
        {
            int read = stream.Read(chunk, 0, chunk.Length);
            if (read <= 0)
            {
                if (ms.Length == 0)
                {
                    return Array.Empty<byte>();
                }

                error = "Incomplete HTTP request headers.";
                return null;
            }

            ms.Write(chunk, 0, read);
            if (ms.Length > MaxHeaderBytes)
            {
                error = "HTTP request headers exceed maximum size.";
                return null;
            }

            byte[] buffer = ms.GetBuffer();
            int len = (int)ms.Length;
            int headerEnd = FindHeaderTerminator(buffer, len);
            if (headerEnd >= 0)
            {
                var headers = new byte[headerEnd];
                Buffer.BlockCopy(buffer, 0, headers, 0, headerEnd);

                int bodyStart = headerEnd + 4;
                int leftoverLen = len - bodyStart;
                if (leftoverLen > 0)
                {
                    leftover = new byte[leftoverLen];
                    Buffer.BlockCopy(buffer, bodyStart, leftover, 0, leftoverLen);
                }

                return headers;
            }
        }
    }

    private static int FindHeaderTerminator(byte[] buffer, int length)
    {
        for (int i = 0; i <= length - 4; i++)
        {
            if (buffer[i] == '\r' &&
                buffer[i + 1] == '\n' &&
                buffer[i + 2] == '\r' &&
                buffer[i + 3] == '\n')
            {
                return i;
            }
        }

        return -1;
    }

    private static string GetReasonPhrase(int statusCode) => statusCode switch
    {
        200 => "OK",
        201 => "Created",
        204 => "No Content",
        400 => "Bad Request",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        409 => "Conflict",
        500 => "Internal Server Error",
        503 => "Service Unavailable",
        504 => "Gateway Timeout",
        _ => "OK"
    };
}
