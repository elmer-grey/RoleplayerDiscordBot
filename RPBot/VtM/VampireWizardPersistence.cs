using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using RPBot.Util;

namespace RPBot.VtM;

/// <summary>
/// Сохраняет состояние активных сессий визарда (<see cref="VampireWizardSession"/>)
/// на диск в <c>&lt;DataRoot&gt;/Data/vtm_wizard/sessions.json</c>.
/// </summary>
/// <remarks>
/// <para>Сессия визарда живёт в памяти процесса (<see cref="VampireWizardRegistry"/>),
/// но при перезапуске бота или дисконнекте Discord состояние теряется —
/// игрок возвращается к Шагу 1, даже если прошёл половину. Здесь мы
/// переживаем рестарт: после рестарта бот восстанавливает <c>Step</c>,
/// <c>Draft</c> и <c>PendingField</c>, и команда <c>/vampire_create</c>
/// рендерит сохранённый шаг.</para>
/// <para>Что сохраняется: <c>Step</c>, <c>AdvantagesSubStep</c>,
/// <c>Draft</c>, <c>PendingField</c>, <c>DmMessageId</c>, <c>DmChannelId</c>,
/// <c>PendingAskMessageId</c>, индексы/выбранные элементы UI
/// (Attr/Ability/Discipline/Background/Virtue/Mf), шаги каскада freebies,
/// <c>PendingDisciplineRename</c>/<c>PendingBackgroundOp</c>/
/// <c>PendingFinishingBackgroundName</c>, <c>PlayerName</c>.</para>
/// <para>Что НЕ сохраняется: <c>DmChannelCache</c> (не сериализуемый
/// Discord-объект), <c>PendingErrorMessageIds</c> (устаревшие ошибки
/// бессмысленно восстанавливать), <c>Gate</c> (lock-объект).</para>
/// <para>Запись идёт через <see cref="SafeJsonIO.WriteAtomicAsync"/> —
/// при падении процесса прежний файл остаётся валидным.</para>
/// </remarks>
public sealed class VampireWizardPersistence
{
    /// <summary>Сериализуемая проекция <see cref="VampireWizardSession"/>.</summary>
    private sealed class SessionDto
    {
        public ulong GuildId { get; set; }
        public ulong PlayerId { get; set; }
        public string PlayerName { get; set; } = "";
        public VampireWizardStep Step { get; set; }
        public VampireWizardAdvantagesSubStep AdvantagesSubStep { get; set; }
        public VampireCharacter Draft { get; set; } = new();
        public ulong? DmMessageId { get; set; }
        public ulong DmChannelId { get; set; }
        public ulong? StepHelpMessageId { get; set; }
        public VampireWizardStep StepHelpStep { get; set; }
        public VampireWizardAdvantagesSubStep StepHelpSubStep { get; set; }
        public ulong? PendingAskMessageId { get; set; }
        public string? PendingField { get; set; }
        public string? PendingDisciplineRename { get; set; }
        public string? PendingBackgroundOp { get; set; }
        public bool PendingFinishingBackgroundName { get; set; }
        public int AttrPageIndex { get; set; }
        public string? AttrSelected { get; set; }
        public int AbilityGroupIndex { get; set; }
        public string? AbilitySelected { get; set; }
        public string? DisciplineSelected { get; set; }
        public string? BackgroundSelected { get; set; }
        public string? VirtueSelected { get; set; }
        public VampireFreebieCascadeStep FreebieCascadeStep { get; set; }
        public string? FinishingTarget { get; set; }
        public string? FinishingSubgroup { get; set; }
        public string? MfSelectedForRemoval { get; set; }
        public string? MfSelectedKind { get; set; }
        /// <summary>Шаг 5.1: текущий блок каталога ДиН (0 = первый). Блоки по 22 пункта вместо старых cost-бэндов.</summary>
        public int MfPage { get; set; }
        public DateTime SavedAtUtc { get; set; }
    }

    private static readonly JsonSerializerOptions _json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public VampireWizardPersistence()
    {
        var dataDir = BotConfig.GetDataDirectory();
        var wizardDir = Path.Combine(dataDir, "vtm_wizard");
        Directory.CreateDirectory(wizardDir);
        _filePath = Path.Combine(wizardDir, "sessions.json");
    }

    /// <summary>Путь к JSON-файлу. Для диагностики и тестов.</summary>
    public string FilePath => _filePath;

