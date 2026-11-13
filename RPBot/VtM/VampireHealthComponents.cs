using System;
using System.ComponentModel;
using Discord;

namespace RPBot.VtM
{
    /// <summary>
    /// Действие под блоком «Здоровье».
    /// </summary>
    public enum HealthAction
    {
        /// <summary>Нанести нелетальный урон (<c>/</c>).</summary>
        ApplyNonLethal,
        /// <summary>Нанести летальный урон (<c>X</c>).</summary>
        ApplyLethal,
        /// <summary>Нанести агравированный урон (<c>A</c>).</summary>
        ApplyAggravated,
        /// <summary>Залечить «/»: полный ход + 1 испытание Крови (V5).</summary>
        HealNonLethal,
        /// <summary>Залечить «✕»: полный ход + 2 испытания Крови (V5).</summary>
        HealLethal,
        /// <summary>Залечить «■»: не чаще одной ночи, 3 испытания Крови (V5).</summary>
        HealAggravated,
        /// <summary>Старая кнопка «Лечение 1» — осталась для совместимости live-сообщений.</summary>
        HealLegacy,
        /// <summary>Открыть модалку проверки на прочность (Поглощение).</summary>
        SoakOpen,
        /// <summary>Пробуждение от дневного сна: испытание Крови, провал → Голод +1,
        /// провал при Голоде 5 → торпор (V5 печатная 221).</summary>
        WakeUp,
        /// <summary>Охота (утоление Голод): −1 пункт за нажатие, без бросков —
        /// объём утолённого Голод зависит от источника крови и решается мастером
        /// (V5 печатная 212–214).</summary>
        HuntFeed,
    }

    /// <summary>
    /// Кнопки для блока «Здоровье» и парсер customId.
    /// </summary>
    /// <remarks>
    /// <para>CustomId: <c>vtm_health:&lt;action&gt;:&lt;characterId&gt;</c>.</para>
    /// <para>В Discord лимит — 5 кнопок на ActionRow, поэтому кнопки идут
    /// тремя рядами: урон (3), залечивание + поглощение (4),
    /// пробуждение и охота (2).</para>
    /// </remarks>
    public static class VampireHealthComponents
    {
        public const string Prefix = "vtm_health";

        public static MessageComponent Build(Guid characterId)
        {
            if (characterId == Guid.Empty)
                throw new ArgumentException("CharacterId обязателен", nameof(characterId));

            return new ComponentBuilder()
                // Ряд 1 — урон (V20 стр. 92).
                .WithButton("Нелетальный урон", BuildId(HealthAction.ApplyNonLethal, characterId), ButtonStyle.Primary, row: 0)
                .WithButton("Летальный урон",   BuildId(HealthAction.ApplyLethal,     characterId), ButtonStyle.Danger, row: 0)
                .WithButton("Аггравированный",  BuildId(HealthAction.ApplyAggravated, characterId), ButtonStyle.Danger, row: 0)
                // Ряд 2 — залечивание (V5-модель лечения) + поглощение.
                .WithButton("Залечить ╱", BuildId(HealthAction.HealNonLethal,  characterId), ButtonStyle.Success, row: 1)
                .WithButton("Залечить ✕", BuildId(HealthAction.HealLethal,     characterId), ButtonStyle.Success, row: 1)
                .WithButton("Залечить ■", BuildId(HealthAction.HealAggravated, characterId), ButtonStyle.Success, row: 1)
                .WithButton("Поглощение 🛡", BuildId(HealthAction.SoakOpen,    characterId), ButtonStyle.Secondary, row: 1)
                // Ряд 3 — пробуждение и охота (утоление Голод, V5 печатная 211–214).
                .WithButton("☀️ Пробуждение", BuildId(HealthAction.WakeUp,     characterId), ButtonStyle.Primary,  row: 2)
                .WithButton("🩸 Охота",       BuildId(HealthAction.HuntFeed,   characterId), ButtonStyle.Success,  row: 2)
                .Build();
        }

        /// <summary>Собрать customId.</summary>
        public static string BuildId(HealthAction action, Guid characterId)
            => $"{Prefix}:{ActionToString(action)}:{characterId:N}";

        /// <summary>Распарсить customId.</summary>
        public static bool TryParse(string customId, out HealthAction action, out Guid characterId)
        {
            action = default;
            characterId = Guid.Empty;
            if (string.IsNullOrEmpty(customId)) return false;
            if (!customId.StartsWith(Prefix + ":")) return false;
            var parts = customId.Split(':');
            if (parts.Length != 3) return false;
            if (!TryParseAction(parts[1], out action)) return false;
            if (!Guid.TryParseExact(parts[2], "N", out characterId)) return false;
            return characterId != Guid.Empty;
        }

        /// <summary>Это customId нашей кнопки здоровья.</summary>
        public static bool IsOurButton(string customId)
            => !string.IsNullOrEmpty(customId) && customId.StartsWith(Prefix + ":");

        private static string ActionToString(HealthAction action) => action switch
        {
            HealthAction.ApplyNonLethal => "nonlethal",
            HealthAction.ApplyLethal    => "lethal",
            HealthAction.ApplyAggravated=> "aggravated",
            HealthAction.HealNonLethal  => "heal_nonlethal",
            HealthAction.HealLethal     => "heal_lethal",
            HealthAction.HealAggravated => "heal_aggravated",
            HealthAction.HealLegacy     => "heal", // старая «Лечение 1»
            HealthAction.SoakOpen       => "soak",
            HealthAction.WakeUp         => "awake",
            HealthAction.HuntFeed       => "hunt",
            _ => throw new InvalidEnumArgumentException(nameof(action), (int)action, typeof(HealthAction)),
        };

        private static bool TryParseAction(string s, out HealthAction action)
        {
            switch (s)
            {
                case "nonlethal": action = HealthAction.ApplyNonLethal; return true;
                case "lethal":    action = HealthAction.ApplyLethal;    return true;
                case "aggravated":action = HealthAction.ApplyAggravated;return true;
                case "heal_nonlethal":  action = HealthAction.HealNonLethal;  return true;
                case "heal_lethal":     action = HealthAction.HealLethal;     return true;
                case "heal_aggravated": action = HealthAction.HealAggravated; return true;
                case "heal":      action = HealthAction.HealLegacy;     return true;
                case "soak":      action = HealthAction.SoakOpen;       return true;
                case "awake":     action = HealthAction.WakeUp;         return true;
                case "hunt":      action = HealthAction.HuntFeed;       return true;
                default:          action = default;                    return false;
            }
        }
    }
}
