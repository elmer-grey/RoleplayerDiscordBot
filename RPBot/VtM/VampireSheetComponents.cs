using System;
using System.ComponentModel;
using Discord;

namespace RPBot.VtM
{
    /// <summary>
    /// Действие, которое зашито в кнопку под листом персонажа.
    /// </summary>
    public enum VampireSheetAction
    {
        /// <summary>Открыть/скрыть блок «Описание» (Bio).</summary>
        Description,
        /// <summary>Открыть/скрыть блок «Воля».</summary>
        Willpower,
        /// <summary>Открыть/скрыть блок «Здоровье».</summary>
        Health,
        /// <summary>Открыть/скрыть блок «Клан» (клановые дисциплины + изъян).</summary>
        Clan,
        /// <summary>Открыть/скрыть блок «Мораль» (Путь, расстройства, проверка совести).</summary>
        Morality,
        /// <summary>Открыть блок «Опыт» (начисление/трата).</summary>
        Experience,
        /// <summary>Открыть блок «Ярость» (проверка сопротивления ярости V20 стр. 322-325, #42).</summary>
        Frenzy,
        /// <summary>Искра жизни (Blush of Life, V5 стр. 218-219): имитация живого облика до рассвета.</summary>
        Blush,
        /// <summary>Переключить «активность» персонажа для бросков (только если у игрока несколько чарников).</summary>
        ToggleActive,
        /// <summary>Открыть справку по этому персонажу (HelpBundle) в личке.</summary>
        Help,
    }

    /// <summary>
    /// Константы customId и фабрика кнопок под листом персонажа.
    /// </summary>
    /// <remarks>
    /// <para>Все три кнопки лежат в одном <see cref="ActionRowBuilder"/>
    /// (Discord не разрешает разные ряды в одной строке, но три кнопки
    /// с коротким текстом помещаются рядом).</para>
    /// <para>CustomId формат: <c>vtm_btn:&lt;action&gt;:&lt;characterId&gt;</c>.</para>
    /// <para>Авторизация: нажатие проверяется на владельца персонажа —
    /// handler обязан убедиться, что <c>component.User.Id == character.PlayerId</c>.</para>
    /// </remarks>
    public static class VampireSheetComponents
    {
        public const string Prefix = "vtm_btn";

        private const string ButtonLabelDescription = "Описание";
        private const string ButtonLabelWillpower   = "Воля";
        private const string ButtonLabelHealth      = "Здоровье";
        private const string ButtonLabelClan        = "Клан";
        private const string ButtonLabelMorality    = "Мораль";
        private const string ButtonLabelExperience  = "Опыт";
        private const string ButtonLabelFrenzy      = "🔥 Ярость";
        private const string ButtonLabelBlush       = "🫀 Искра жизни";
        private const string ButtonLabelActive      = "✅ Активный";
        private const string ButtonLabelInactive    = "❌ Неактивный";
        private const string ButtonLabelHelp        = "ℹ️ Справка";

