using System;
using System.Collections.Concurrent;

namespace RPBot.VtM;

/// <summary>
/// Хранилище состояний «аватарка в визарде»: когда игрок на шаге «Сохранить»
/// ещё не задал картинку, мы предлагаем три кнопки. Если он выбрал
/// «прислать картинку» или «прислать ссылку», мы ждём в DM следующее
/// сообщение — и валидируем через <see cref="VampireAvatarValidator"/>.
/// <para>Один пользователь — одно активное состояние. Таймаут 2 минуты;
/// после — автоматическая отмена (лист публикуется без аватарки).</para>
/// </summary>
public sealed class VampireWizardAvatarRegistry
{
    private static readonly VampireWizardAvatarRegistry _instance = new();
    public static VampireWizardAvatarRegistry Instance => _instance;

    private readonly ConcurrentDictionary<ulong, WizardAvatarState> _byUser = new();

    private VampireWizardAvatarRegistry() { }

    /// <summary>Начать ожидание аватарки для пользователя.</summary>
    public void Begin(ulong userId, ulong guildId, Guid characterId,
                      WizardAvatarInput input, ulong promptMessageId)
    {
        _byUser[userId] = new WizardAvatarState
        {
            UserId = userId,
            GuildId = guildId,
            CharacterId = characterId,
            Input = input,
            PromptMessageId = promptMessageId,
            StartedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    /// <summary>Текущее состояние или null.</summary>
    public WizardAvatarState? Get(ulong userId)
        => _byUser.TryGetValue(userId, out var s) ? s : null;

    /// <summary>Отменить ожидание (используется при Skip / timeout / успехе).</summary>
    public bool Cancel(ulong userId)
        => _byUser.TryRemove(userId, out _);

    /// <summary>Тип ввода, который выбрал игрок.</summary>
    public enum WizardAvatarInput
    {
        /// <summary>Ждём картинку-вложение.</summary>
        AwaitingAttach,
        /// <summary>Ждём текст-ссылку.</summary>
        AwaitingLink,
    }

    public sealed class WizardAvatarState
    {
        public ulong UserId { get; init; }
        public ulong GuildId { get; init; }
        public Guid CharacterId { get; init; }
        public WizardAvatarInput Input { get; init; }
        public ulong PromptMessageId { get; init; }
        public DateTimeOffset StartedAtUtc { get; init; }
    }
}
