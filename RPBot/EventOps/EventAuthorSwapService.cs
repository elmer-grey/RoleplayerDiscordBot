using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.EventOps
{
    /// <summary>
    /// Перерисовка всех поверхностей анонса после смены мастера
    /// (EvCreatorOverrideId): канал анонса, DM подписчиков,
    /// Telegram-сообщение и Discord-статусы (started/completed/cancelled).
    /// Вызывается из Program (Discord-кнопка «Сменить автора») и из
    /// ТГ-визарда (TryApplyTgWizardOverrideAsync) после записи override в стор.
    /// </summary>
    public sealed class EventAuthorSwapService
    {
        private readonly Func<DiscordSocketClient?> _clientProvider;
        private readonly Func<TelegramNotifier?> _telegramNotifierProvider;
        private readonly EventAnnouncementStore? _store;
        private readonly Func<IReadOnlyDictionary<ulong, ServerConfig>> _serverConfigsProvider;

        public EventAuthorSwapService(
            Func<DiscordSocketClient?> clientProvider,
            Func<TelegramNotifier?> telegramNotifierProvider,
            EventAnnouncementStore? store,
            Func<IReadOnlyDictionary<ulong, ServerConfig>> serverConfigsProvider)
        {
            _clientProvider = clientProvider;
            _telegramNotifierProvider = telegramNotifierProvider;
            _store = store;
            _serverConfigsProvider = serverConfigsProvider;
        }

        /// <summary>
        /// Точка входа: entry уже несёт новый EvCreatorOverrideId.
        /// 1) Канал анонса — перестраиваем embed-поле «👤 Создал/Мастер».
        /// 2) DM подписчиков — то же.
        /// 3) Telegram — точечная замена строки «👤 Создал: …» в последнем тексте.
        /// 4) Ставит PendingCreatorChangeFromId/ToId, чтобы следующее обновление
        ///    события показало «Мастер: X → Y» в блоке «Изменения».
        /// </summary>
        public async Task ApplyMasterSwapAsync(EventAnnouncementEntry entry, ulong newMasterId)
        {
            if (entry == null || newMasterId == 0) return;
            var client = _clientProvider();
            if (client == null) return;
            var guild = client.GetGuild(entry.GuildId);
            if (guild == null) return;

            // Зафиксировать «Мастер: X → Y» для блока изменений при следующем update.
            if (_store != null)
            {
                try
                {
                    if (entry.PendingCreatorChangeFromId is not { } fromId || fromId == 0)
                    {
                        var (oldId, _) = ResolveEffectiveCreator(entry, client);
                        entry.PendingCreatorChangeFromId = oldId != 0 ? oldId : newMasterId;
                    }
                    entry.PendingCreatorChangeToId = newMasterId;
                    _store.UpdateEntry(entry);
                }
                catch (Exception ex)
                {
                    BotLogger.Warn(LogCategory.Tg, $"[EvAuthor] pending-change store error guild={entry.GuildId} event={entry.EventId}: {ex.Message}");
                }
            }

            await ReRenderAnnounceEmbedsAsync(client, guild, entry, newMasterId);
            await ReRenderTelegramAsync(guild, entry, newMasterId);
        }

        private static (ulong UserId, bool IsOverride) ResolveEffectiveCreator(EventAnnouncementEntry entry, DiscordSocketClient client)
        {
            if (entry.EvCreatorOverrideId is { } ov && ov != 0) return (ov, true);
            var guild = client.GetGuild(entry.GuildId);
            SocketGuildEvent? socketEv = null;
            try { socketEv = guild?.GetEvent(entry.EventId); } catch { }
            if (socketEv?.Creator != null) return (socketEv.Creator.Id, false);
            return (entry.LastCreatorId ?? 0, false);
        }

        /// <summary>Канал анонса + DM: замена/вставка поля «👤 Создал/Мастер».</summary>
        private async Task ReRenderAnnounceEmbedsAsync(DiscordSocketClient client, SocketGuild guild, EventAnnouncementEntry entry, ulong newMasterId)
        {
            var mention = MentionUtils.MentionUser(newMasterId);
            var ch = guild.GetTextChannel(entry.AnnounceChannelId);
            if (ch == null) return;

            IUserMessage? msg = null;
            try { msg = await ch.GetMessageAsync(entry.AnnounceMessageId) as IUserMessage; }
            catch (Exception ex) { BotLogger.Warn(LogCategory.Tg, $"[EvAuthor] fetch announce error guild={entry.GuildId} event={entry.EventId}: {ex.Message}"); }
            if (msg == null || msg.Embeds.Count == 0) return;

            var embed0 = msg.Embeds.First();
            var eb = embed0.ToEmbedBuilder();
            var idx = eb.Fields.FindIndex(f => f.Name == "👤 Создал" || f.Name == "👤 Мастер");
            if (idx >= 0)
            {
                var wasInline = idx < embed0.Fields.Length && embed0.Fields[idx].Inline;
                eb.Fields[idx] = new EmbedFieldBuilder().WithName("👤 Мастер").WithValue(mention).WithIsInline(wasInline);
            }
            else
            {
                var f = eb.Fields.FindIndex(f2 => f2.Name == "📍 Где");
                eb.Fields.Insert(f >= 0 ? f + 1 : eb.Fields.Count,
                    new EmbedFieldBuilder().WithName("👤 Мастер").WithValue(mention).WithIsInline(true));
            }
            var newEmbed = eb.Build();

            try
            {
                await msg.ModifyAsync(m => m.Embed = newEmbed);
                BotLogger.Info(LogCategory.Tg, $"[EvAuthor] announce re-render ok guild={entry.GuildId} event={entry.EventId} master={newMasterId}");
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.Tg, $"[EvAuthor] announce modify error guild={entry.GuildId} event={entry.EventId}: {ex.Message}");
                return;
            }

            // DM-копии подписчиков — тот же embed с другим футером.
            try
            {
                var dmMap = entry.DmMessageIdsByUserId ?? new Dictionary<ulong, ulong>();
                foreach (var kv in dmMap)
                {
                    try
                    {
                        if (kv.Value == 0) continue;
                        IUser? user = guild.GetUser(kv.Key) as IUser ?? client.GetUser(kv.Key);
                        if (user == null) continue;
                        var dm = await user.CreateDMChannelAsync();
                        var dmMsg = await dm.GetMessageAsync(kv.Value) as IUserMessage;
                        if (dmMsg == null) continue;
                        var dmEmbed = newEmbed.ToEmbedBuilder();
                        dmEmbed.Footer = new EmbedFooterBuilder { Text = "Выкл: напиши «стоп» • Вкл: «хочу»" };
                        await dmMsg.ModifyAsync(m => m.Embed = dmEmbed.Build());
                    }
                    catch (Exception ex)
                    {
                        BotLogger.Debug(LogCategory.Tg, $"[EvAuthor] dm re-render skip user={kv.Key}: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                BotLogger.Debug(LogCategory.Tg, $"[EvAuthor] dm re-render loop error guild={entry.GuildId} event={entry.EventId}: {ex.Message}");
            }
        }

        /// <summary>
        /// Telegram: точечная замена строки «👤 Создал: …» / «👤 Мастер: …»
        /// в последнем отправленном тексте (LastTelegramText) через
        /// editMessageText/editMessageCaption. Обновляет LastTelegramText.
        /// </summary>
        private async Task ReRenderTelegramAsync(SocketGuild guild, EventAnnouncementEntry entry, ulong newMasterId)
        {
            var notifier = _telegramNotifierProvider();
            if (notifier == null) return;
            if (entry.TelegramMessageId <= 0) return;
            if (string.IsNullOrWhiteSpace(entry.LastTelegramText)) return;
            var client = _clientProvider();
            if (client == null) return;

            var nameMap = _serverConfigsProvider();
            string masterName;
            if (nameMap.TryGetValue(entry.GuildId, out var cfg)
                && cfg.MasterNameMap?.TryGetValue(newMasterId.ToString(), out var mapped) == true
                && !string.IsNullOrWhiteSpace(mapped))
                masterName = mapped;
            else
            {
                var u = guild.GetUser(newMasterId) as IUser;
                if (u == null)
                {
                    try { u = await client.GetUserAsync(newMasterId); }
                    catch { u = null; }
                }
                masterName = u?.Username ?? $"user {newMasterId}";
            }

            var old = entry.LastTelegramText;
            var idxLine = old.IndexOf("👤", StringComparison.Ordinal);
            if (idxLine < 0) return;
            var idxLineEnd = old.IndexOf("\n", idxLine, StringComparison.Ordinal);
            var newSegment = $"👤 <b>Мастер:</b> {System.Net.WebUtility.HtmlEncode(masterName)}";
            var updated = idxLineEnd < 0
                ? old[..idxLine] + newSegment
                : old[..idxLine] + newSegment + old[idxLineEnd..];
            if (string.Equals(updated, old, StringComparison.Ordinal)) return;

            var (ok, err) = entry.TelegramHasPhoto
                ? await notifier.EditMessageCaptionWithDetailsAsync(entry.GuildId, entry.TelegramMessageId, updated)
                : await notifier.EditMessageTextWithDetailsAsync(entry.GuildId, entry.TelegramMessageId, updated);
            if (ok)
            {
                entry.LastTelegramText = updated;
                try { _store?.UpdateEntry(entry); } catch { }
                BotLogger.Info(LogCategory.Tg, $"[EvAuthor] tg re-render ok guild={entry.GuildId} event={entry.EventId} msg={entry.TelegramMessageId} master={masterName}");
            }
            else
            {
                BotLogger.Warn(LogCategory.Tg, $"[EvAuthor] tg re-render fail guild={entry.GuildId} event={entry.EventId} msg={entry.TelegramMessageId}: {err}");
            }
        }
    }
}
