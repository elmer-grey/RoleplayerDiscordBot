using System;
using System.Collections.Concurrent;

namespace RPBot.VtM;

/// <summary>
/// Хранилище состояний «редактирование Bio в DM»: пока пользователь вводит
/// текст, мы помним, для какого персонажа, в какой гильдии, и какое
/// значение подставить как «текущее» в подсказке.
/// <para>Один пользователь может иметь только одно активное Bio-edit
/// (новая попытка перезаписывает ожидание). При выходе из Bio-edit
/// (текст получен или отменён) запись удаляется.</para>
/// </summary>
public sealed class VampireBioEditRegistry
{
    private static readonly VampireBioEditRegistry _instance = new();
    public static VampireBioEditRegistry Instance => _instance;

    private readonly ConcurrentDictionary<ulong, BioEditState> _byUser = new();

    private VampireBioEditRegistry() { }

    /// <summary>Начать Bio-edit для пользователя. Перезаписывает предыдущее.</summary>
    public void Begin(ulong userId, ulong guildId, Guid characterId, string currentBio)
        => Begin(userId, guildId, characterId, currentBio, BioEditTarget.Bio);

    /// <summary>
    /// Начать edit-ожидание текста для поля <paramref name="target"/>
    /// (Био, инвентарь или известные факты). Перезаписывает предыдущее.
    /// </summary>
    public void Begin(
        ulong userId, ulong guildId, Guid characterId,
        string currentText, BioEditTarget target)
    {
        _byUser[userId] = new BioEditState
        {
            UserId = userId,
            GuildId = guildId,
            CharacterId = characterId,
            CurrentBio = currentText,
            Target = target,
            StartedAtUtc = DateTimeOffset.UtcNow,
            Stage = BioEditStage.AwaitingText,
        };
    }

    /// <summary>Перевести в режим ожидания аватарки (после успешного ввода текста).</summary>
    public bool MoveToAvatar(ulong userId)
    {
        if (!_byUser.TryGetValue(userId, out var s)) return false;
        s.Stage = BioEditStage.AwaitingAvatar;
        return true;
    }

    /// <summary>Текущее состояние или null.</summary>
    public BioEditState? Get(ulong userId)
        => _byUser.TryGetValue(userId, out var s) ? s : null;

    /// <summary>Отменить ожидание (без применения).</summary>
    public bool Cancel(ulong userId)
        => _byUser.TryRemove(userId, out _);

    /// <summary>
    /// Захватить состояние и сразу удалить — потребитель обязан обработать
    /// текст/аватарку до того, как другой вызов сможет перезаписать.
    /// </summary>
    public bool TryConsume(ulong userId, out BioEditState? state)
    {
        if (!_byUser.TryRemove(userId, out var s))
        {
            state = null;
            return false;
        }
        state = s;
        return true;
    }
}

/// <summary>
/// Этапы Bio-edit.
/// </summary>
public enum BioEditStage
{
    /// <summary>Ждём от игрока текст нового Bio.</summary>
    AwaitingText,
    /// <summary>Ждём от игрока аватарку (image attach).</summary>
    AwaitingAvatar,
}

/// <summary>
/// Какое текстовое поле персонажа ждём в режиме AwaitingText.
/// </summary>
public enum BioEditTarget
{
    /// <summary>Описание (Bio) — после ввода дополнительно предлагают аватарку.</summary>
    Bio,
    /// <summary>Инвентарь (приватный блок DM-«Описание»).</summary>
    Inventory,
    /// <summary>Известные факты (приватный блок DM-«Описание»).</summary>
    KnownFacts,
}

/// <summary>
/// Состояние одного Bio-edit.
/// </summary>
public sealed class BioEditState
{
    public ulong UserId { get; set; }
    public ulong GuildId { get; set; }
    public Guid CharacterId { get; set; }
    public string CurrentBio { get; set; } = "";
    /// <summary>Какое поле ждём (<see cref="BioEditStage.AwaitingText"/>).</summary>
    public BioEditTarget Target { get; set; } = BioEditTarget.Bio;
    public DateTimeOffset StartedAtUtc { get; set; }
    public BioEditStage Stage { get; set; }
}
