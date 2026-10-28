using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace RPBot.VtM;

/// <summary>
/// In-memory реестр активных choice-меню /v_create + их деактивация.
///
/// <para>Зачем: menu выбора (continue/new/rerender) отправляется как
/// ephemeral followup в гильдии. Такое сообщение нельзя удалить
/// (message.DeleteAsync → 10008 Unknown Message) — но МОЖНО изменить,
/// пока жив interaction token исходной интеракции (15 минут):
/// PATCH /webhooks/{appId}/{token}/messages/{msgId} с components: []
/// снимает кнопки (текст остаётся, нажимать больше не на что).</para>
///
/// <para>После истечения 15 минут изменить нельзя никак; при этом и клики
/// по кнопкам уже не обрабатываются (10062 Unknown interaction) — т.е.
/// ограничение не оставляет «живых» кнопок навсегда.</para>
///
/// <para>Реестр намеренно НЕ персистентный: interaction token мёртв после
/// рестарта процесса, поэтому хранить записи на диске бессмысленно.</para>
/// </summary>
internal static class VampireCreateChoiceMenuLedger
{
    private sealed record Entry(
        ulong AppId,
        string Token,
        ulong MsgId,
        ulong UserId,
        ulong GuildId);

    private static readonly ConcurrentDictionary<ulong, Entry> _menus = new();

    /// <summary>
    /// Зарегистрировать отправленное choice-меню. Деактивация позже
    /// возможна только через этот токен — он фиксируется при отправке.
    /// </summary>
    public static void Register(ulong appId, string token, ulong msgId, ulong userId, ulong guildId)
    {
        if (appId == 0 || string.IsNullOrEmpty(token) || msgId == 0) return;
        _menus[msgId] = new Entry(appId, token, msgId, userId, guildId);
    }

    /// <summary>
    /// Попытаться снять кнопки с меню этой интеракции (по msgId сообщения с кнопками).
    /// Best-effort: любые REST-ошибки (протухший токен, 404) проглатываются.
    /// </summary>
    public static Task<bool> TryDeactivateByMsgIdAsync(ulong msgId)
    {
        if (!_menus.TryRemove(msgId, out var entry))
            return Task.FromResult(false);
        return DeactivateCoreAsync(entry, deactivateMsgId: msgId);
    }

    /// <summary>
    /// Попытаться снять кнопки с ЛЮБОГО активного меню игрока
    /// (например, перед отправкой ему нового меню через /v_create).
    /// </summary>
    public static Task<bool> TryDeactivateForUserAsync(ulong userId)
    {
        var entry = _menus.Values.FirstOrDefault(e => e.UserId == userId);
        if (entry == null) return Task.FromResult(false);
        _menus.TryRemove(entry.MsgId, out _);
        return DeactivateCoreAsync(entry, deactivateMsgId: entry.MsgId);
    }

    private static async Task<bool> DeactivateCoreAsync(Entry entry, ulong deactivateMsgId)
    {
        try
        {
            return await InteractionFollowupDeactivator.DeactivateAsync(
                entry.AppId, entry.Token, deactivateMsgId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Токен протух (>15 мин) или сообщение уже недоступно — это
            // штатный сценарий: кнопки и так мертвы, просто текст остаётся.
            BotLogger.Info(LogCategory.VtM,
                $"[VCreateChoice] деактивация меню msg={deactivateMsgId} user={entry.UserId} " +
                $"не удалась (штатно при протухшем токене): {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }
}

/// <summary>
/// Снятие кнопок с followup-сообщения интеракции через
/// PATCH /webhooks/{appId}/{token}/messages/{msgId} (components: []).
/// По ограничению Discord это работает только пока жив interaction token
/// (15 минут с момента интеракции, создавшей сообщение).
/// </summary>
internal static class InteractionFollowupDeactivator
{
    private const string ApiBase = "https://discord.com/api/v10";

    private static readonly Lazy<HttpClient> _http = new(() => new HttpClient
    {
        // Смотри комментарий в InteractionFollowupDeleter: Discord-запросы
        // сразу после интеракции могут «прогреваться» — 30 c с запасом.
        Timeout = TimeSpan.FromSeconds(30)
    });

    /// <summary>
    /// Снять кнопки (components: []) с followup-сообщения. Текст и embed
    /// остаются как есть.
    /// </summary>
    /// <returns>True при 2xx/404 (уже удалено/недоступно — тоже успех,
    /// кнопки всё равно не нажимаются).</returns>
    public static async Task<bool> DeactivateAsync(
        ulong applicationId,
        string interactionToken,
        ulong messageId,
        CancellationToken ct = default)
    {
        if (applicationId == 0 || string.IsNullOrEmpty(interactionToken) || messageId == 0)
            return false;

        var url = $"{ApiBase}/webhooks/{applicationId}/{interactionToken}/messages/{messageId}";
        using var content = new StringContent("{\"components\": []}", System.Text.Encoding.UTF8, "application/json");
        using var req = new HttpRequestMessage(new HttpMethod("PATCH"), url) { Content = content };
        using var resp = await _http.Value.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.IsSuccessStatusCode || (int)resp.StatusCode == 404 || (int)resp.StatusCode == 401)
            return true;
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        throw new HttpRequestException(
            $"Discord PATCH followup failed: {(int)resp.StatusCode} {resp.ReasonPhrase}; body={body}");
    }
}