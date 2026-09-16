using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace RPBot.VtM;

/// <summary>
/// Удаление ephemeral-followup сообщений через interaction token.
///
/// <para>В Discord.Net <c>SocketMessageComponent</c> не предоставляет
/// <c>DeleteFollowupMessageAsync</c> (есть только <c>DeleteOriginalResponseAsync</c>),
/// а <c>message.DeleteAsync()</c> для ephemeral-followup всегда возвращает
/// <c>10008 Unknown Message</c>, потому что Discord требует токен самого
/// interaction, а не bot-token.</para>
///
/// <para>Этот helper делает прямой <c>DELETE</c> на
/// <c>/webhooks/{appId}/{interactionToken}/messages/{messageId}</c>
/// через единый <see cref="HttpClient"/>, который уже сконфигурирован в
/// <see cref="Program"/> (DI-контейнер).</para>
/// </summary>
internal static class InteractionFollowupDeleter
{
    private const string ApiBase = "https://discord.com/api/v10";

    private static readonly Lazy<HttpClient> _http = new(() => new HttpClient
    {
        // Discord DELETE followup иногда зависает на 5–10 секунд (особенно
        // сразу после FollowupAsync — на стороне Discord состояние
        // взаимодействия ещё «прогревается»). 10 секунд не хватало — клиент
        // фейлил TaskCanceledException и ephemeral оставался висеть навсегда.
        // 30 секунд — с запасом, и это всё равно быстрее, чем пользователь
        // успеет заметить задержку.
        Timeout = TimeSpan.FromSeconds(30)
    });

    /// <summary>
    /// Удалить ephemeral-followup сообщение через interaction token.
    /// </summary>
    /// <param name="applicationId">ID приложения (бота).</param>
    /// <param name="interactionToken">Токен из <c>SocketMessageComponent.Token</c>.</param>
    /// <param name="messageId">ID followup-сообщения, которое нужно удалить.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>True, если Discord вернул 2xx/4xx (404 = уже удалено, не ошибка).</returns>
    public static async Task<bool> DeleteAsync(
        ulong applicationId,
        string interactionToken,
        ulong messageId,
        CancellationToken ct = default)
    {
        if (applicationId == 0 || string.IsNullOrEmpty(interactionToken) || messageId == 0)
            return false;

        var url = $"{ApiBase}/webhooks/{applicationId}/{interactionToken}/messages/{messageId}";
        using var req = new HttpRequestMessage(HttpMethod.Delete, url);
        using var resp = await _http.Value.SendAsync(req, ct).ConfigureAwait(false);
        // 204 — удалено; 404 — уже нет (тоже считаем успехом).
        if (resp.IsSuccessStatusCode || (int)resp.StatusCode == 404) return true;
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        throw new HttpRequestException(
            $"Discord DELETE followup failed: {(int)resp.StatusCode} {resp.ReasonPhrase}; body={body}");
    }
}
