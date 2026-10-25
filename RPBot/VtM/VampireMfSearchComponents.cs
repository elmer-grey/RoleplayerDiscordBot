using System;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM
{
    /// <summary>
    /// Компоненты поиска по каталогу ДиН на Шаге 5.1 визарда (п.7 фидбека 2026-10-24):
    /// кнопка «🔍 Поиск» → модальное окно с запросом → ephemeral SelectMenu с
    /// найденными Достоинствами/Недостатками → выбор добавляет через тот же
    /// резолвер, что и каталог на Шаге 5.1.
    /// </summary>
    /// <remarks>
    /// Кнопка НЕ входит в <see cref="VampireWizardAction"/> и имеет собственный
    /// префикс <c>vtm_mfsearch:</c>: модалку нельзя открыть после DeferAsync,
    /// а визард-кнопки деферятся сразу — поэтому кнопка перехватывается в
    /// <c>Program.ProcessButtonAsync</c> ДО визард-диспатча и отвечает
    /// <c>RespondWithModalAsync</c> без defer (по образцу блока «Опыт»).
    /// </remarks>
    public static class VampireMfSearchComponents
    {
        /// <summary>Префикс customId всех компонентов поиска ДиН.</summary>
        public const string Prefix = "vtm_mfsearch";

        /// <summary>Сегмент customId модального окна.</summary>
        public const string ModalSegment = "modal";
        /// <summary>Сегмент customId SelectMenu с результатами.</summary>
        public const string PickSegment = "pick";
        /// <summary>CustomId текстового поля запроса внутри модалки.</summary>
        public const string QueryFieldId = "query";

        /// <summary>Ограничение Discord: максимум опций в SelectMenu.</summary>
        public const int MaxOptions = 25;

        /// <summary>CustomId кнопки «🔍 Поиск».</summary>
        public static string BuildButtonCustomId(Guid characterId)
            => $"{Prefix}:{characterId:N}";

        /// <summary>CustomId модалки поиска.</summary>
        public static string BuildModalCustomId(Guid characterId)
            => $"{Prefix}:{ModalSegment}:{characterId:N}";

        /// <summary>CustomId SelectMenu с результатами поиска.</summary>
        public static string BuildPickCustomId(Guid characterId)
            => $"{Prefix}:{PickSegment}:{characterId:N}";

        /// <summary>Это наша кнопка (vtm_mfsearch:{charId}, ровно 2 части)?</summary>
        public static bool IsOurButton(string customId)
            => TryParseGuid(customId, out _);

        /// <summary>Это наша модалка (vtm_mfsearch:modal:{charId})?</summary>
        public static bool IsOurModal(string customId)
            => TryParseSegment(customId, ModalSegment, out _);

        /// <summary>Это наше результат-меню (vtm_mfsearch:pick:{charId})?</summary>
        public static bool IsOurPick(string customId)
            => TryParseSegment(customId, PickSegment, out _);

        /// <summary>Разобрать customId модалки/меню → characterId.</summary>
        public static bool TryParseSegment(string customId, string segment, out Guid characterId)
        {
            characterId = Guid.Empty;
            var parts = (customId ?? string.Empty).Split(':');
            if (parts.Length != 3 || !string.Equals(parts[0], Prefix, StringComparison.Ordinal)
                || !string.Equals(parts[1], segment, StringComparison.Ordinal))
                return false;
            return Guid.TryParseExact(parts[2], "N", out characterId);
        }

        /// <summary>Разобрать customId кнопки (vtm_mfsearch:{charId}) → characterId.</summary>
        public static bool TryParseGuid(string customId, out Guid characterId)
        {
            characterId = Guid.Empty;
            var parts = (customId ?? string.Empty).Split(':');
            if (parts.Length != 2 || !string.Equals(parts[0], Prefix, StringComparison.Ordinal))
                return false;
            return Guid.TryParseExact(parts[1], "N", out characterId);
        }

        /// <summary>Собрать модалку поиска: одно поле «Что искать?».</summary>
        public static Modal BuildSearchModal(Guid characterId)
        {
            var mb = new ModalBuilder()
                .WithTitle("Поиск по ДиН")
                .WithCustomId(BuildModalCustomId(characterId));
            mb.AddTextInput(
                label: "Что искать?",
                customId: QueryFieldId,
                style: TextInputStyle.Short,
                placeholder: "например: «хакер», «Здоровье», «Обаяние»",
                minLength: 1,
                maxLength: 50,
                required: true);
            return mb.Build();
        }

        /// <summary>Прочитать текст запроса из сабмита модалки.</summary>
        public static string ReadQuery(SocketModal modal)
        {
            foreach (var comp in modal.Data.Components)
            {
                if (string.Equals(comp.CustomId, QueryFieldId, StringComparison.OrdinalIgnoreCase))
                    return (comp.Value ?? string.Empty).Trim();
            }
            return string.Empty;
        }
    }
}