using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using RPBot.Util;

namespace RPBot.VtM;

/// <summary>
/// Регистрация одного сообщения «Стол партии» (embed, который строит
/// <see cref="VampireTableEmbed"/> в ответ на /v_table).
/// </summary>
public sealed class PartyTableRef
{
    public ulong ChannelId { get; set; }
    public ulong MessageId { get; set; }
}

/// <summary>
/// Индекс опубликованных сообщений «Стол партии» по гильдии.
///
/// <para>Зачем: таблица строится по ВСЕМ привязанным персонажам гильдии, поэтому
/// она не подпадает под per-character sync (VampireDisplayIndex привязывает
/// сообщения к одному characterId). Раньше откртые в каналах table-embed-ы
/// никогда не обновлялись: только кнопкой «Обновить» или повторным /v_table —
/// при /v_stedit таблица оставалась со старыми значениями (репорт 2026-10-28:
/// после правки точек воли таблица показывала старые числа).</para>
///
/// <para>Файл: <c>&lt;DataRoot&gt;/Data/vtm_tables/table_index_{guildId}.json</c>,
/// список channel/message пар, запись атомарна (SafeJsonIO.WriteAtomicAsync).
/// Регистрируется каждое сообщение /v_table и кнопка «Обновить» на нём;
/// при sync все живые обновляются, MessageNotFound выводит запись из индекса.</para>
/// </summary>
public sealed class VampireTableIndex
{
    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private static readonly JsonSerializerOptions _json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private List<PartyTableRef> _refs = new();

    public VampireTableIndex(ulong guildId)
    {
        if (guildId == 0)
            throw new ArgumentException("guildId обязателен", nameof(guildId));
        var dataDir = BotConfig.GetDataDirectory();
        var dir = Path.Combine(dataDir, "vtm_tables");
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, $"table_index_{guildId}.json");
    }

    public string FilePath => _filePath;

    public async Task LoadAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_filePath)) return;
            try
            {
                var text = await File.ReadAllTextAsync(_filePath, ct).ConfigureAwait(false);
                var loaded = JsonSerializer.Deserialize<List<PartyTableRef>>(text, _json);
                _refs = loaded ?? new List<PartyTableRef>();
            }
            catch
            {
                // Битый JSON — начинаем с пустого списка.
                _refs = new List<PartyTableRef>();
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task SaveCoreAsync(CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(_refs, _json);
        await SafeJsonIO.WriteAtomicAsync(_filePath, json, ct).ConfigureAwait(false);
    }

    /// <summary>Зарегистрировать сообщение table-embed (идемпотентно).</summary>
    public async Task RegisterAsync(ulong channelId, ulong messageId, CancellationToken ct = default)
    {
        if (channelId == 0 || messageId == 0) return;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_refs.Any(r => r.ChannelId == channelId && r.MessageId == messageId)) return;
            _refs.Add(new PartyTableRef { ChannelId = channelId, MessageId = messageId });
            await SaveCoreAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Снэпшот всех зарегистрированных сообщений.</summary>
    public IReadOnlyList<PartyTableRef> GetAll() => _refs.ToList();

    /// <summary>Вывести запись из индекса (сообщение удалено/недоступно).</summary>
    public async Task<bool> UnregisterAsync(ulong channelId, ulong messageId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var before = _refs.Count;
            _refs.RemoveAll(r => r.ChannelId == channelId && r.MessageId == messageId);
            if (_refs.Count == before) return false;
            await SaveCoreAsync(ct).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }
}