            /// <summary>
            /// Собрать кнопки под листом в одном ActionRow.
            /// </summary>
            /// <param name="character">Чарник, для которого строится ряд кнопок.</param>
            /// <param name="showActiveToggle">
            /// true — добавить кнопку активности (если у игрока несколько чарников).
            /// false — не показывать (один чарник).
            /// </param>
            /// <param name="isActive">
            /// true если этот чарник сейчас активный. Влияет на текст кнопки активности.
            /// </param>
            /// <param name="showExperienceButton">
            /// true — добавить второй ActionRow с кнопкой «Опыт» (Roadmap #34).
            /// false — не показывать.
            /// </param>
            /// <param name="showFrenzyButton">
            /// true — добавить кнопку «🔥 Ярость» во второй ряд (#42 «Зверь в ярости»).
            /// </param>
            /// <param name="showBlushButton">
            /// true — добавить кнопку «🫀 Искра жизни» во второй ряд
            /// (V5 стр. 218-219, имитация живого облика до рассвета).
            /// </param>
            public static MessageComponent Build(
                VampireCharacter character,
                bool showActiveToggle = false,
                bool isActive = true,
                bool showExperienceButton = false,
                bool showFrenzyButton = false,
                bool showBlushButton = false,
                ulong guildId = 0)
            {
                if (character == null) throw new ArgumentNullException(nameof(character));
                if (character.CharacterId == Guid.Empty)
                    throw new ArgumentException("CharacterId обязателен", nameof(character));

                var cb = new ComponentBuilder()
                    .WithButton(ButtonLabelDescription, BuildCustomId(VampireSheetAction.Description, character.CharacterId, guildId),
                        ButtonStyle.Primary)
                    .WithButton(ButtonLabelWillpower, BuildCustomId(VampireSheetAction.Willpower, character.CharacterId, guildId),
                        ButtonStyle.Primary)
                    .WithButton(ButtonLabelHealth, BuildCustomId(VampireSheetAction.Health, character.CharacterId, guildId),
                        ButtonStyle.Primary)
                    .WithButton(ButtonLabelClan, BuildCustomId(VampireSheetAction.Clan, character.CharacterId, guildId),
                        ButtonStyle.Secondary)
                    .WithButton(ButtonLabelMorality, BuildCustomId(VampireSheetAction.Morality, character.CharacterId, guildId),
                        ButtonStyle.Secondary);

                if (showActiveToggle)
                {
                    var label = isActive ? ButtonLabelActive : ButtonLabelInactive;
                    var style = isActive ? ButtonStyle.Success : ButtonStyle.Secondary;
                    // Когда персонаж активный — кнопка «зажата»: на неё
                    // нельзя нажать повторно (защита от лишних кликов и
                    // от ложных сообщений «уже активен»). См. vtm-multichar-D.
                    cb.WithButton(label, BuildCustomId(VampireSheetAction.ToggleActive, character.CharacterId, guildId), style,
                        disabled: isActive);
                }

                if (showExperienceButton || showFrenzyButton || showBlushButton)
                {
                    // Второй ряд: «Опыт», «Ярость» и/или «Искра жизни». Discord разрешает
                    // до 5 кнопок в ряду, пока оставляем в отдельном ActionRow для чистоты.
                    if (showExperienceButton)
                    {
                        cb.WithButton(ButtonLabelExperience,
                            BuildCustomId(VampireSheetAction.Experience, character.CharacterId, guildId),
                            ButtonStyle.Success, row: 1);
                    }
                    if (showFrenzyButton)
                    {
                        cb.WithButton(ButtonLabelFrenzy,
                            BuildCustomId(VampireSheetAction.Frenzy, character.CharacterId, guildId),
                            ButtonStyle.Danger, row: 1);
                    }
                    if (showBlushButton)
                    {
                        cb.WithButton(ButtonLabelBlush,
                            BuildCustomId(VampireSheetAction.Blush, character.CharacterId, guildId),
                            ButtonStyle.Secondary, row: 1);
                    }
                }

                // Кнопка «ℹ️ Справка» — третий ряд. Открывает HelpBundle по этому чарнику.
                cb.WithButton(ButtonLabelHelp,
                    BuildCustomId(VampireSheetAction.Help, character.CharacterId, guildId),
                    ButtonStyle.Secondary, row: 2);

                return cb.Build();
            }

        /// <summary>
        /// Подобрать параметры сборки компонентов листа с учётом того, есть ли у игрока
        /// несколько чарников в гильдии. Если один — кнопка активности скрывается.
        /// </summary>
        /// <remarks>
        /// Используется во всех 4 точках построения листа (DM-реплэй, sync,
        /// визард и т. п.), чтобы избежать рассинхронизации кнопок.
        /// </remarks>
        public static (bool showActiveToggle, bool isActive) ResolveActiveToggle(
            VampireStorage storage,
            ulong guildId,
            VampireCharacter character)
        {
            if (storage == null || character == null) return (false, false);
            var ownedByPlayer = storage.CountByPlayerId(character.PlayerId);
            if (ownedByPlayer <= 1) return (false, false);
            var activeId = VampireActiveRegistry.Instance
                .GetActiveCharacterId(guildId, character.PlayerId);
            var isActive = !activeId.HasValue || activeId.Value == character.CharacterId;
            return (true, isActive);
        }

