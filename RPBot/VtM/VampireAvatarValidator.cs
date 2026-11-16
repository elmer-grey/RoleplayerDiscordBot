using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM;

/// <summary>
/// Валидатор аватарок персонажей VtM.
/// Принимает только Discord CDN attach'и или https-ссылки на whitelisted хосты,
/// с обязательной проверкой magic bytes (PNG / JPEG / WEBP) и лимитом по размеру.
/// </summary>
public static class VampireAvatarValidator
{
    public const int MaxBytes = 8 * 1024 * 1024; // 8 MB.

    // Discord CDN, imgur, pinterest, tenor — единственные разрешённые хосты.
    private static readonly string[] AllowedHosts =
    {
        "cdn.discordapp.com",
        "media.discordapp.net",
        "i.imgur.com",
        "imgur.com",
        "i.pinimg.com",
        "pinimg.com",
        "media.tenor.com",
        "tenor.com",
    };

    // Расширения, которые точно указывают на картинку. Если в URL нет одного из них — отказ.
    private static readonly HashSet<string> AllowedExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

    private static readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(8),
    };

    /// <summary>
    /// Главная точка входа. Возвращает результат валидации:
    /// либо Ok с валидным URL, либо Fail с причиной отказа.
    /// </summary>
    public static async Task<AvatarValidationResult> TryValidateAsync(SocketUserMessage message)
    {
        // 1. Приоритет — Discord attach. Discord уже положил ContentType и Width/Height.
        var attach = message.Attachments.FirstOrDefault(IsLikelyImageAttach);
        if (attach != null)
        {
            if (attach.Size > MaxBytes)
                return AvatarValidationResult.Fail($"Изображение слишком большое ({attach.Size / 1024} КБ). Лимит 8 МБ.");

            if (!Uri.TryCreate(attach.Url, UriKind.Absolute, out var attUri)
                || !IsAllowedScheme(attUri)
                || !IsAllowedHost(attUri.Host))
                return AvatarValidationResult.Fail("Discord-вложение указывает на запрещённый хост.");

            if (await ValidateMagicBytesAsync(attach.Url))
                return AvatarValidationResult.Ok(attach.Url);
            return AvatarValidationResult.Fail("Файл не выглядит допустимым изображением (ожидаются jpg/png/webp).");
        }

        // 2. Текст-ссылка.
        var raw = (message.Content ?? "").Trim();
        if (string.IsNullOrWhiteSpace(raw))
            return AvatarValidationResult.Fail("Пришлите картинку-вложение или ссылку (jpg/png/webp), либо `нет`.");

        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            || !IsAllowedScheme(uri)
            || !IsAllowedHost(uri.Host))
            return AvatarValidationResult.Fail("Ссылка должна вести на cdn.discordapp.com, media.discordapp.net, imgur, pinterest или tenor.");

        var ext = Path.GetExtension(uri.AbsolutePath);
        if (string.IsNullOrEmpty(ext) || !AllowedExtensions.Contains(ext))
            return AvatarValidationResult.Fail("URL должен оканчиваться на .jpg / .jpeg / .png / .webp.");

        // HEAD: проверим Content-Length заранее.
        try
        {
            using var headReq = new HttpRequestMessage(HttpMethod.Head, uri);
            using var headCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var headResp = await _http.SendAsync(headReq, headCts.Token);
            if (headResp.IsSuccessStatusCode)
            {
                var len = headResp.Content.Headers.ContentLength;
                if (len.HasValue && len.Value > MaxBytes)
                    return AvatarValidationResult.Fail($"Изображение слишком большое ({len.Value / 1024} КБ). Лимит 8 МБ.");
            }
        }
        catch
        {
            // HEAD может быть запрещён (imgur иногда редиректит) — не критично, проверим ниже через GET-range.
        }

        return await ValidateMagicBytesAsync(uri.AbsoluteUri)
            ? AvatarValidationResult.Ok(uri.AbsoluteUri)
            : AvatarValidationResult.Fail("Содержимое по ссылке не похоже на jpg/png/webp (magic bytes не совпали).");
    }

    public readonly struct AvatarValidationResult
    {
        public bool IsValid { get; }
        public string? Url { get; }
        public string? Error { get; }
        private AvatarValidationResult(bool ok, string? url, string? err)
        {
            IsValid = ok; Url = url; Error = err;
        }
        public static AvatarValidationResult Ok(string url) => new(true, url, null);
        public static AvatarValidationResult Fail(string err) => new(false, null, err);
    }

    private static bool IsLikelyImageAttach(IAttachment att)
    {
        if (att == null) return false;
        var ct = att.ContentType?.ToLowerInvariant() ?? "";
        if (ct.StartsWith("image/jpeg") || ct.StartsWith("image/png")
            || ct.StartsWith("image/webp") || ct.StartsWith("image/gif"))
            return true;
        // Discord кладёт Width/Height только для реальных картинок.
        return att.Width.HasValue && att.Width.Value > 0
            && att.Height.HasValue && att.Height.Value > 0;
    }

    private static bool IsAllowedScheme(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;

    private static bool IsAllowedHost(string host)
    {
        host = host.ToLowerInvariant();
        foreach (var allowed in AllowedHosts)
        {
            if (host == allowed) return true;
            // Разрешаем поддомены (например, s3.imgur.com / external-preview.redd.it — нет, не reddit)
            if (host.EndsWith("." + allowed, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Скачивает первые 16 байт через Range-запрос и сверяет magic bytes.
    /// </summary>
    private static async Task<bool> ValidateMagicBytesAsync(string url)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 15);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (!resp.IsSuccessStatusCode) return false;
            var len = resp.Content.Headers.ContentLength;
            if (len.HasValue && len.Value > MaxBytes) return false;

            await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
            var buf = new byte[16];
            var read = 0;
            while (read < buf.Length)
            {
                var n = await stream.ReadAsync(buf.AsMemory(read, buf.Length - read), cts.Token);
                if (n <= 0) break;
                read += n;
            }
            if (read < 8) return false;
            return LooksLikeImage(buf, read);
        }
        catch
        {
            return false;
        }
    }

    public static bool LooksLikeImage(byte[] b, int len)
    {
        if (len >= 8 &&
            b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 &&
            b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A)
            return true; // PNG

        if (len >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
            return true; // JPEG

        if (len >= 12 &&
            b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' &&
            b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P')
            return true; // WEBP

        return false;
    }
}
