using System;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot;

/// <summary>
/// Общие приватные хелперы для обработчиков VtM-команд.
/// Вынесены из <see cref="VampireCommands"/>, чтобы дочерние хендлеры
/// (Bind/Unbind/Diablerie/Morality/Experience) могли ими пользоваться
/// без копирования.
/// </summary>
internal static class VampireCommandHelpers
{
    /// <summary>
    /// Проверить, что вызывающий — рассказчик (Administrator или ManageRoles).
    /// </summary>
    public static async Task<bool> IsStorytellerAsync(SocketSlashCommand command)
    {
        if (command.User is not SocketGuildUser g) return false;
        if (g.GuildPermissions.Administrator) return true;
        return await Task.FromResult(g.GuildPermissions.ManageRoles);
    }

    /// <summary>
    /// Извлечь аргумент (часть после третьего «:») из CustomId формата
    /// <c>vtm_wiz:{action}:{guid}:{arg}</c>. Используется для кнопок
    /// с аргументом, обрабатываемых в общем case (например, DisciplineRename).
    /// </summary>
    public static string? ExtractCustomIdArg(string? customId)
    {
        if (string.IsNullOrEmpty(customId)) return null;
        var parts = customId.Split(new[] { ':' }, 4);
        return parts.Length >= 4 ? parts[3] : null;
    }

    public static string? GetString(SocketSlashCommand command, string key)
    {
        var opt = command.Data.Options.FirstOrDefault(o => o.Name == key);
        return opt?.Value as string;
    }

    /// <summary>
    /// Прочитать <see cref="ApplicationCommandOptionType.Integer"/> опцию.
    /// Возвращает <c>true</c>, если опция присутствует и значение — int.
    /// Используется для <c>/vampire_diablerie</c> <c>gen</c>/<c>hum</c>:
    /// раньше <see cref="GetString"/> возвращал <c>null</c> для int-опций,
    /// и пользователь видел ложное «<c>gen</c> должен быть целым числом 3..15».
    /// </summary>
    public static bool TryGetInt(SocketSlashCommand command, string key, out int value)
    {
        value = 0;
        var opt = command.Data.Options.FirstOrDefault(o => o.Name == key);
        if (opt is null) return false;
        switch (opt.Value)
        {
            case long l: value = (int)l; return true;
            case int i: value = i; return true;
            case short s: value = s; return true;
            case string str when int.TryParse(str, out var parsed):
                value = parsed;
                return true;
            default:
                return false;
        }
    }

    public static (ulong id, bool found)? GetUser(SocketSlashCommand command, string key)
    {
        var opt = command.Data.Options.FirstOrDefault(o => o.Name == key);
        if (opt?.Value is not IUser user) return null;
        return (user.Id, true);
    }

    /// <summary>
    /// Построить embed с результатом <see cref="VampireStorage.BindResult"/>.
    /// </summary>
    public static Embed BindResultToEmbed(VampireStorage.BindResult result, ulong requestedUserId)
    {
        var eb = new EmbedBuilder();
        switch (result.Kind)
        {
            case VampireStorage.BindResultKind.Ok:
                eb.Title = "✅ Привязка выполнена";
                eb.Description = $"«{result.Character?.CharacterName}» привязан к <@{requestedUserId}>.";
                eb.Color = Color.Green;
                break;
            case VampireStorage.BindResultKind.AlreadyBoundToSame:
                eb.Title = "ℹ️ Уже привязан";
                eb.Description = $"«{result.Character?.CharacterName}» уже привязан к этому игроку.";
                eb.Color = Color.LightGrey;
                break;
            case VampireStorage.BindResultKind.AlreadyBoundToOther:
                eb.Title = "⚠️ Другой игрок";
                eb.Description = $"«{result.Character?.CharacterName}» уже привязан к <@{result.CurrentPlayerId}>.\nСначала выполните `/vampire_unbind {result.Character?.CharacterName}`.";
                eb.Color = Color.Orange;
                break;
            case VampireStorage.BindResultKind.NotFound:
                eb.Title = "❌ Не найдено";
                eb.Description = result.Message;
                eb.Color = Color.Red;
                break;
            case VampireStorage.BindResultKind.InvalidUserId:
                eb.Title = "❌ Некорректный пользователь";
                eb.Description = result.Message;
                eb.Color = Color.Red;
                break;
        }
        return eb.Build();
    }

    /// <summary>
    /// Прочитать поколение жертвы из листа, если она привязана. Иначе null.
    /// </summary>
    public static async Task<int?> TryReadVictimGenerationAsync(ulong guildId, ulong victimUserId)
    {
        try
        {
            var storage = await VampireStorageCache.GetAsync(guildId);
            var character = storage.GetByPlayerId(victimUserId);
            return character?.Generation;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Найти гильду, в которой хранится персонаж с данным CharacterId.
    /// Это нужно для DM-кнопок: <c>component.GuildId</c> в DM равен null,
    /// и простой <c>await VampireStorageCache.GetAsync(component.GuildId.Value)</c>
    /// падает с NRE / сообщением «кнопки работают только на сервере».
    /// </summary>
    /// <remarks>
    /// Стратегия:
    /// <list type="number">
    ///   <item>Если <paramref name="component"/>.GuildId задан — взять его.</item>
    ///   <item>Иначе — спросить <see cref="VampireActiveRegistry"/>, в какой гильде
    ///         у игрока последний активный персонаж.</item>
    ///   <item>Иначе — перебрать все известные гильды через
    ///         <see cref="VampireStorageCache"/> и найти ту, где у игрока есть
    ///         персонаж с <paramref name="characterId"/>.</item>
    /// </list>
    /// Возвращает 0, если нигде не нашли.
    /// </remarks>
    public static async Task<ulong> ResolveGuildForCharacterAsync(
        SocketMessageComponent component,
        Guid characterId)
    {
        if (component.GuildId.HasValue)
            return component.GuildId.Value;
        return await ResolveGuildForCharacterAsync(component.User.Id, characterId);
    }

    /// <summary>
    /// Перегрузка для случая, когда нет <see cref="SocketMessageComponent"/> —
    /// например, модалка (<see cref="SocketModal"/>) открыта в DM, где GuildId == null.
    /// </summary>
    public static async Task<ulong> ResolveGuildForCharacterAsync(
        ulong userId,
        Guid characterId)
    {
        // 1) Активный реестр: обычно уже знает гильду.
        var lastGuild = VampireActiveRegistry.Instance.GetLastGuildForPlayer(userId);
        if (lastGuild != 0)
        {
            var s = await VampireStorageCache.GetAsync(lastGuild);
            if (s?.GetByCharacterId(characterId) != null)
                return lastGuild;
        }

        // 2) Перебор гильд из storage-кэша. VampireStorageCache сам держит
        //    уже загруженные storage для всех активных гильд.
        foreach (var cachedGuildId in VampireStorageCache.EnumerateKnownGuildIds())
        {
            var s = await VampireStorageCache.GetAsync(cachedGuildId);
            if (s?.GetByCharacterId(characterId) != null)
                return cachedGuildId;
        }
        return 0;
    }
}
