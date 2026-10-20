using System;
using Discord;

namespace RPBot.VtM
{
    /// <summary>
    /// Действия для кнопок карточки ярости.
    /// </summary>
    /// <remarks>
    /// CustomId формат: <c>vam_frenzy:&lt;action&gt;:&lt;characterId&gt;:&lt;kind&gt;</c>, где
    /// <c>kind</c> = <c>fr</c> (Frenzy) или <c>rs</c> (Rötschreck). Хранится в id, чтобы
    /// handler не перебирал персонажей.
    /// </remarks>
    public enum VampireFrenzyAction
    {
        /// <summary>Бросить сдерживание ярости (Frenzy).</summary>
        RollFrenzy,
        /// <summary>Бросить сдерживание Ротшрека (Rötschreck).</summary>
        RollRotschreck,
        /// <summary>Удалить один атавизм (по индексу в списке).</summary>
        ClearAtavism,
        /// <summary>Сбросить аккумуляторы успехов сдерживания (Frenzy и Rötschreck).</summary>
        ResetAccumulators,
        /// <summary>Потратить 1 пк воли, чтобы взять себя в руки на один ход
        /// (V20 печатная 324). Не меняет аккумулятор сдерживания.</summary>
        SpendWillpowerHold,
    }

    /// <summary>Константы и фабрика кнопок для карточки ярости.</summary>
    public static class VampireFrenzyComponents
    {
        public const string Prefix = "vam_frenzy";

        private const string BtnRollFrenzy     = "🩸 Сдержать ярость";
        private const string BtnRollRotschreck = "🌑 Сдержать Ротшрек";

        /// <summary>Собрать ActionRow с двумя основными кнопками броска.</summary>
        public static MessageComponent Build(VampireCharacter character)
        {
            if (character == null) throw new ArgumentNullException(nameof(character));

            var builder = new ComponentBuilder()
                .WithButton(BtnRollFrenzy,
                    BuildId(VampireFrenzyAction.RollFrenzy, character.CharacterId, "fr"),
                    ButtonStyle.Danger)
                .WithButton(BtnRollRotschreck,
                    BuildId(VampireFrenzyAction.RollRotschreck, character.CharacterId, "rs"),
                    ButtonStyle.Primary);

            // Кнопка «Очистить атавизм» — только для Гангрела (V20 стр. 95):
            // именно Гангрел получает временные звериные признаки при входе
            // в ярость. Остальные кланы не имеют атавизмов в списке, и
            // нажатие на кнопку раньше приводило к неинформативному
            // «список атавизмов пуст».
            if (IsGangrel(character))
            {
                builder = builder.WithButton("🗑 Очистить атавизм",
                    BuildId(VampireFrenzyAction.ClearAtavism, character.CharacterId, "fr"),
                    ButtonStyle.Secondary);
            }

            // Кнопка «Сбросить успехи сдерживания» — показывается только
            // когда есть ненулевой аккумулятор. По правилам V20 аккумулятор
            // обнуляется автоматически при FullySuppressed, но вручную
            // рассказчик тоже может сбросить (например, при начале новой
            // сцены или если персонаж «остыл»).
            if (character.FrenzyAccumulatedSuccesses > 0
                || character.RötschreckAccumulatedSuccesses > 0)
            {
                builder = builder.WithButton("🧹 Сбросить успехи сдерживания",
                    BuildId(VampireFrenzyAction.ResetAccumulators, character.CharacterId, "fr"),
                    ButtonStyle.Secondary);
            }

            // «Взять себя в руки» (V20 печатная 324): потратить 1 пк воли —
            // контроль над собой на один ход, пока Зверь не усмирён (аккумулятор
            // < 5). Кнопка показывается только тогда, когда это имеет смысл.
            if (character.FrenzyAccumulatedSuccesses < 5
                && character.RötschreckAccumulatedSuccesses < 5)
            {
                builder = builder.WithButton("🧠 Взять себя в руки (−1 воля)",
                    BuildId(VampireFrenzyAction.SpendWillpowerHold, character.CharacterId, "fr"),
                    ButtonStyle.Success);
            }
            return builder.Build();
        }

        private static bool IsGangrel(VampireCharacter character)
        {
            // Поле Clan может быть русским («Гангрел») или английским (fallback).
            var clan = character.Clan?.Trim() ?? "";
            return string.Equals(VampireParameterCatalog.NormalizeClan(clan), "Гангрелы", StringComparison.Ordinal)
                || string.Equals(clan, "Gangrel", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Собрать customId для кнопки.</summary>
        public static string BuildId(VampireFrenzyAction action, Guid characterId, string kind)
            => $"{Prefix}:{ActionToString(action)}:{characterId:N}:{kind}";

        /// <summary>Распарсить customId нашей кнопки.</summary>
        public static bool TryParse(string customId, out VampireFrenzyAction action, out Guid characterId, out string kind)
        {
            action = default;
            characterId = Guid.Empty;
            kind = string.Empty;
            if (string.IsNullOrEmpty(customId)) return false;
            if (!customId.StartsWith(Prefix + ":")) return false;

            var parts = customId.Split(':');
            if (parts.Length != 4) return false;
            if (!TryParseAction(parts[1], out action)) return false;
            if (!Guid.TryParseExact(parts[2], "N", out characterId)) return false;
            kind = parts[3];
            return characterId != Guid.Empty;
        }

        /// <summary>Это customId нашей кнопки (без полного парсинга).</summary>
        public static bool IsOurButton(string customId)
            => !string.IsNullOrEmpty(customId) && customId.StartsWith(Prefix + ":");

        private static string ActionToString(VampireFrenzyAction a) => a switch
        {
            VampireFrenzyAction.RollFrenzy     => "rollfrenzy",
            VampireFrenzyAction.RollRotschreck => "rollrotschreck",
            VampireFrenzyAction.ClearAtavism   => "clearatav",
            VampireFrenzyAction.ResetAccumulators => "resetacc",
            VampireFrenzyAction.SpendWillpowerHold => "wphold",
            _ => throw new ArgumentOutOfRangeException(nameof(a)),
        };

        private static bool TryParseAction(string s, out VampireFrenzyAction action)
        {
            switch (s)
            {
                case "rollfrenzy":     action = VampireFrenzyAction.RollFrenzy;     return true;
                case "rollrotschreck": action = VampireFrenzyAction.RollRotschreck; return true;
                case "clearatav":      action = VampireFrenzyAction.ClearAtavism;   return true;
                case "resetacc":       action = VampireFrenzyAction.ResetAccumulators; return true;
                case "wphold":         action = VampireFrenzyAction.SpendWillpowerHold; return true;
                default:               action = default;                            return false;
            }
        }
    }
}
