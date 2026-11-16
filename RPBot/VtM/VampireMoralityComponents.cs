using System;
using System.ComponentModel;
using Discord;

namespace RPBot.VtM
{
    /// <summary>
    /// Действие под блоком «Мораль».
    /// </summary>
    /// <remarks>
    /// Расстройства (StartAdd/RemoveLast/:sel:) убраны по решению владельца
    /// 2026-11-17: игрок сам не выбирает расстройства — только мастер через
    /// <c>/v_derangements</c>. Значения enum оставлены для парсинга старых
    /// live-сообщений (чтобы старые кнопки отвечали понятным текстом).
    /// </remarks>
    public enum MoralityAction
    {
        /// <summary>Архив: кнопка расстройств перенесена в /v_derangements.</summary>
        StartAddDerangement,
        /// <summary>Архив: кнопка расстройств перенесена в /v_derangements.</summary>
        RemoveLastDerangement,
        /// <summary>Бросить проверку совести (Roadmap #37, V20 стр. 333). Инициатор — игрок,
        /// но V20 предполагает, что назначает рассказчик; сейчас бросает сам владелец чарника
        /// (ST может запретить в более строгом режиме).</summary>
        ConscienceCheck,
    }

    /// <summary>
    /// Кнопки блока «Мораль» под листом персонажа: осталась только
    /// «Проверка совести» — расстройствами управляет мастер.
    /// </summary>
    public static class VampireMoralityComponents
    {
        public const string Prefix = "vtm_moral";

        /// <summary>Собрать ActionRow с кнопкой «Проверка совести».</summary>
        public static MessageComponent Build(Guid characterId)
        {
            if (characterId == Guid.Empty)
                throw new ArgumentException("CharacterId обязателен", nameof(characterId));

            return new ComponentBuilder()
                .WithButton("Проверка совести",
                    BuildId(MoralityAction.ConscienceCheck, characterId),
                    ButtonStyle.Success)
                .Build();
        }

        /// <summary>CustomId кнопки «Мораль».</summary>
        public static string BuildId(MoralityAction action, Guid characterId)
            => $"{Prefix}:{ActionToString(action)}:{characterId:N}";

        /// <summary>Это наш customId (кнопка или меню).</summary>
        public static bool IsOurs(string customId)
            => !string.IsNullOrEmpty(customId) && customId.StartsWith(Prefix + ":");

        /// <summary>Распарсить customId. Старые SelectMenu (sel) — false.</summary>
        public static bool TryParse(string customId, out MoralityAction action, out Guid characterId)
        {
            action = default;
            characterId = Guid.Empty;
            if (!IsOurs(customId)) return false;
            var parts = customId.Split(':');
            if (parts.Length != 3) return false;
            if (parts[1] == "sel") return false; // старые live-сообщения — расстройства перенесены в /v_derangements
            if (!TryParseAction(parts[1], out action)) return false;
            if (!Guid.TryParseExact(parts[2], "N", out characterId)) return false;
            return characterId != Guid.Empty;
        }

        private static string ActionToString(MoralityAction action) => action switch
        {
            MoralityAction.StartAddDerangement   => "add",
            MoralityAction.RemoveLastDerangement => "remove",
            MoralityAction.ConscienceCheck       => "conscience",
            _ => throw new InvalidEnumArgumentException(nameof(action), (int)action, typeof(MoralityAction)),
        };

        private static bool TryParseAction(string s, out MoralityAction action)
        {
            switch (s)
            {
                case "add":       action = MoralityAction.StartAddDerangement;   return true;
                case "remove":    action = MoralityAction.RemoveLastDerangement; return true;
                case "conscience":action = MoralityAction.ConscienceCheck;       return true;
                default:          action = default;                              return false;
            }
        }
    }
}
