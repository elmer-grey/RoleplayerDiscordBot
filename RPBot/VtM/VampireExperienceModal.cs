using System;
using Discord;

namespace RPBot.VtM
{
    /// <summary>
    /// Действие внутри модалки опыта VtM.
    /// </summary>
    public enum ExperienceModalAction
    {
        /// <summary>Начислить опыт.</summary>
        Grant,
        /// <summary>Потратить опыт (полноценная логика по V20 стр. 141).</summary>
        Spend,
    }

    /// <summary>
    /// Кнопка «Опыт» + модалки начисления/траты опыта для листа VtM V20 (Roadmap #34).
    /// </summary>
    /// <remarks>
    /// <para>По V20 стр. 141 опыт начисляется рассказчиком за сюжетные арки и тратится
    /// по фиксированной таблице (см. <see cref="VampireExperienceSpendResolver"/>):</para>
    /// <code>
    /// Новая способность                            3
    /// Новая Дисциплина                             10
    /// Новый путь Некромантии или Тауматургии        7
    /// Характеристика                               Текущее ×4
    /// Способность                                  Текущее ×2
    /// Клановая Дисциплина                          Текущее ×5
    /// Сторонняя Дисциплина                         Текущее ×7
    /// Вторичный путь Некр./Таум.                   Текущее ×4
    /// Добродетель                                  Текущее ×2
    /// Человечность / Путь Просветления             Текущее ×2
    /// Воля                                         Текущее ×1
    /// </code>
    /// <para>Каитифы (без клана) покупают любую Дисциплину за ×6.</para>
    /// <para>Модалка Spend использует эти правила: игрок выбирает категорию покупки,
    /// имя параметра и текущее значение; бот сам считает цену и проверяет, хватает
    /// ли опыта; затем тратит и применяет дельту к нужному полю персонажа.</para>
    /// </remarks>
    public static class VampireExperienceModal
    {
        public const string Prefix = "vtm_xp_modal";

        /// <summary>Имя поля с категорией покупки в модалке Spend.</summary>
        public const string KindFieldId = "kind";
        /// <summary>Имя поля с именем цели (например «Скорость» или «Ловкость»).</summary>
        public const string TargetFieldId = "target";
        /// <summary>Имя поля с текущим значением параметра (для формул «текущее ×N»).</summary>
        public const string CurrentValueFieldId = "current";
        /// <summary>Имя поля с количеством опыта в модалке Grant.</summary>
        public const string AmountFieldId = "amount";
        /// <summary>Имя поля с подкатегорией Дисциплины (clan/outsider/caitiff).</summary>
        public const string DisciplineOriginFieldId = "discipline_origin";

        /// <summary>CustomId модалки начисления/траты опыта.</summary>
        public static string BuildCustomId(ExperienceModalAction action, Guid characterId)
        {
            if (characterId == Guid.Empty)
                throw new ArgumentException("CharacterId обязателен", nameof(characterId));
            return $"{Prefix}:{ActionToString(action)}:{characterId:N}";
        }

        /// <summary>
        /// Построить модалку для указанного действия. Grant — единственное
        /// текстовое поле «Количество». Spend — поля по таблице
        /// V20 стр. 141 (см. <see cref="ExperienceSpendKind"/>).
        /// </summary>
        public static Modal Build(ExperienceModalAction action, Guid characterId)
        {
            var title = action switch
            {
                ExperienceModalAction.Grant => "Начислить опыт",
                ExperienceModalAction.Spend => "Потратить опыт",
                _ => throw new ArgumentOutOfRangeException(nameof(action)),
            };
            var mb = new ModalBuilder()
                .WithTitle(title)
                .WithCustomId(BuildCustomId(action, characterId));
            if (action == ExperienceModalAction.Grant)
            {
                mb.AddTextInput(
                    label: "Количество опыта",
                    customId: AmountFieldId,
                    style: TextInputStyle.Short,
                    placeholder: "Целое число > 0",
                    minLength: 1,
                    maxLength: 6,
                    required: true);
            }
            else
            {
                // ── Spend: полноценная покупка по таблице. ──────────────────
                mb.AddTextInput(
                                    label: "Категория",
                    customId: KindFieldId,
                    style: TextInputStyle.Short,
                    placeholder: "new_ability | new_disc | new_thaum | attr | ability | disc | virt | hum | wp",
                    minLength: 1,
                    maxLength: 30,
                    required: true);
                mb.AddTextInput(
                                    label: "Происхождение (клан/чужая/кайтифф)",
                    customId: DisciplineOriginFieldId,
                    style: TextInputStyle.Short,
                                    placeholder: "clan / outsider / caitiff — пусто если не дисциплина",
                    minLength: 0,
                    maxLength: 20,
                    required: false);
                mb.AddTextInput(
                                    label: "Цель",
                    customId: TargetFieldId,
                    style: TextInputStyle.Short,
                                    placeholder: "«Ловкость», «Стрельба», «Стойкость»…",
                    minLength: 1,
                    maxLength: 50,
                    required: true);
                mb.AddTextInput(
                                    label: "Текущее",
                    customId: CurrentValueFieldId,
                    style: TextInputStyle.Short,
                                    placeholder: "0 для новых, иначе текущее значение",
                    minLength: 1,
                    maxLength: 3,
                    required: true);
                mb.AddTextInput(
                                    label: "Примечание",
                    customId: "note",
                    style: TextInputStyle.Short,
                                    placeholder: "пометка для лога (необязательно)",
                    minLength: 0,
                    maxLength: 100,
                    required: false);
            }
            return mb.Build();
        }

        /// <summary>Это наш customId модалки опыта.</summary>
        public static bool IsOurs(string customId)
            => !string.IsNullOrEmpty(customId) && customId.StartsWith(Prefix + ":");

        /// <summary>Распарсить customId модалки опыта.</summary>
        public static bool TryParse(string customId, out ExperienceModalAction action, out Guid characterId)
        {
            action = default;
            characterId = Guid.Empty;
            if (!IsOurs(customId)) return false;
            var parts = customId.Split(':');
            if (parts.Length != 3) return false;
            if (!TryParseAction(parts[1], out action)) return false;
            if (!Guid.TryParseExact(parts[2], "N", out characterId)) return false;
            return characterId != Guid.Empty;
        }

        /// <summary>
        /// Распарсить и провалидировать введённое количество.
        /// Возвращает false и amount = 0 при любой невалидной строке.
        /// </summary>
        /// <remarks>
        /// Допускает только положительные целые числа. Лимит — <c>int.MaxValue</c>.
        /// </remarks>
        public static bool TryParseAmount(string? raw, out int amount)
        {
            amount = 0;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            var trimmed = raw.Trim();
            if (!int.TryParse(trimmed, out var parsed)) return false;
            if (parsed <= 0) return false;
            amount = parsed;
            return true;
        }

        private static string ActionToString(ExperienceModalAction action) => action switch
        {
            ExperienceModalAction.Grant => "grant",
            ExperienceModalAction.Spend => "spend",
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

        private static bool TryParseAction(string s, out ExperienceModalAction action)
        {
            switch (s)
            {
                case "grant": action = ExperienceModalAction.Grant; return true;
                case "spend": action = ExperienceModalAction.Spend; return true;
                default:      action = default;                    return false;
            }
        }
    }
}
