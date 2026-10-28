using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot;

namespace RPBot.VtM;

/// <summary>
/// Персистентный журнал автоудалений не-ephemeral ack-сообщений в ЛС.
///
/// <para>Начиная с перехода «в ЛС все ответы — не ephemeral» ack-и кнопок
/// визарда/листа отправляются обычными сообщениями в DM и автоудаляются
/// через <see cref="WizardMessageCleaner"/> через 2-5 секунд. Но очередь
/// cleaner'а лежит в памяти процесса: если бот перезапустился в окне
/// задержки, задача удаления теряется и ack остаётся в ЛС навсегда.</para>
///
/// <para>Журнал пишет {channelId, userId, messageId} в
/// <c>&lt;DataDir&gt;/vtm_wizard/delete_ledger.json</c> при планировании
/// удаления в DM, снимает запись после успешного удаления, а на старте
/// <see cref="SweepPendingOnBootAsync"/> довечистывает всё, что осталось
/// от предыдущего процесса.</para>
///
/// <para>Только DM: в гильдиях ack-и остаются ephemeral и исчезают сами —
/// журналировать их не нужно. Ошибки-экраны визарда чистятся отдельно
/// (PendingErrorMessageIds, персистится вместе с сессией).</para>
/// </summary>
public static class WizardDeleteLedger
{
    private static readonly object Gate = new();
    private static string? _filePath;
    private static List<Entry>? _cache;

    private sealed class Entry
    {
        /// <summary>Id канала (DM-канала), в котором надо удалить.</summary>
        public ulong ch { get; set; }

        /// <summary>Id пользователя — fallback, если DM-канал не в кэше.</summary>
        public ulong uid { get; set; }

        /// <summary>Id сообщения.</summary>
        public ulong mid { get; set; }

        /// <summary>Время планирования (unix-секунды) — для диагностики.</summary>
        public long at { get; set; }
    }

    private static string FilePath()
    {
        if (_filePath != null) return _filePath;
        var dir = Path.Combine(BotConfig.GetDataDirectory(), "vtm_wizard");
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, "delete_ledger.json");
        return _filePath;
    }

    private static List<Entry> Load()
    {
        if (_cache != null) return _cache;
        try
        {
            var path = FilePath();
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                _cache = JsonSerializer.Deserialize<List<Entry>>(json) ?? new List<Entry>();
            }
            else
            {
                _cache = new List<Entry>();
            }
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.System,
                $"[DeleteLedger] Не удалось прочитать журнал удалений: {ex.GetType().Name}: {ex.Message}");
            _cache = new List<Entry>();
        }
        return _cache;
    }

    private static void Save(List<Entry> entries)
    {
        try
        {
            var path = FilePath();
            var json = JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = false });
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, json);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.System,
                $"[DeleteLedger] Не удалось сохранить журнал удалений: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Зарегистрировать планируемое удаление сообщения в DM.</summary>
    public static void Record(ulong channelId, ulong userId, ulong messageId)
    {
        if (channelId == 0 || messageId == 0) return;
        lock (Gate)
        {
            var entries = Load();
            if (entries.Any(e => e.ch == channelId && e.mid == messageId)) return;
            entries.Add(new Entry { ch = channelId, uid = userId, mid = messageId, at = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
            Save(entries);
        }
    }

    /// <summary>Снять запись после успешного удаления.</summary>
    public static void Commit(ulong channelId, ulong messageId)
    {
        if (channelId == 0 || messageId == 0) return;
        lock (Gate)
        {
            var entries = Load();
            var before = entries.Count;
            entries.RemoveAll(e => e.ch == channelId && e.mid == messageId);
            if (entries.Count != before) Save(entries);
        }
    }

    /// <summary>
    /// Довчистка при старте: удалить все сообщения из журнала (их задачи
    /// удаления были потеряны при перезапуске процесса) и очистить файл.
    /// Ждёт подключения шлюза (до 30 c), безопасно игнорирует ошибки.
    /// </summary>
    public static async Task SweepPendingOnBootAsync(IDiscordClient client)
    {
        List<Entry> pending;
        lock (Gate)
        {
            pending = Load().ToList();
        }
        if (pending.Count == 0) return;

        // Ждём Ready: DM-каналы становятся доступны после подключения.
        for (var i = 0; i < 30 && client.ConnectionState != ConnectionState.Connected; i++)
            await Task.Delay(1000).ConfigureAwait(false);

        var done = 0;
        foreach (var e in pending)
        {
            try
            {
                var msg = await TryGetMessageAsync(client, e).ConfigureAwait(false);
                if (msg is IUserMessage um)
                {
                    await um.DeleteAsync().ConfigureAwait(false);
                    done++;
                }
            }
            catch (Exception ex)
            {
                BotLogger.Info(LogCategory.System,
                    $"[DeleteLedger] Довчистка: сообщение {e.mid} в канале {e.ch} не удалено ({ex.GetType().Name}: {ex.Message})");
            }
        }

        lock (Gate)
        {
            // Снимаем только обработанные записи: во время довчистки воркер
            // успевает зарегистрировать новые (живой процесс продолжает работу).
            var entries = Load();
            entries.RemoveAll(e => pending.Any(p => p.ch == e.ch && p.mid == e.mid));
            Save(entries);
        }
        BotLogger.Info(LogCategory.System,
            $"[DeleteLedger] Довчистка после старта: удалено {done}/{pending.Count} не-ephemeral ack-сообщений ЛС.");
    }

    private static async Task<IMessage?> TryGetMessageAsync(IDiscordClient client, Entry e)
    {
        var channel = await client.GetChannelAsync(e.ch).ConfigureAwait(false);
        if (channel is IMessageChannel mc) return await mc.GetMessageAsync(e.mid).ConfigureAwait(false);

        // Канал не в кэше шлюза — пробуем через пользователя.
        var user = await client.GetUserAsync(e.uid).ConfigureAwait(false);
        if (user == null) return null;
        var dm = await user.CreateDMChannelAsync().ConfigureAwait(false);
        return await dm.GetMessageAsync(e.mid).ConfigureAwait(false);
    }
}