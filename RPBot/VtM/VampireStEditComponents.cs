using System;
using Discord;

namespace RPBot.VtM
{
    /// <summary>
    /// Кнопки подтверждения заявки /vampire_stedit и парсер customId.
    /// </summary>
    /// <remarks>
    /// <para>CustomId: <c>vtm_stedit:&lt;confirm|cancel&gt;:&lt;userId&gt;:&lt;characterId&gt;</c>.
    /// userId зашивается для жёсткой связки заявки с автором команды —
    /// заявки лежат в <see cref="VampireStEditPendingStore"/> по ключу userId.</para>
    /// </remarks>
    public static class VampireStEditComponents
    {
        public const string Prefix = "vtm_stedit";

        /// <summary>Ряд кнопок «Подтвердить / Отмена».</summary>
        public static MessageComponent ConfirmButtons(
            ulong userId, Guid characterId)
        {
            return new ComponentBuilder()
                .WithButton(
                    "✅ Подтвердить", BuildId("confirm", userId, characterId),
                    ButtonStyle.Success, row: 0)
                .WithButton(
                    "✖ Отмена", BuildId("cancel", userId, characterId),
                    ButtonStyle.Secondary, row: 0)
                .Build();
        }

        public static string BuildId(string action, ulong userId, Guid characterId)
            => $"{Prefix}:{action}:{userId}:{characterId:N}";

        public static bool TryParse(
            string customId, out string action, out ulong userId, out Guid characterId)
        {
            action = "";
            userId = 0;
            characterId = Guid.Empty;
            if (string.IsNullOrEmpty(customId)) return false;
            if (!customId.StartsWith(Prefix + ":")) return false;
            var parts = customId.Split(':');
            if (parts.Length != 4) return false;
            if (parts[1] is not ("confirm" or "cancel")) return false;
            if (!ulong.TryParse(parts[2], out userId)) return false;
            if (!Guid.TryParseExact(parts[3], "N", out characterId)) return false;
            action = parts[1];
            return characterId != Guid.Empty;
        }

        /// <summary>Это customId наших кнопок подтверждения.</summary>
        public static bool IsOurButton(string customId)
            => !string.IsNullOrEmpty(customId) && customId.StartsWith(Prefix + ":");
    }
}