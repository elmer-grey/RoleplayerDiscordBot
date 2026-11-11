using System;
using Discord;

namespace RPBot.VtM
{
    /// <summary>
    /// Кнопка «Поглощение» на панели здоровья + модалка поглощения VtM
    /// (V20 стр. 292–293, files/v20-damage-soak-rules-v1.md).
    /// </summary>
    /// <remarks>
    /// <para>Поля: уровни урона (обязательно), тип урона (обязательно),
    /// класс брони (опция, по решению владельца броня не хранится на
    /// персонаже — игрок следит за наличием/износом сам), примечание (опция).</para>
    /// <para>Бот сам берёт активного персонажа вызывающего, его Выносливость
    /// и Стойкость, строит пул по типу урона и бросает гибридно
    /// (<see cref="VampireSoakResolver"/>).</para>
    /// </remarks>
    public static class VampireSoakModal
    {
        public const string Prefix = "vtm_soak_modal";

        /// <summary>Имя поля с числом уровней входящего урона.</summary>
        public const string DamageFieldId = "dam_age";
        /// <summary>Имя поля с типом урона (лёгкие/тяжёлые/губительные).</summary>
        public const string TypeFieldId = "dam_type";
        /// <summary>Имя поля с классом брони (опция).</summary>
        public const string ArmorFieldId = "ar_mor";
        /// <summary>Имя поля с примечанием (опция).</summary>
        public const string NoteFieldId = "note";

        /// <summary>CustomId модалки поглощения.</summary>
        public static string BuildCustomId(Guid characterId)
        {
            if (characterId == Guid.Empty)
                throw new ArgumentException("CharacterId обязателен", nameof(characterId));
            return $"{Prefix}:{characterId:N}";
        }

        /// <summary>Построить модалку поглощения для указанного персонажа.</summary>
        public static Modal Build(Guid characterId)
        {
            var mb = new ModalBuilder()
                .WithTitle("Проверка на прочность")
                .WithCustomId(BuildCustomId(characterId));
            mb.AddTextInput(
                label: "Уровней урона по персонажу",
                customId: DamageFieldId,
                style: TextInputStyle.Short,
                placeholder: "Например: 3",
                minLength: 1,
                maxLength: 3,
                required: true);
            mb.AddTextInput(
                label: "Тип урона",
                customId: TypeFieldId,
                style: TextInputStyle.Short,
                placeholder: "лёгкие / тяжёлые / губительные",
                minLength: 1,
                maxLength: 30,
                required: true);
            mb.AddTextInput(
                label: "Класс брони (необязательно)",
                customId: ArmorFieldId,
                style: TextInputStyle.Short,
                placeholder: "Например: 3 или класс_3. Пусто = без брони",
                minLength: 0,
                maxLength: 50,
                required: false);
            mb.AddTextInput(
                label: "Примечание",
                customId: NoteFieldId,
                style: TextInputStyle.Short,
                placeholder: "пометка для лога (необязательно)",
                minLength: 0,
                maxLength: 100,
                required: false);
            return mb.Build();
        }

        /// <summary>Это наш customId модалки поглощения.</summary>
        public static bool IsOurs(string customId)
            => !string.IsNullOrEmpty(customId) && customId.StartsWith(Prefix + ":");

        /// <summary>Распарсить customId модалки поглощения.</summary>
        public static bool TryParse(string customId, out Guid characterId)
        {
            characterId = Guid.Empty;
            if (!IsOurs(customId)) return false;
            var parts = customId.Split(':');
            if (parts.Length != 2) return false;
            if (!Guid.TryParseExact(parts[1], "N", out characterId)) return false;
            return characterId != Guid.Empty;
        }

        /// <summary>Разобрать число уровней урона.</summary>
        public static bool TryParseDamage(string? raw, out int damage)
        {
            damage = 0;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            if (!int.TryParse(raw.Trim(), out var parsed)) return false;
            if (parsed < 0 || parsed > 30) return false;
            damage = parsed;
            return true;
        }

        /// <summary>Разобрать тип урона. Русские и английские алиасы.</summary>
        public static bool TryParseDamageType(string? raw, out DamageType type)
        {
            type = DamageType.None;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            switch (raw.Trim().ToLowerInvariant())
            {
                case "лёгкие":
                case "легкие":
                case "лёгкое":
                case "легкое":
                case "л":
                case "bashing":
                case "bash":
                case "b":
                    type = DamageType.Bashing; return true;
                case "тяжёлые":
                case "тяжелые":
                case "тяжёлое":
                case "тяжелое":
                case "т":
                case "lethal":
                case "t":
                    type = DamageType.Lethal; return true;
                case "губительные":
                case "губительное":
                case "г":
                case "aggravated":
                case "agg":
                case "a":
                    type = DamageType.Aggravated; return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Разобрать класс брони: ключ из каталога или русское название.
        /// Пустая строка = брони нет (null).
        /// </summary>
        public static ArmorClass? ResolveArmor(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var trim = raw.Trim();
            var byKey = VampireManeuverCatalog.FindArmor(trim);
            if (byKey != null) return byKey;
            foreach (var a in VampireManeuverCatalog.Armor)
                if (string.Equals(a.Name, trim, StringComparison.OrdinalIgnoreCase))
                    return a;
            throw new ArgumentException(
                $"Класс брони «{trim}» не найден. Введи цифру 1..5, ключ класс_N или точное название (список — в /v_combat_help, секция «Броня»).",
                nameof(raw));
        }
    }
}