    /// <summary>
    /// Загрузить все сохранённые сессии с диска. Возвращает словарь
    /// <c>(GuildId, PlayerId) → SessionDto</c>. Пустой словарь, если файла нет.
    /// </summary>
    public async Task<Dictionary<(ulong, ulong), VampireWizardSession>> LoadAllAsync(
        CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_filePath)) return new();
            var text = await File.ReadAllTextAsync(_filePath, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text)) return new();
            var dtos = JsonSerializer.Deserialize<List<SessionDto>>(text, _json);
            var result = new Dictionary<(ulong, ulong), VampireWizardSession>();
            if (dtos == null) return result;
            foreach (var dto in dtos)
            {
                var session = DtoToSession(dto);
                if (session == null) continue;
                result[(dto.GuildId, dto.PlayerId)] = session;
            }
            return result;
        }
        catch (JsonException)
        {
            // Битый файл — возвращаем пустой словарь, чтобы бот не упал.
            // Следующий успешный SaveAsync перезапишет файл целиком.
            return new();
        }
    }

    /// <summary>
    /// Сохранить все активные сессии реестра на диск атомарно.
    /// </summary>
    public async Task SaveAllAsync(
        IEnumerable<VampireWizardSession> sessions,
        CancellationToken ct = default)
    {
        var dtos = new List<SessionDto>();
        foreach (var s in sessions)
        {
            dtos.Add(SessionToDto(s));
        }

        var json = JsonSerializer.Serialize(dtos, _json);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await SafeJsonIO.WriteAtomicAsync(_filePath, json, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static SessionDto SessionToDto(VampireWizardSession s)
    {
        return new SessionDto
        {
            GuildId = s.GuildId,
            PlayerId = s.PlayerId,
            PlayerName = s.PlayerName ?? "",
            Step = s.Step,
            AdvantagesSubStep = s.AdvantagesSubStep,
            Draft = s.Draft ?? new VampireCharacter(),
            DmMessageId = s.DmMessageId,
            DmChannelId = s.DmChannelId,
            StepHelpMessageId = s.StepHelpMessageId,
            StepHelpStep = s.StepHelpStep,
            StepHelpSubStep = s.StepHelpSubStep,
            PendingAskMessageId = s.PendingAskMessageId,
            PendingField = s.PendingField,
            PendingDisciplineRename = s.PendingDisciplineRename,
            PendingBackgroundOp = s.PendingBackgroundOp,
            PendingFinishingBackgroundName = s.PendingFinishingBackgroundName,
            AttrPageIndex = s.AttrPageIndex,
            AttrSelected = s.AttrSelected,
            AbilityGroupIndex = s.AbilityGroupIndex,
            AbilitySelected = s.AbilitySelected,
            DisciplineSelected = s.DisciplineSelected,
            BackgroundSelected = s.BackgroundSelected,
            VirtueSelected = s.VirtueSelected,
            FreebieCascadeStep = s.FreebieCascadeStep,
            FinishingTarget = s.FinishingTarget?.ToString(),
            FinishingSubgroup = s.FinishingSubgroup,
            MfSelectedForRemoval = s.MfSelectedForRemoval,
            MfSelectedKind = s.MfSelectedKind?.ToString(),
            MfPage = s.MfPage,
            SavedAtUtc = DateTime.UtcNow,
        };
    }

    private static VampireWizardSession? DtoToSession(SessionDto dto)
    {
        if (dto == null) return null;
        if (dto.GuildId == 0 || dto.PlayerId == 0) return null;

        VampireFinishingResolver.FreebieTarget? finishingTarget = null;
        if (!string.IsNullOrEmpty(dto.FinishingTarget) &&
            Enum.TryParse<VampireFinishingResolver.FreebieTarget>(dto.FinishingTarget, out var ft))
        {
            finishingTarget = ft;
        }

        VampireMfKind? mfKind = null;
        if (!string.IsNullOrEmpty(dto.MfSelectedKind) &&
            Enum.TryParse<VampireMfKind>(dto.MfSelectedKind, out var mk))
        {
            mfKind = mk;
        }

        return new VampireWizardSession
        {
            GuildId = dto.GuildId,
            PlayerId = dto.PlayerId,
            PlayerName = dto.PlayerName ?? "",
            Step = dto.Step,
            AdvantagesSubStep = dto.AdvantagesSubStep,
            Draft = dto.Draft ?? new VampireCharacter(),
            DmMessageId = dto.DmMessageId,
            DmChannelId = dto.DmChannelId,
            StepHelpMessageId = dto.StepHelpMessageId,
            StepHelpStep = dto.StepHelpStep,
            StepHelpSubStep = dto.StepHelpSubStep,
            PendingAskMessageId = dto.PendingAskMessageId,
            PendingField = dto.PendingField,
            PendingDisciplineRename = dto.PendingDisciplineRename,
            PendingBackgroundOp = dto.PendingBackgroundOp,
            PendingFinishingBackgroundName = dto.PendingFinishingBackgroundName,
            AttrPageIndex = dto.AttrPageIndex,
            AttrSelected = dto.AttrSelected,
            AbilityGroupIndex = dto.AbilityGroupIndex,
            AbilitySelected = dto.AbilitySelected,
            DisciplineSelected = dto.DisciplineSelected,
            BackgroundSelected = dto.BackgroundSelected,
            VirtueSelected = dto.VirtueSelected,
            FreebieCascadeStep = dto.FreebieCascadeStep,
            FinishingTarget = finishingTarget,
            FinishingSubgroup = dto.FinishingSubgroup,
            MfSelectedForRemoval = dto.MfSelectedForRemoval,
            MfSelectedKind = mfKind,
            MfPage = dto.MfPage,
        };
    }
}