        /// <summary>Собрать customId для одной кнопки.</summary>
        public static string BuildCustomId(VampireSheetAction action, Guid characterId, ulong guildId = 0)
            => $"{Prefix}:{ActionToString(action)}:{characterId:N}:{guildId}";

        /// <summary>
        /// Распарсить customId кнопки. Возвращает false для любых чужих id.
        /// <para>guildIdOut: если в customId зашит GuildId — используется он,
        /// иначе 0 (старые кнопки без guild). Вызывающий код в DM должен
        /// получить GuildId иначе (например, из активного персонажа).</para>
        /// </summary>
        public static bool TryParse(string customId, out VampireSheetAction action, out Guid characterId, out ulong guildId)
        {
            action = default;
            characterId = Guid.Empty;
            guildId = 0;
            if (string.IsNullOrEmpty(customId)) return false;
            if (!customId.StartsWith(Prefix + ":")) return false;
            var parts = customId.Split(':');
            // Поддерживаем 2 формата: новый "vtm_btn:action:charId:guildId" и
            // старый "vtm_btn:action:charId".
            if (parts.Length == 3)
            {
                if (!TryParseAction(parts[1], out action)) return false;
                if (!Guid.TryParseExact(parts[2], "N", out characterId)) return false;
                return characterId != Guid.Empty;
            }
            if (parts.Length == 4)
            {
                if (!TryParseAction(parts[1], out action)) return false;
                if (!Guid.TryParseExact(parts[2], "N", out characterId)) return false;
                if (!ulong.TryParse(parts[3], out guildId)) guildId = 0;
                return characterId != Guid.Empty;
            }
            return false;
        }

        /// <summary>Это customId нашей кнопки (без полного парсинга).</summary>
        public static bool IsOurButton(string customId)
            => !string.IsNullOrEmpty(customId) && customId.StartsWith(Prefix + ":");

        private static string ActionToString(VampireSheetAction action) => action switch
        {
            VampireSheetAction.Description  => "desc",
            VampireSheetAction.Willpower    => "wp",
            VampireSheetAction.Health       => "hp",
            VampireSheetAction.Clan         => "clan",
            VampireSheetAction.Morality     => "moral",
            VampireSheetAction.Experience   => "xp",
            VampireSheetAction.Frenzy       => "frenzy",
            VampireSheetAction.Blush        => "blush",
            VampireSheetAction.ToggleActive => "active",
            VampireSheetAction.Help         => "help",
            _ => throw new InvalidEnumArgumentException(nameof(action), (int)action, typeof(VampireSheetAction)),
        };

        private static bool TryParseAction(string s, out VampireSheetAction action)
        {
            switch (s)
            {
                case "desc":   action = VampireSheetAction.Description;  return true;
                case "wp":     action = VampireSheetAction.Willpower;    return true;
                case "hp":     action = VampireSheetAction.Health;       return true;
                case "clan":   action = VampireSheetAction.Clan;         return true;
                case "moral":  action = VampireSheetAction.Morality;     return true;
                case "xp":     action = VampireSheetAction.Experience;   return true;
                case "frenzy": action = VampireSheetAction.Frenzy;       return true;
                case "blush":  action = VampireSheetAction.Blush;        return true;
                case "active": action = VampireSheetAction.ToggleActive; return true;
                case "help":   action = VampireSheetAction.Help;         return true;
                default:       action = default;                          return false;
            }
        }
    }
}
