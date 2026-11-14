using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot.SlashModules;

/// <summary>
/// Slash-команда «бросок кубов VtM V20».
/// <para>Формат (по правилам из <c>rules-source/v20_pages270-320.txt</c> стр. 1889-1900):
/// «пул проверки равен сумме показателей одной из своих характеристик и одной
/// из своих способностей».</para>
/// <para>Дисциплина (Стремительность, Стойкость и т.п.) увеличивает пул, если
/// используется в соответствующей проверке (см. v20_p280-320.txt стр. 744-747).</para>
/// <para>Специализация: каждая «10» = 2 успеха (стр. 1899).</para>
/// <para>Без навыка: пул = одна характеристика, сложность +1 (стр. 1915-1919).</para>
/// </summary>
/// <remarks>
/// <para>Команда: <c>/v_roll характеристика:[Choice] [навык:[Choice]] [дисциплина:[Choice]] [бонус:int] [сложность:int] [ярлык:str]</c>.</para>
/// <para>Discord Choice поддерживает максимум 25 элементов, поэтому все Choice
/// отмечены <c>WithAutocomplete(true)</c>. Реальные подсказки (свыше 25) приходят
/// через обработчик <see cref="VampireRollAutocompleteHandler"/>.</para>
/// </remarks>
public sealed class VampireRollSlashModule : ISlashCommandModule
{
    public string Name => "v_roll";

    public IReadOnlyCollection<string> CommandNames { get; } = new[]
    {
        "v_roll",
        "v_stroll",
        "v_stpreset",
    };

    public IReadOnlyList<SlashCommandBuilder> Register()
    {
        // Discord ограничивает Choice 25 элементами на опцию, поэтому
        // все текстовые опции (характеристика / навык / дисциплина)
        // помечены WithAutocomplete(true) и обслуживаются через
        // VampireRollAutocompleteHandler, подключённый к
        // DiscordSocketClient.AutocompleteExecuted в Program.cs.
        return new List<SlashCommandBuilder>
        {
            new SlashCommandBuilder()
                .WithName("v_roll")
                .WithDescription(
                    "Бросить кубы VtM: характеристика + навык, штраф здоровья учитывается.")
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("характеристика")
                    .WithDescription(
                        "Сила, Ловкость, Выносливость, Обаяние, Манипуляция, " +
                        "Восприятие, Интеллект или Смекалка.")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(true)
                    .WithAutocomplete(true))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("навык")
                    .WithDescription(
                        "Способность из листа. Без навыка — пул = одна характеристика.")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(false)
                    .WithAutocomplete(true))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("специализация")
                    .WithDescription(
                        "Специализация V20: «10» удваивается. " +
                        "Подставится из листа или введи свою.")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(false)
                    .WithAutocomplete(true))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("дисциплина")
                    .WithDescription(
                        "Дисциплина, увеличивающая пул. Уровень берётся из листа.")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(false)
                    .WithAutocomplete(true))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("модификатор")
                    .WithDescription(
                        "Боевой модификатор атаки (V20 стр. 293-294): фланг, тыл и т.п.")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(false)
                    .WithAutocomplete(true))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("броня")
                    .WithDescription(
                        "Класс брони V20: неудобство применяется к проверкам Ловкости. " +
                        "Защита учитывается в /v_soak.")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(false)
                    .WithAutocomplete(true))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("бонус")
                    .WithDescription(
                        "Доп. d10 (например, +2 благоприятные, -1 травма). По умолчанию 0.")
                    .WithType(ApplicationCommandOptionType.Integer)
                    .WithRequired(false)
                    .AddChoice("-5", -5L)
                    .AddChoice("-3", -3L)
                    .AddChoice("-2", -2L)
                    .AddChoice("-1", -1L)
                    .AddChoice("0", 0L)
                    .AddChoice("1", 1L)
                    .AddChoice("2", 2L)
                    .AddChoice("3", 3L)
                    .AddChoice("5", 5L))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("сложность")
                    .WithDescription(
                        "Сложность проверки (2..10). По умолчанию 6 — стандартная.")
                    .WithType(ApplicationCommandOptionType.Integer)
                    .WithRequired(false)
                    .AddChoice("2", 2L)
                    .AddChoice("3", 3L)
                    .AddChoice("4", 4L)
                    .AddChoice("5", 5L)
                    .AddChoice("6", 6L)
                    .AddChoice("7", 7L)
                    .AddChoice("8", 8L)
                    .AddChoice("9", 9L)
                    .AddChoice("10", 10L))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("ярлык")
                    .WithDescription("Свободная подпись (например, «Подкрасться»).")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(false)),

            // /v_stroll — быстрый бросок рассказчика (блок A ST-инструментария):
            // пул N d10 безо всякой привязки к персонажу. Подсчёт — тот же гибрид
            // v2 (эталон files/hybrid-roll-v20v5-v2.md); голод по умолчанию
            // выключен — у NPC и «служебных» проверок его нет. Пресет (блок B)
            // подставляет значения пул/голод/сложность/спец/ярлык; явные опции
            // перекрывают пресет.
            new SlashCommandBuilder()
                .WithName("v_stroll")
                .WithDescription(
                    "Быстрый бросок рассказчика: N d10 без персонажа (гибрид V20+V5).")
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("пресет")
                    .WithDescription(
                        "Заготовка пул/голод/сложность/спец/ярлык. Явные опции важнее. Список — /v_stpreset.")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(false)
                    .WithAutocomplete(true))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("пул")
                    .WithDescription(
                        "Сколько d10 кинуть (1..30). Можно не указывать, если выбран пресет.")
                    .WithType(ApplicationCommandOptionType.Integer)
                    .WithRequired(false))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("голод")
                    .WithDescription(
                        "Кубы голода V5 из пула (0..5). 0 — без голода и кровавых пометок.")
                    .WithType(ApplicationCommandOptionType.Integer)
                    .WithRequired(false))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("сложность")
                    .WithDescription(
                        "Сложность проверки (2..10), по умолчанию 6 — для контекста.")
                    .WithType(ApplicationCommandOptionType.Integer)
                    .WithRequired(false)
                    .AddChoice("2", 2L)
                    .AddChoice("3", 3L)
                    .AddChoice("4", 4L)
                    .AddChoice("5", 5L)
                    .AddChoice("6", 6L)
                    .AddChoice("7", 7L)
                    .AddChoice("8", 8L)
                    .AddChoice("9", 9L)
                    .AddChoice("10", 10L))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("специализация")
                    .WithDescription("Специализация V20: каждая «10» даёт +1 успех.")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(false))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("количество")
                    .WithDescription(
                        "Масс-бросок для толпы NPC: сколько раз кинуть (1..20).")
                    .WithType(ApplicationCommandOptionType.Integer)
                    .WithRequired(false))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("ярлык")
                    .WithDescription("Свободная подпись (например, «Толпа разбегается»).")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(false))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("эфемерно")
                    .WithDescription("Не публиковать в канал, показать только вам (по умолчанию нет).")
                    .WithType(ApplicationCommandOptionType.Boolean)
                    .WithRequired(false)),

            // /v_stpreset — управление пресетами быстрого броска (блок B
            // ST-инструментария): добавить/показать/удалить заготовки
            // пул/голод/сложность/спец/ярлык для /v_stroll. Пресеты
            // общие на сервере, без проверок прав (решение владельца).
            new SlashCommandBuilder()
                .WithName("v_stpreset")
                .WithDescription(
                    "Пресеты быстрого броска: заготовки пул/голод/сложность/спец/ярлык для /v_stroll.")
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("действие")
                    .WithDescription("Что сделать с пресетами.")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(true)
                    .AddChoice("добавить/обновить", "add")
                    .AddChoice("список", "list")
                    .AddChoice("удалить", "del"))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("имя")
                    .WithDescription(
                        "Имя пресета (например, «Взлом двери»). Для списка — фильтр по подстроке.")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(false))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("пул")
                    .WithDescription("Сколько d10 (1..30). Обязательно для «добавить/обновить».")
                    .WithType(ApplicationCommandOptionType.Integer)
                    .WithRequired(false))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("голод")
                    .WithDescription(
                        "Кубы голода V5 из пула (0..5). Если не указано — 0 (без голода).")
                    .WithType(ApplicationCommandOptionType.Integer)
                    .WithRequired(false))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("сложность")
                    .WithDescription(
                        "Сложность проверки (2..10). Если не указана — 6 (стандартная).")
                    .WithType(ApplicationCommandOptionType.Integer)
                    .WithRequired(false))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("специализация")
                    .WithDescription("Специализация V20: каждая «10» даёт +1 успех.")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(false))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("ярлык")
                    .WithDescription("Свободная подпись броска (например, «Погоня»).")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(false))
        };
    }

    public async Task<bool> DispatchAsync(SocketSlashCommand command)
    {
        try
        {
            return command.Data.Name switch
            {
                "v_roll" => await HandleRollAsync(command),
                "v_stroll" => await HandleStrollAsync(command),
                "v_stpreset" => await HandleStPresetAsync(command),
                _ => await UnknownAsync(command),
            };
        }
        catch (Discord.Net.HttpException dex)
            when (dex.HttpCode == System.Net.HttpStatusCode.NotFound
                  || dex.HttpCode == System.Net.HttpStatusCode.BadRequest)
        {
            // Токен/форма уже истёк — Discord не примет ответ. Не роняем цепочку.
            return true;
        }
    }

    // ──────────────────────────────────────────────────────────────────
    //  /v_stroll — быстрый бросок рассказчика (блок A ST-инструментария)
    // ──────────────────────────────────────────────────────────────────

    /// <summary>Верхняя граница масс-броска (сколько проверок за один вызов).</summary>
    private const int StrollMaxRolls = 20;

    private async Task<bool> HandleStrollAsync(SocketSlashCommand command)
    {
        // Гейт: любой канал сервера, не DM - как у /v_roll.
        if (!await VampireRollChannelPublisher.GateSlashChannelAsync(command))
            return true;

        var poolGiven = TryGetInt(command, "пул", out var pool);
        var hungerGiven = TryGetInt(command, "голод", out var hunger);
        var difficultyGiven = TryGetInt(command, "сложность", out var difficulty);
        TryGetInt(command, "количество", out var count);
        if (count == 0) count = 1;
        var spec = TryGetString(command, "специализация")?.Trim();
        var label = TryGetString(command, "ярлык")?.Trim();
        var presetName = TryGetString(command, "пресет")?.Trim();
        // Опция «эфемерно» (запрос владельца 2026-11-11): ответ виден только
        // вызывающему, публикация в канал не выполняется.
        var ephemeralOpt = command.Data.Options.FirstOrDefault(o => o.Name == "эфемерно");
        var ephemeral = ephemeralOpt?.Value is bool b && b;

        // Пресет (блок B): не указанные явно опции берутся из заготовки.
        // Явные опции пользователя всегда перекрывают пресет.
        StPreset? preset = null;
        if (!string.IsNullOrEmpty(presetName))
        {
            if (!command.GuildId.HasValue)
            {
                await command.RespondAsync(
                    "Пресеты хранятся на сервере — в ЛС используйте опции напрямую.",
                    ephemeral: true);
                return true;
            }
            var presetStore = new VampireStPresetIndex(command.GuildId.Value);
            await presetStore.LoadAsync();
            preset = presetStore.Get(presetName);
            if (preset == null)
            {
                await command.RespondAsync(
                    $"Пресет «{presetName}» не найден. " +
                    "Список: /v_stpreset, действие «список».",
                    ephemeral: true);
                return true;
            }
            if (!poolGiven) pool = preset.Pool;
            if (!hungerGiven) hunger = preset.Hunger;
            if (!difficultyGiven) difficulty = preset.Difficulty;
            if (string.IsNullOrEmpty(spec)) spec = preset.Specialization;
            if (string.IsNullOrEmpty(label)) label = preset.Label;
        }

        if (difficulty == 0) difficulty = 6;

        BotLogger.Info(LogCategory.System,
            $"[v_stroll][INPUT] user={command.User.Id} guild={command.GuildId} " +
            $"пул={pool} голод={hunger} сложность={difficulty} количество={count} " +
            $"спец='{spec}' ярлык='{label}' пресет='{preset?.Name ?? "-"}'");

        if (pool < 1 || pool > VampireDicePool.MaxTotalDice)
        {
            await command.RespondAsync(
                $"Пул должен быть в диапазоне 1..{VampireDicePool.MaxTotalDice}.",
                ephemeral: true);
            return true;
        }
        if (hunger < 0 || hunger > VampireDicePool.MaxHunger)
        {
            await command.RespondAsync(
                $"Голод должен быть в диапазоне 0..{VampireDicePool.MaxHunger}.",
                ephemeral: true);
            return true;
        }
        if (hunger > pool)
        {
            // Кламп по решению владельца (2026-11-02): голод не отвергает
            // бросок, а ограничивается размером пула — все кубы пула
            // становятся голодными.
            hunger = pool;
        }
        if (count < 1 || count > StrollMaxRolls)
        {
            await command.RespondAsync(
                $"Количество бросков должно быть в диапазоне 1..{StrollMaxRolls}.",
                ephemeral: true);
            return true;
        }

        // Каждая проверка считается независимо по эталону v2 (сверялись с
        // files/hybrid-roll-v20v5-v2.md): V5-разбиение пула (RollV5) +
        // гибридный подсчёт с отменой «1», специализацией и V20-ступенями.
        // При количестве > 1 (толпа) каждая строка — отдельная проверка.
        var rolls = new List<(V5RollResult Result, HybridRollResult Hybrid)>(count);
        for (var i = 0; i < count; i++)
        {
            var result = VampireDicePool.RollV5(
                pool, hunger, new SystemRandomAdapter());
            var hybrid = VampireDicePool.EvaluateHybrid(
                result.RegularDice ?? Array.Empty<int>(),
                result.HungerDice ?? Array.Empty<int>(),
                spec);
            rolls.Add((result, hybrid));
        }

        BotLogger.Info(LogCategory.System,
            $"[v_stroll][ROLLED] user={command.User.Id} бросков={count} " +
            $"пул={pool} голод={hunger} " +
            $"итоги=[{string.Join(",", rolls.Select(r => r.Hybrid.Total))}] " +
            $"исходы=[{string.Join(",", rolls.Select(r => r.Hybrid.Outcome))}]");

        // PNG: одиночный бросок — горизонтальная полоса; толпа — вертикальная
        // раскладка, по строке на бросок (картинки вместо текстовых значений,
        // решение владельца 2026-11-02).
        var strip = count == 1
            ? VampireDiceImageProvider.BuildStrip(
                rolls[0].Result.RegularDice ?? Array.Empty<int>(),
                rolls[0].Result.HungerDice ?? Array.Empty<int>())
            : BuildStrollRowsStrip(rolls);

        var eb = BuildStrollEmbed(rolls, pool, hunger, difficulty, spec, label, strip != null);

        // Опция «эфемерно»: отвечаем только вызывающему, без defer/публикации.
        // Картинка кубов прикладывается к ephemeral-ответу — так же, как в
        // soak-модуле (VampireSoakCommands, паттерн RespondWithFileAsync).
        if (ephemeral)
        {
            try
            {
                if (strip is FileAttachment ephemeralStrip)
                    await command.RespondWithFileAsync(
                        ephemeralStrip, embed: eb, ephemeral: true);
                else
                    await command.RespondAsync(embed: eb, ephemeral: true);
                BotLogger.Info(LogCategory.System,
                    $"[v_stroll][EPHEMERAL] user={command.User.Id} бросков={count} " +
                    $"итог={rolls[0].Hybrid.Total} исход={rolls[0].Hybrid.Outcome}");
            }
            catch (Discord.Net.HttpException dex)
                when (dex.HttpCode == System.Net.HttpStatusCode.NotFound)
            {
                BotLogger.Warn(LogCategory.System,
                    $"[v_stroll][EPHEMERAL] user={command.User.Id} — токен истёк, ответ не ушёл.");
            }
            return true;
        }

        // Публичный defer строго перед публикацией (как в /v_roll):
        // REST multipart — самая долгая часть пути, её защищает 3-секундное окно.
        try
        {
            await command.DeferAsync();
        }
        catch (Discord.Net.HttpException dex)
            when (dex.HttpCode == System.Net.HttpStatusCode.NotFound)
        {
            // Токен истёк — PublishAsync вернёт null и залогирует.
        }

        var images = new List<FileAttachment>();
        if (strip is FileAttachment stripFile) images.Add(stripFile);

        var botMessage = await VampireRollChannelPublisher.PublishAsync(
            command, eb, null, images);
        if (botMessage == null)
        {
            BotLogger.Warn(LogCategory.System,
                $"[v_stroll][PUBLISH] user={command.User.Id} — PublishAsync вернул null");
            return true;
        }

        BotLogger.Info(LogCategory.System,
            $"[v_stroll][SENT] user={command.User.Id} botMessageId={botMessage.Id} " +
            $"channel={botMessage.Channel.Id} бросков={count} " +
            $"итоги=[{string.Join(",", rolls.Select(r => r.Hybrid.Total))}]");

        return true;
    }

    /// <summary>
    /// Embed быстрого (или массового) броска рассказчика. Формат общий с
    /// /v_roll: картинка кубов сверху (одиночный бросок), разъяснение
    /// снизу через <see cref="VampireRollOutcomeFormatter.OutcomeLines"/>.
    /// </summary>
    private static Embed BuildStrollEmbed(
        List<(V5RollResult Result, HybridRollResult Hybrid)> rolls,
        int pool, int hunger, int difficulty, string? spec, string? label,
        bool hasStrip)
    {
        var eb = new EmbedBuilder { Color = new Color(0xC41E3A) };

        if (hasStrip)
            eb.WithImageUrl("attachment://v_roll_strip.png");

        if (!string.IsNullOrWhiteSpace(label))
            eb.AddField("\u200bПодпись", label, inline: false);

        var poolLines = new List<string>
        {
            $"**{pool}** d10" +
            (hunger > 0
                ? $" (обычных {pool - hunger}, голода {hunger})"
                : " (без голода)"),
        };
        if (hunger > 0)
            poolLines.Add("Голод: V5-разбиение пула, возможны кровавые пометки");
        if (!string.IsNullOrWhiteSpace(spec))
            poolLines.Add($"Специализация: «{spec}» — каждая «10» даёт +1 успех");
        eb.AddField("Пул", string.Join("\n", poolLines), inline: false);

        if (rolls.Count == 1)
        {
            var outcome = VampireRollOutcomeFormatter.OutcomeLines(rolls[0].Hybrid, difficulty);
            eb.AddField("Итог", string.Join("\n", outcome), inline: false);
            eb.Footer = new EmbedFooterBuilder
            {
                Text = "Быстрый бросок рассказчика (/v_stroll) — без переброса.",
            };
        }
        else
        {
            var listText = $"Сложность: **{difficulty}**\n" + BuildStrollRollList(rolls);
            eb.AddField("Итог по броскам", listText, inline: false);

            var wins = rolls.Count(r => IsStrollSuccess(r.Hybrid.Outcome));
            var messy = rolls.Count(r => r.Hybrid.Outcome == HybridOutcome.MessyTriumph);
            var fails = rolls.Count(r => r.Hybrid.Outcome == HybridOutcome.Failure);
            var botches = rolls.Count(r => r.Hybrid.Outcome == HybridOutcome.Botch);
            var summary =
                $"Бросков: **{rolls.Count}** | ✅ успешных: **{wins}** | " +
                $"❌ неудач: **{fails}** | ⚫ провалов: **{botches}**";
            if (messy > 0)
                summary += $"\n🩸 Кровавых триумфов: {messy}";
            eb.AddField("Сводка", summary, inline: false);
            eb.Footer = new EmbedFooterBuilder
            {
                Text = $"Масс-бросок рассказчика (/v_stroll): {rolls.Count} проверок по одному пулу.",
            };
        }

        return eb.Build();
    }

    private static string ShortStrollOutcome(HybridOutcome outcome) => outcome switch
    {
        HybridOutcome.MessyTriumph => "🩸 Кровавый триумф",
        HybridOutcome.MessyFailure => "🩸 Кровавый провал",
        HybridOutcome.Botch => "⚫ Провал",
        HybridOutcome.Failure => "❌ Неудача",
        HybridOutcome.Conditional => "✅ Условный",
        HybridOutcome.Moderate => "✅ Умеренный",
        HybridOutcome.Unconditional => "✅ Безусловный",
        HybridOutcome.Exceptional => "✅ Исключительный",
        HybridOutcome.Phenomenal => "✅ Феноменальный",
        _ => outcome.ToString(),
    };

    private static bool IsStrollSuccess(HybridOutcome outcome) =>
        outcome is HybridOutcome.Conditional or HybridOutcome.Moderate
            or HybridOutcome.Unconditional or HybridOutcome.Exceptional
            or HybridOutcome.Phenomenal or HybridOutcome.MessyTriumph;

    private static FileAttachment? BuildStrollRowsStrip(
        List<(V5RollResult Result, HybridRollResult Hybrid)> rolls)
    {
        var rows = new List<(IReadOnlyList<int> Regular, IReadOnlyList<int> Hunger)>(rolls.Count);
        foreach (var (result, _) in rolls)
        {
            rows.Add((result.RegularDice ?? Array.Empty<int>(),
                      result.HungerDice ?? Array.Empty<int>()));
        }
        return VampireDiceImageProvider.BuildStripRows(rows);
    }

    private static string BuildStrollRollList(
        List<(V5RollResult Result, HybridRollResult Hybrid)> rolls)
    {
        // Значения кубов не печатаются — они видны на картинке-стрипе
        // (BuildStrollRowsStrip); список держит только итоги и исходы.
        var lines = new List<string>(rolls.Count);
        for (var i = 0; i < rolls.Count; i++)
        {
            var (_, hybrid) = rolls[i];
            lines.Add($"#{i + 1} → {hybrid.Total}: {ShortStrollOutcome(hybrid.Outcome)}");
        }
        return string.Join("\n", lines);
    }

    // ──────────────────────────────────────────────────────────────────
    //  /v_stpreset — пресеты быстрого броска (блок B ST-инструментария)
    // ──────────────────────────────────────────────────────────────────

    /// <summary>Ограничение длины имени пресета (чтобы list читался).</summary>
    private const int StPresetNameLimit = 64;

    /// <summary>Сколько пресетов показывать в «список» без обреза.</summary>
    private const int StPresetListLimit = 25;

    private async Task<bool> HandleStPresetAsync(SocketSlashCommand command)
    {
        // Пресеты хранятся в файле гильдии — вне сервера им некуда записаться.
        if (!command.GuildId.HasValue)
        {
            await command.RespondAsync(
                "Пресеты быстрых бросков хранятся на сервере. Вызови команду в канале.",
                ephemeral: true);
            return true;
        }

        var action = TryGetString(command, "действие") ?? "list";
        var name = TryGetString(command, "имя")?.Trim() ?? "";

        var store = new VampireStPresetIndex(command.GuildId.Value);
        await store.LoadAsync();

        switch (action)
        {
            case "add":
                {
                    if (string.IsNullOrEmpty(name))
                    {
                        await command.RespondAsync(
                            "Укажи имя пресета (опция «имя»).",
                            ephemeral: true);
                        return true;
                    }
                    if (name.Length > StPresetNameLimit)
                    {
                        await command.RespondAsync(
                            $"Имя пресета не длиннее {StPresetNameLimit} символов.",
                            ephemeral: true);
                        return true;
                    }

                    var poolGiven = TryGetInt(command, "пул", out var pool);
                    if (!poolGiven)
                    {
                        await command.RespondAsync(
                            "Для добавления пресета укажи пул (опция «пул», 1..30).",
                            ephemeral: true);
                        return true;
                    }
                    TryGetInt(command, "голод", out var hunger);
                    TryGetInt(command, "сложность", out var difficulty);
                    if (difficulty == 0) difficulty = 6;
                    var spec = TryGetString(command, "специализация")?.Trim() ?? "";
                    var label = TryGetString(command, "ярлык")?.Trim() ?? "";

                    if (pool < 1 || pool > VampireDicePool.MaxTotalDice)
                    {
                        await command.RespondAsync(
                            $"Пул должен быть в диапазоне 1..{VampireDicePool.MaxTotalDice}.",
                            ephemeral: true);
                        return true;
                    }
                    if (hunger < 0 || hunger > VampireDicePool.MaxHunger)
                    {
                        await command.RespondAsync(
                            $"Голод должен быть в диапазоне 0..{VampireDicePool.MaxHunger}.",
                            ephemeral: true);
                        return true;
                    }
                    if (hunger > pool)
                    {
                        await command.RespondAsync(
                            $"Голод ({hunger}) не может превышать пул ({pool}).",
                            ephemeral: true);
                        return true;
                    }
                    if (difficulty < 2 || difficulty > 10)
                    {
                        await command.RespondAsync(
                            "Сложность должна быть в диапазоне 2..10.",
                            ephemeral: true);
                        return true;
                    }
                    if (spec.Length > 100 || label.Length > 100)
                    {
                        await command.RespondAsync(
                            "Специализация и ярлык — не длиннее 100 символов каждый.",
                            ephemeral: true);
                        return true;
                    }

                    await store.AddAsync(new StPreset
                    {
                        Name = name,
                        Pool = pool,
                        Hunger = hunger,
                        Difficulty = difficulty,
                        Specialization = spec,
                        Label = label,
                    });

                    BotLogger.Info(LogCategory.System,
                        $"[v_stpreset][SAVED] user={command.User.Id} " +
                        $"guild={command.GuildId} имя='{name}' пул={pool} голод={hunger} " +
                        $"сложность={difficulty} спец='{spec}' ярлык='{label}'");

                    var parts = $"пул **{pool}**";
                    parts += hunger > 0 ? $" (голод **{hunger}**)" : " (без голода)";
                    parts += $", сложность **{difficulty}**";
                    if (spec.Length > 0) parts += $", спец «{spec}»";
                    if (label.Length > 0) parts += $", ярлык «{label}»";
                    await command.RespondAsync(
                        $"Пресет «{name}» сохранён: {parts}. " +
                        $"Вызов: /v_stroll, пресет: \"{name}\".",
                        ephemeral: true);
                    return true;
                }

            case "del":
                {
                    if (string.IsNullOrEmpty(name))
                    {
                        await command.RespondAsync(
                            "Укажи имя пресета для удаления (опция «имя»).",
                            ephemeral: true);
                        return true;
                    }
                    var removed = await store.DeleteAsync(name);
                    if (!removed)
                    {
                        await command.RespondAsync(
                            $"Пресет «{name}» не найден. Список: действие «список».",
                            ephemeral: true);
                        return true;
                    }
                    BotLogger.Info(LogCategory.System,
                        $"[v_stpreset][DELETED] user={command.User.Id} " +
                        $"guild={command.GuildId} имя='{name}'");
                    await command.RespondAsync(
                        $"Пресет «{name}» удалён.", ephemeral: true);
                    return true;
                }

            default:
                {
                    var all = store.GetAll();
                    var filtered = all.Values
                        .Where(p => string.IsNullOrEmpty(name)
                                    || p.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
                        .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    if (filtered.Count == 0)
                    {
                        await command.RespondAsync(
                            string.IsNullOrEmpty(name)
                                ? "Пресетов пока нет. Добавь: действие «добавить/обновить», " +
                                  "имя и пул; остальные опции — по вкусу."
                                : $"Ни один пресет не подходит под фильтр «{name}».",
                            ephemeral: true);
                        return true;
                    }

                    var lines = filtered
                        .Take(StPresetListLimit)
                        .Select(FormatStPresetLine)
                        .ToList();
                    if (filtered.Count > StPresetListLimit)
                        lines.Add($"…и ещё {filtered.Count - StPresetListLimit} — уточни фильтром (опция «имя»).");

                    await command.RespondAsync(
                        $"Пресеты быстрого броска ({filtered.Count}):\n" + string.Join("\n", lines),
                        ephemeral: true);
                    return true;
                }
        }
    }

    /// <summary>Одна строка списка пресетов: имя — пул (голод), сложность, спец, ярлык.</summary>
    private static string FormatStPresetLine(StPreset p)
    {
        var line = $"**{p.Name}** — пул {p.Pool}";
        line += p.Hunger > 0 ? $" (голод {p.Hunger})" : " (без голода)";
        line += $", сложность {p.Difficulty}";
        if (!string.IsNullOrEmpty(p.Specialization)) line += $", спец «{p.Specialization}»";
        if (!string.IsNullOrEmpty(p.Label)) line += $", ярлык «{p.Label}»";
        return line;
    }

    // ──────────────────────────────────────────────────────────────────
    //  /v_roll
    // ──────────────────────────────────────────────────────────────────

    private async Task<bool> HandleRollAsync(SocketSlashCommand command)
    {
        // Бросок можно выполнить в любом канале сервера (пост — в канале
        // вызова); DM запрещён — модуль серверный. Гейт это и проверяет.
        if (!await VampireRollChannelPublisher.GateSlashChannelAsync(command))
            return true;

        // ── Диагностика: фиксируем ввод, чтобы можно было сверить
        // «что прислал юзер → что посчитали → что отправили».
        var inputCharacteristic = TryGetString(command, "характеристика");
        var inputAbility = TryGetString(command, "навык");
        var inputDiscipline = TryGetString(command, "дисциплина");
        var inputSpecRaw = TryGetString(command, "специализация");
        TryGetInt(command, "бонус", out var inputBonus);
        TryGetInt(command, "сложность", out var inputDifficulty);
        if (inputDifficulty == 0) inputDifficulty = 6;
        var inputLabel = TryGetString(command, "ярлык");
        var inputModifier = TryGetString(command, "модификатор");
        var inputArmor = TryGetString(command, "броня");
        BotLogger.Info(LogCategory.System,
            $"[v_roll][INPUT] user={command.User.Id} guild={command.GuildId} " +
            $"характеристика='{inputCharacteristic}' навык='{inputAbility}' " +
            $"дисциплина='{inputDiscipline}' спец='{inputSpecRaw}' " +
            $"бонус={inputBonus} сложность={inputDifficulty} ярлык='{inputLabel}' " +
            $"модификатор='{inputModifier}' броня='{inputArmor}'");

        var characteristic = inputCharacteristic;
        if (string.IsNullOrWhiteSpace(characteristic))
        {
            await command.RespondAsync("Укажи характеристику.", ephemeral: true);
            return true;
        }
        characteristic = characteristic.Trim();

        var ability = TryGetString(command, "навык")?.Trim();
        var discipline = TryGetString(command, "дисциплина")?.Trim();
        var combatModifier = TryGetString(command, "модификатор")?.Trim();
        var armor = TryGetString(command, "броня")?.Trim();
        var (adHocSpecialization, specSheetKey) = ResolveSpecializationWithKey(
            TryGetString(command, "специализация")?.Trim());
        TryGetInt(command, "бонус", out var bonus);
        TryGetInt(command, "сложность", out var difficulty);
        if (difficulty == 0) difficulty = 6;
        var label = TryGetString(command, "ярлык");

        var registry = RollContext.Registry;
        if (registry == null)
        {
            await command.RespondAsync(
                "Бросок VtM временно недоступен: реестр не инициализирован.",
                ephemeral: true);
            return true;
        }
        var activeLookup = RollContext.ActiveCharacterLookup;
        if (activeLookup == null || !command.GuildId.HasValue)
        {
            await command.RespondAsync(
                "Бросок по листу работает только на сервере и требует активного чарника. " +
                "Сначала используй /v_bind в канале.",
                ephemeral: true);
            return true;
        }

        var active = await activeLookup(command.GuildId.Value, command.User.Id);
        if (active == null)
        {
            await command.RespondAsync(
                "Не нашёл активного персонажа. Используй /v_bind на сервере.",
                ephemeral: true);
            return true;
        }

        // П.8 фидбека: специализация должна соотноситься с выбранными в команде
        // характеристикой/навыком. Несоответствие — отказ с причиной ДО BuildPool.
        var specError = ValidateSpecialization(
            adHocSpecialization, specSheetKey, ability, characteristic, active.Character);
        if (specError != null)
        {
            await command.RespondAsync(specError, ephemeral: true);
            return true;
        }

        RollContext.BuildResult build;
        try
        {
            build = RollContext.BuildPool(
                character: active.Character,
                characteristicName: characteristic,
                abilityName: ability,
                disciplineName: discipline,
                bonusDice: bonus,
                difficulty: difficulty,
                adHocSpecialization: adHocSpecialization,
                combatModifierKey: combatModifier,
                armorKey: armor);
        }
        catch (ArgumentException ex)
        {
            await command.RespondAsync($"Ошибка пула: {ex.Message}", ephemeral: true);
            return true;
        }

        if (build.PoolSize < 1)
        {
            await command.RespondAsync(
                "Итоговый пул < 1 — бросок не нужен.",
                ephemeral: true);
            return true;
        }
        if (build.PoolSize > VampireDicePool.MaxTotalDice)
        {
            await command.RespondAsync(
                $"Итоговый пул {build.PoolSize} превышает максимум " +
                $"{VampireDicePool.MaxTotalDice}.",
                ephemeral: true);
            return true;
        }
        if (build.Hunger < 0 || build.Hunger > VampireDicePool.MaxHunger)
        {
            await command.RespondAsync(
                $"Голод персонажа ({build.Hunger}) вне диапазона 0..{VampireDicePool.MaxHunger}.",
                ephemeral: true);
            return true;
        }
        var rollBuild = build;

        // Rouse Check (V5) перед броском с дисциплиной (решение владельца
        // 2026-11-02): активация дисциплины сначала «будит» кровь — d10 ≥ 6,
        // провал повышает Голод на 1 (с сохранением листа). Испытание публикуется
        // первым сообщением ответа команды, пост броска идёт следующим.
        // Возвращает null только если публикация не удалась (токен истёк) —
        // дальше отвечать нечем.
        if (!string.IsNullOrWhiteSpace(build.DisciplineName))
        {
            var rouseHunger = await TryRouseCheckAsync(
                command, active, build.Hunger, build.DisciplineName);
            if (rouseHunger == null)
                return true;
            rollBuild = build with { Hunger = rouseHunger.Value };
        }

        if (rollBuild.Hunger > rollBuild.PoolSize)
        {
            // Кламп по решению владельца (2026-11-02): голод не отвергает
            // бросок, а ограничивается размером пула — все кубы пула
            // становятся голодными. Свойство init-only, поэтому копируем
            // через `with`. Кламп выполняется ПОСЛЕ Rouse Check: провал
            // испытания мог поднять Голод выше размера пула.
            rollBuild = rollBuild with { Hunger = rollBuild.PoolSize };
        }

        V5RollResult result;
        try
        {
            // Гибрид V20 + V5: V5-разбиение regular/hunger (голодные кубы),
            // V20-специализация действует на regular кубы (см. CountSuccessesHybrid).
            result = VampireDicePool.RollV5(
                rollBuild.PoolSize, rollBuild.Hunger, new SystemRandomAdapter());
        }
        catch (ArgumentException ex)
        {
            await command.RespondAsync($"Ошибка броска: {ex.Message}", ephemeral: true);
            return true;
        }

        // ── Диагностика: что выпало — отдельной строкой, чтобы при
        // подозрении на «куб 11» можно было сразу увидеть значения.
        BotLogger.Info(LogCategory.System,
            $"[v_roll][ROLLED] user={command.User.Id} pool={rollBuild.PoolSize} " +
            $"hunger={rollBuild.Hunger} сложность={rollBuild.Difficulty} спец='{rollBuild.Specialization}' " +
            $"regular=[{string.Join(",", result.RegularDice ?? Array.Empty<int>())}] " +
            $"hungerDice=[{string.Join(",", result.HungerDice ?? Array.Empty<int>())}]");

        // V20+V5 гибрид (v2): полная разбивка + правильный итог из 5 ветвей
        // (см. files/hybrid-roll-v20v5-v2.md).
        var hybrid = VampireDicePool.EvaluateHybrid(
            result.RegularDice ?? Array.Empty<int>(),
            result.HungerDice ?? Array.Empty<int>(),
            build.Specialization);

        // PNG-кубики d10 (regular + hunger). Склеиваем всё в одну
        // полосу через BuildStrip — далее она пойдёт КАК ATTACHMENT внутрь embed
        // (WithImageUrl("attachment://...")), а НЕ отдельным сообщением. Так
        // получается один визуальный блок «картинка кубов сверху → разъяснение
        // снизу», как за столом.
        var strip = VampireDiceImageProvider.BuildStrip(
            result.RegularDice ?? Array.Empty<int>(),
            result.HungerDice ?? Array.Empty<int>());

        var eb = BuildRollEmbed(result, rollBuild, label, hybrid, strip);
        // При кровавом исходе (🩸 Messy Triumph / Messy Failure) переброс за
        // волю и повторная попытка запрещены (по согласованию с пользователем
        // 2026-09-30): кровавый исход фиксируется сразу и не пересматривается.
        // Кнопки отключаем уже в UI, чтобы исключить race / любопытство.
        var components = VampireRollComponents.BuildRollButtons(
            command.User.Id, build.Specialization,
            regularCount: result.RegularDice?.Length ?? 0,
            disableReroll: hybrid.IsMessy,
            disableRepeat: hybrid.IsMessy);
        var images = new List<FileAttachment>();
        if (strip is FileAttachment s) images.Add(s);

        // ── Диагностика: что мы реально собрались отправить в канал бросков.
        BotLogger.Info(LogCategory.System,
            $"[v_roll][PUBLISH] user={command.User.Id} " +
            $"regularCount={result.RegularDice?.Length ?? 0} " +
            $"attachments={images.Count} " +
            $"hasComponents={components != null} " +
            $"channel={command.Channel.Id}");

        // Публичный defer строго перед публикацией: первый followup после
        // type-5 дефера Discord редактирует loading-сообщение, и его видимость
        // наследуется от дефера (эфемерность followup'а при этом игнорируется).
        // Раньше здесь был эфемерный defer — из-за этого пост с результатом
        // виден только вызвавшему. Публикация (REST multipart) — самая долгая
        // часть пути, её и защищает дефер в 3-секундном окне.
        // При Rouse Check дефер не нужен: первый ответ уже отправлен
        // (сообщение испытания), пост броска уходит followup'ом.
        try
        {
            if (!command.HasResponded)
                await command.DeferAsync();
        }
        catch (Discord.Net.HttpException dex)
            when (dex.HttpCode == System.Net.HttpStatusCode.NotFound)
        {
            // Токен истёк — PublishAsync вернёт null и залогирует.
        }

        // По дизайн-решению («вариант 4», 2026-10-17): пост — сам ответ
        // команды (статическое сообщение с эмбедом, стрип кубов вложением,
        // кнопки переброса прямо под постом); отдельной публикации нет.
        // Гейт уже обеспечил, что вызов из канала бросков (либо админ).
        var botMessage = await VampireRollChannelPublisher.PublishAsync(
            command, eb, components, images);
        if (botMessage == null)
        {
            BotLogger.Warn(LogCategory.System,
                $"[v_roll][PUBLISH] user={command.User.Id} — PublishAsync вернул null");
            return true;
        }

        BotLogger.Info(LogCategory.System,
            $"[v_roll][SENT] user={command.User.Id} botMessageId={botMessage.Id} " +
            $"channel={botMessage.Channel.Id} регуляр={result.RegularDice?.Length ?? 0} " +
            $"голод={result.HungerDice?.Length ?? 0} успехов={hybrid.Total} " +
            $"исход={hybrid.Outcome}");

        registry.Record(
            userId: command.User.Id,
            messageId: botMessage.Id,
            regularDice: result.RegularDice ?? Array.Empty<int>(),
            hungerDice: result.HungerDice ?? Array.Empty<int>(),
            specialization: build.Specialization,
            poolSize: build.PoolSize,
            difficulty: build.Difficulty,
            isMessy: hybrid.IsMessy,
            checkLine: RollContext.BuildCheckLine(build));

        // Через 60 секунд убираем кнопки переброса — снимок броска остаётся
        // в реестре, и пользователь сможет открыть picker ещё раз, но UI
        // перестаёт жить сам по себе. Важно: не трогаем PNG-сообщение под
        // embed'ом (это уже отдельный пост, без кнопок).
        ScheduleButtonExpiry(botMessage, command.User.Id);

        return true;
    }

    /// <summary>
    /// Испытание Крови (Rouse Check, V5) перед броском, в котором задействована
    /// дисциплина (решение владельца 2026-11-02): d10 ≥ 6 — успех, кровь пробуждена;
    /// 1–5 — провал, Голод +1 (кламп по максимуму 5) с сохранением листа и
    /// дебаунс-синхронизацией блоков. Выросший Голод увеличивает число голодных
    /// кубов в основном броске (см. files/hybrid-roll-v20v5-v2.md).
    /// <para>Испытание публикуется ПЕРВЫМ сообщением-ответом команды: основной пост
    /// броска после него уходит followup'ом (в канале вызова). Возвращает новый
    /// Голод после возможного роста или null, если ответить не удалось (токен истёк).</para>
    /// </summary>
    private static async Task<int?> TryRouseCheckAsync(
        SocketSlashCommand command,
        VampireActiveContext active,
        int hungerBefore,
        string disciplineName)
    {
        var rouse = VampireRouseCheck.Roll(hungerBefore, new SystemRandomAdapter());
        BotLogger.Info(LogCategory.System,
            $"[v_roll][ROUSE] user={command.User.Id} guild={command.GuildId} " +
            $"дисциплина='{disciplineName}' куб={rouse.Die} успех={rouse.Success} " +
            $"голод={rouse.HungerBefore}→{rouse.HungerAfter}");

        // Провал поднимает Голод на 1: сохраняем лист так же, как это делают
        // кнопки здоровья/ярости (Upsert + дебаунс-синхронизация блоков).
        if (rouse.HungerChanged)
        {
            active.Character.Hunger = rouse.HungerAfter;
            await active.Storage.UpsertAsync(active.Character);
            if (command.GuildId is { } guildId && active.Character.CharacterId != Guid.Empty)
                _ = VampireSyncHelper.RequestDebounceAsync(
                    guildId, active.Character.CharacterId, command.User.Id);
        }

        // Кубик испытания рисуем той же картинкой, что и в основном броске —
        // значения просто числом в сообщении-броске не используются (п.10 фидбека).
        var strip = VampireDiceImageProvider.BuildStrip(
            new[] { rouse.Die }, Array.Empty<int>());
        var embed = VampireRouseCheck.BuildEmbed(disciplineName, rouse);
        try
        {
            if (command.HasResponded)
            {
                if (strip is FileAttachment followupStrip)
                    await command.FollowupWithFileAsync(
                        followupStrip, embeds: new[] { embed }, ephemeral: false);
                else
                    await command.FollowupAsync(
                        embeds: new[] { embed }, ephemeral: false);
            }
            else if (strip is FileAttachment firstStrip)
            {
                await command.RespondWithFileAsync(
                    firstStrip, embeds: new[] { embed }, ephemeral: false);
            }
            else
            {
                await command.RespondAsync(
                    embeds: new[] { embed }, ephemeral: false);
            }
        }
        catch (Discord.Net.HttpException ex)
            when (ex.HttpCode == System.Net.HttpStatusCode.NotFound)
        {
            // Токен истёк — дальше (followup основного броска) ответить нечем.
            BotLogger.Warn(LogCategory.System,
                $"[v_roll][ROUSE] user={command.User.Id} — токен истёк, " +
                "пост испытания не ушёл.");
            return null;
        }
        await TryPostHungerFrenzyAsync(command, active, rouse);
        return rouse.HungerAfter;
    }

    /// <summary>
    /// Автоматическая проверка сдерживания голодной ярости (V5 стр. 208/220/222):
    /// испытание Крови провалено при Голоде 5 → проверка воли со сложностью 4
    /// (пул = текущие пункты Воли, голодные кости не участвуют). Пост уходит
    /// публикой между испытанием и основным броском (стр. 220: испытание не
    /// отменяет способность). При провале сдерживания — флаг InFrenzy +
    /// синхронизация листов; снимается автоправкой при Голоде ≤ 1.
    /// </summary>
    private static async Task TryPostHungerFrenzyAsync(
        SocketSlashCommand command,
        VampireActiveContext active,
        VampireRouseCheck.RouseOutcome rouse)
    {
        if (!VampireHungerFrenzy.ShouldTriggerRage(rouse))
            return;
        var character = active.Character;
        var poolSize = VampireHungerFrenzy.ResistancePoolSize(character);
        var dice = VampireHungerFrenzy.RollResistance(poolSize, new SystemRandomAdapter());
        var result = VampireHungerFrenzy.Resolve(dice);
        BotLogger.Info(LogCategory.System,
            $"[v_roll][FRENZY] user={command.User.Id} guild={command.GuildId} " +
            $"кубы={string.Join(',', dice)} успехи={result.Successes}/" +
            $"{VampireHungerFrenzy.SustainDifficulty} сдержался={result.Held}");

        if (!result.Held)
        {
            character.InFrenzy = true;
            await active.Storage.UpsertAsync(character);
            if (command.GuildId is { } guildId && character.CharacterId != Guid.Empty)
                _ = VampireSyncHelper.RequestDebounceAsync(
                    guildId, character.CharacterId, command.User.Id);
        }

        var strip = VampireDiceImageProvider.BuildStrip(result.Dice, Array.Empty<int>());
        var embed = VampireHungerFrenzy.BuildEmbed(poolSize, result);
        try
        {
            if (command.HasResponded)
            {
                if (strip is FileAttachment followupStrip)
                    await command.FollowupWithFileAsync(
                        followupStrip, embeds: new[] { embed }, ephemeral: false);
                else
                    await command.FollowupAsync(
                        embeds: new[] { embed }, ephemeral: false);
            }
            else if (strip is FileAttachment firstStrip)
            {
                await command.RespondWithFileAsync(
                    firstStrip, embeds: new[] { embed }, ephemeral: false);
            }
            else
            {
                await command.RespondAsync(
                    embeds: new[] { embed }, ephemeral: false);
            }
        }
        catch (Discord.Net.HttpException ex)
            when (ex.HttpCode == System.Net.HttpStatusCode.NotFound)
        {
            BotLogger.Warn(LogCategory.System,
                $"[v_roll][FRENZY] user={command.User.Id} — токен истёк, " +
                "пост проверки сдерживания не ушёл.");
        }
    }

    /// <summary>
    /// Через минуту после публикации основного броска — снять кнопки переброса
    /// (компоненты) с сообщения. Если пользователь не успел — увидит
    /// эфемерное «снапшот истёк» при попытке нажать.
    /// </summary>
    private static void ScheduleButtonExpiry(IUserMessage botMessage, ulong userId)
    {
        VampireRollMenuAutoRollback.ScheduleRollExpiry(
            botMessage.Id,
            userId,
            async _ =>
            {
                try
                {
                    await botMessage.ModifyAsync(msg => msg.Components = null);
                }
                catch
                {
                    // Сообщение удалено / бот потерял доступ — тихо игнорируем.
                }
                    // Забываем привязку PNG → embed, чтобы не утекала память,
                    // если игрок больше не нажмёт «Переброс за волю».
                    VampireRollChannelPublisher.ForgetAttachment(botMessage.Id);
                });
        }

    /// <summary>
    /// Сборка embed'а основного броска (гибрид V20+V5).
    /// </summary>
    /// <remarks>
    /// <para>Визуальная структура (по правилу «кубы сверху, разъяснение снизу»):</para>
    /// <list type="bullet">
    ///   <item>Картинка кубов (PNG-strip) — атач <c>attachment://v_roll_strip.png</c>,
    ///   если <paramref name="strip"/> не <c>null</c>. Discord встраивает её inline
    ///   вверху embed.</item>
    ///   <item>Подпись (если задана).</item>
    ///   <item>Поля (сверху вниз): «Проверка», «Пул», «Специализация», «Итог».</item>
    /// </list>
    /// <para>V5 (стр. 205–209, <c>rules-source/v5_p205-230.txt</c>) различает:</para>
    /// <list type="bullet">
    ///   <item><b>Триумф</b> — успехов больше, чем сложности / чем у оппонента.</item>
    ///   <item><b>Кровавый триумф</b> — при триумфе хотя бы одна «10» в пуле Голо́да.
    ///   Победа, но персонаж ведёт себя как животное, Зверь внутри «получил своё».</item>
    ///   <item><b>Провал</b> — успехов выпало меньше, чем сложности или чем у оппонента.</item>
    ///   <item><b>Кровавый провал</b> — при провале в пуле Голо́да выпала хотя бы одна «1».
    ///   Зверь помешал / навлёк на персонажа свой гнев.</item>
    ///   <item>Кровавый триумф невозможен при проверках воли и Человечности
    ///   (там пул Голо́да не используется).</item>
    /// </list>
    /// <para>Поскольку механика пула у нас гибридная (V5-разбиение regular/hunger
    /// + V20-специализация), пометки реализованы на основе V5-определений,
    /// но триггеры считаются по кубам hunger-пула, который у нас и есть пул Голо́да.</para>
    /// </remarks>
    internal static Embed BuildRollEmbed(
        V5RollResult result,
        RollContext.BuildResult build,
        string? label,
        HybridRollResult hybrid,
        FileAttachment? strip = null)
    {
        var eb = new EmbedBuilder
        {
            Color = new Color(0xC41E3A),
        };

        // ── 1. Картинка кубов (PNG-strip) — атачмент внутри embed.
        // Discord встраивает её inline сверху, перед всеми полями.
        // Имя файла фиксированное: BuildStrip сохраняет в FileAttachment с
        // именем "v_roll_strip.png".
        if (strip != null)
        {
            eb.WithImageUrl("attachment://v_roll_strip.png");
        }

        // ── 2. Подпись — короткая шапка.
        if (!string.IsNullOrWhiteSpace(label))
        {
            eb.AddField("\u200bПодпись", label, inline: false);
        }

        // ── 3. Что проверяли.
        var hasAbility = !string.IsNullOrEmpty(build.AbilityName);
        var hasDiscipline = !string.IsNullOrEmpty(build.DisciplineName);

        if (hasAbility)
        {
            eb.AddField("Проверка", RollContext.BuildCheckLine(build), inline: false);
        }

        if (hasDiscipline)
        {
            var disciplineText = $"{build.DisciplineName} (дисциплина {build.DisciplineValue})";
            if (!string.IsNullOrWhiteSpace(build.DisciplineNote))
            {
                disciplineText += $"\n{build.DisciplineNote}";
            }
            eb.AddField("Дисциплина", disciplineText, inline: false);
        }

        // ── 4. Пул: разбивка по regular/hunger, бонус/штраф.
        var poolLines = new List<string>
        {
            $"**{build.PoolSize}** кубов " +
            $"(обычные {result.RegularDice?.Length ?? 0}, " +
            $"голодные {result.HungerDice?.Length ?? 0})",
        };
        if (build.BonusDice != 0)
        {
            var sign = build.BonusDice > 0 ? "+" : "";
            poolLines.Add($"Бонус/штраф (вручную): {sign}{build.BonusDice}");
        }
        if (build.HealthPenalty != 0)
        {
            poolLines.Add($"Штраф за здоровье: {build.HealthPenalty}");
        }
        eb.AddField("Пул", string.Join("\n", poolLines), inline: false);

        // ── 4a. Применённые модификаторы (ДиН, броня, боевые преимущества).
        // Ручной «бонус» не дублируем — он уже показан выше как «Бонус/штраф (вручную)».
        if (build.Modifiers.Count > 0)
        {
            var modLines = new List<string>();
            foreach (var m in build.Modifiers)
            {
                var parts = new List<string>();
                if (m.PoolDelta != 0)
                    parts.Add($"пул {(m.PoolDelta > 0 ? "+" : "")}{m.PoolDelta}");
                if (m.DifficultyDelta != 0)
                    parts.Add($"сложность {(m.DifficultyDelta > 0 ? "+" : "")}{m.DifficultyDelta}");
                var effect = parts.Count > 0 ? $": {string.Join(", ", parts)}" : ": без изменения кубов";
                modLines.Add($"• {m.Source}{effect} — {m.Note}");
            }
            eb.AddField("Модификаторы", string.Join("\n", modLines), inline: false);
        }

        // ── 4b. Ситуативные правила, которые механика не может решить сама.
        if (build.ConditionalHints.Count > 0)
        {
            var hintLines = build.ConditionalHints.Select(h => $"• {h}");
            eb.AddField(
                "Возможные модификаторы",
                string.Join("\n", hintLines),
                inline: false);
        }

        // ── 5. Специализация — отдельное поле, чтобы сразу было видно в итоге.
        // Формат общий с перебросом за волю / повторной попыткой
        // (VampireRollOutcomeFormatter) — иначе тексты расходятся.
        var specLine = VampireRollOutcomeFormatter.SpecializationLine(
            build.Specialization, result.RegularDice ?? Array.Empty<int>());
        if (specLine != null)
        {
            eb.AddField("Специализация", specLine, inline: false);
        }

        // ── 6. Итог: гибрид V20+V5 (v2) — 9 ветвей.
        // Файл-эталон: files/hybrid-roll-v20v5-v2.md (см. copilot-instructions.md).
        // Сложность указываем для контекста, но пороги «успех/неудача» теперь
        // НЕ зависят от сложности: кровавая проверка и ступени определены
        // только содержимым пула. V5-сравнение с difficulty остаётся как
        // комментарий для ведущего.
        var outcome = VampireRollOutcomeFormatter.OutcomeLines(hybrid, build.Difficulty);

        eb.AddField("Итог", string.Join("\n", outcome), inline: false);

        eb.Footer = new EmbedFooterBuilder
        {
            Text = "Переброс за волю (−1 WP), повтор, готово — кнопки под сообщением.",
        };

        return eb.Build();
    }

    // ──────────────────────────────────────────────────────────────────

    private static async Task<bool> UnknownAsync(SocketSlashCommand command)
    {
        try
        {
            await command.RespondAsync("Неизвестная подкоманда.", ephemeral: true);
        }
        catch (Discord.Net.HttpException)
        {
            // Interaction уже обработан — игнорируем.
        }
        return true;
    }

    private static bool TryGetInt(SocketSlashCommand command, string key, out int value)
    {
        var opt = command.Data.Options.FirstOrDefault(o => o.Name == key);
        if (opt?.Value is long l) { value = (int)l; return true; }
        if (opt?.Value is int i) { value = i; return true; }
        value = 0;
        return false;
    }

    private static string? TryGetString(SocketSlashCommand command, string key)
    {
        var opt = command.Data.Options.FirstOrDefault(o => o.Name == key);
        return opt?.Value as string;
    }

    /// <summary>
    /// Раскодировать значение поля «специализация» из <c>/v_roll</c>.
    /// <para>Поддерживаемые маркеры:</para>
    /// <list type="bullet">
    ///   <item><c>null</c> / пусто / «(без специализации)» → <c>(null, null)</c> (без специализации).</item>
    ///   <item><c>*</c> / «Из листа (auto)» → <c>(null, null)</c>; <see cref="RollContext.BuildPool"/> сам возьмёт
    ///         специализацию из активного листа по выбранному навыку/характеристике.</item>
    ///   <item><c>auto:KEY:VALUE</c> → <c>(VALUE, KEY)</c> (специализация и её ключ листа из автокомплита).</item>
    ///   <item>Любая другая строка → <c>(строка, null)</c> (ad-hoc, свободный текст).</item>
    /// </list>
    /// </summary>
    private static (string? Value, string? SheetKey) ResolveSpecializationWithKey(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (null, null);
        var s = raw.Trim();
        if (s == "*") return (null, null); // auto: взять из листа
        if (s.StartsWith("auto:", StringComparison.Ordinal))
        {
            // Формат: auto:KEY:VALUE — VALUE может содержать ':', поэтому
            // режем строго по первым двум ':'.
            var firstColon = s.IndexOf(':');
            var secondColon = s.IndexOf(':', firstColon + 1);
            if (secondColon > 0 && secondColon < s.Length - 1)
            {
                var sheetKey = s.Substring(firstColon + 1, secondColon - firstColon - 1).Trim();
                var value = s.Substring(secondColon + 1).Trim();
                return (value, sheetKey);
            }
            // Битый маркер — fallback на null (без специализации).
            return (null, null);
        }
        return (s, null);
    }

    /// <summary>
    /// Валидация специализации против листа активного персонажа (п.8 фидбека 2026-10-24):
    /// специализация должна соотноситься с выбранными в команде характеристикой/навыком.
    /// <para>Returns сообщение об ошибке (для ephemeral-ответа) или <c>null</c>, если всё ок.</para>
    /// </summary>
    private static string? ValidateSpecialization(
        string? specValue,
        string? sheetKey,
        string? ability,
        string? characteristic,
        VampireCharacter character)
    {
        if (string.IsNullOrWhiteSpace(specValue))
            return null;

        // Якорь проверки: навык, если задан, иначе характеристика.
        var anchor = !string.IsNullOrWhiteSpace(ability)
            ? ability!.Trim()
            : !string.IsNullOrWhiteSpace(characteristic) ? characteristic!.Trim() : null;
        if (anchor == null)
            return "Специализация указана без навыка/характеристики — укажи параметр броска.";

        var specs = character?.Specializations;
        if (specs == null || specs.Count == 0)
            return $"На листе нет специализаций, а поле «специализация» заполнено «{specValue}». " +
                   "Убери специализацию.";

        if (sheetKey != null)
        {
            // Значение из автокомплита: ключ листа известен, сверяем с якорем.
            if (string.Equals(sheetKey, anchor, StringComparison.OrdinalIgnoreCase))
                return null;
            return $"Специализация «{specValue}» относится к «{sheetKey}», а бросок идёт по «{anchor}». " +
                   "Выбери подходящую специализацию из автокомплита или убери её.";
        }

        // Ad-hoc (свободный текст): должен совпасть со специализацией якоря на листе.
        if (specs.TryGetValue(anchor, out var sheetSpec))
        {
            if (string.Equals((sheetSpec ?? string.Empty).Trim(), specValue.Trim(),
                    StringComparison.OrdinalIgnoreCase))
                return null;
            return $"На листе специализация «{anchor}» — «{sheetSpec}», а указано «{specValue}». " +
                   "Выбери специализацию из автокомплита или укажи ту, что на листе.";
        }

        // У якоря на листе специализации нет — но, возможно, введённый текст
        // принадлежит другому параметру листа; подскажем это в причине.
        var owner = specs.FirstOrDefault(kv =>
                string.Equals((kv.Value ?? string.Empty).Trim(), specValue.Trim(),
                    StringComparison.OrdinalIgnoreCase))
            .Key;
        if (owner != null)
            return $"«{specValue}» — специализация «{owner}» на листе, а бросок идёт по «{anchor}». " +
                   "Выбери подходящую специализацию из автокомплита или убери её.";

        return $"На листе у «{anchor}» нет специализации «{specValue}». " +
               "Выбери специализацию из автокомплита или убери её.";
    }
}

/// <summary>
/// DI-точка для зависимостей модуля бросков VtM.
/// </summary>
public static class RollContext
{
    private static VampireRollRegistry? _registry;
    private static Func<ulong, ulong, Task<VampireActiveContext?>>? _activeCharacterLookup;

    public static VampireRollRegistry? Registry => _registry;

    public static Func<ulong, ulong, Task<VampireActiveContext?>>? ActiveCharacterLookup
        => _activeCharacterLookup;

    public static void Configure(
        VampireRollRegistry registry,
        Func<ulong, ulong, Task<VampireActiveContext?>>? activeCharacterLookup = null)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _activeCharacterLookup = activeCharacterLookup;
    }

    public static void Reset()
    {
        _registry = null;
        _activeCharacterLookup = null;
    }

    /// <summary>
    /// Пул по правилам V20: характеристика + навык + дисциплина + бонус,
    /// плюс авто-модификаторы (ДиН, броня, боевые преимущества).
    /// </summary>
    /// <remarks>
    /// <para>V20 (rules-source/v20_pages270-320.txt стр. 1889-1900): пул = сумма
    /// показателей одной характеристики и одной способности. Если навык не указан —
    /// пул = одна характеристика, сложность +1.</para>
    /// <para>Дисциплина (rules-source/v20_p280-320.txt стр. 744-747): пассивные кубики
    /// дают только Стремительность (пулы Ловкости) и Мощь (пулы Силы). Стойкость
    /// работает только в поглощении, прочие дисциплины не дают пассивных модификаторов.</para>
    /// </remarks>
    public static BuildResult BuildPool(
        VampireCharacter character,
        string characteristicName,
        string? abilityName,
        string? disciplineName,
        int bonusDice,
        int difficulty,
        string? adHocSpecialization = null,
        string? combatModifierKey = null,
        string? armorKey = null)
    {
        if (character == null) throw new ArgumentNullException(nameof(character));
        if (string.IsNullOrWhiteSpace(characteristicName))
            throw new ArgumentException("Не указана характеристика.", nameof(characteristicName));
        if (difficulty < 2 || difficulty > 10)
            throw new ArgumentException(
                "Сложность должна быть в диапазоне 2..10.", nameof(difficulty));

        var characteristicNameNorm = characteristicName.Trim();
        if (!VampireParameterCatalog.IsCharacteristic(characteristicNameNorm))
            throw new ArgumentException(
                $"«{characteristicNameNorm}» не является характеристикой. " +
                "Выбери из: " + string.Join(", ", VampireParameterCatalog.Characteristics) + ".");

        // Базовое значение характеристики (Шаг 2) + freebie-бонус (Шаг 5).
        // Атрибуты Attributes и AbilitiesStruct/AttributesStruct живут по-разному;
        // raw Attributes содержит только freebie-бонусы и не видел значений Шага 2.
        int characteristicValue = character.GetAttributeValue(characteristicNameNorm);

        int abilityValue = 0;
        bool hasAbility = false;
        string abilityResolvedName = "";
        string? specialization = null;
        int effectiveDifficulty = difficulty;

        if (!string.IsNullOrWhiteSpace(abilityName))
        {
            abilityResolvedName = abilityName.Trim();
            if (!VampireParameterCatalog.IsValid(abilityResolvedName)
                || VampireParameterCatalog.IsCharacteristic(abilityResolvedName))
                throw new ArgumentException(
                    $"«{abilityResolvedName}» — не навык. " +
                    "Выбери талант, навык или знание (например, Атлетика, Скрытность, Оккультизм).");
            // Базовое значение навыка (Шаг 3) + freebie-бонус (Шаг 5).
            abilityValue = character.GetAbilityValue(abilityResolvedName);
            hasAbility = true;
            if (character.Specializations != null
                && character.Specializations.TryGetValue(abilityResolvedName, out var spec)
                && !string.IsNullOrWhiteSpace(spec))
            {
                specialization = spec.Trim();
            }
        }
        else
        {
            // V20: без навыка пул = одна характеристика, сложность +1.
            effectiveDifficulty = Math.Min(10, difficulty + 1);
        }

        // V20: ad-hoc специализация, указанная в /v_roll, перекрывает
        // специализацию из листа персонажа. Если у игрока есть постоянная
        // специализация, но в этом броске он бьёт по другой теме — он может
        // передать её здесь. Если не указана — используется та, что в листе.
        if (!string.IsNullOrWhiteSpace(adHocSpecialization))
        {
            specialization = adHocSpecialization.Trim();
        }

        // Дисциплина: значение берётся по правилам листа (Шаг 4.1 + freebie) через
        // VampireAdvantagesResolver.GetDisciplineValue — прямое чтение character.Disciplines
        // игнорировало бы дисциплины, купленные на freebie (Шаг 5).
        // value автокомплита может нести суффикс «(ур. K)»: в пуле используются
        // K кубиков дисциплины, но не больше изученного уровня (решение владельца 2026-11-02).
        int disciplineValue = 0;
        int disciplinePoolBonus = 0;
        string? disciplineResolvedName = null;
        string? disciplineNote = null;
        if (!string.IsNullOrWhiteSpace(disciplineName))
        {
            var (nameWithoutLevel, requestedLevel) = SplitDisciplineLevelSuffix(disciplineName);
            if (requestedLevel.HasValue
                && VampireAdvantagesResolver.GetDisciplineValue(character, nameWithoutLevel) <= 0
                && VampireAdvantagesResolver.GetDisciplineValue(character, disciplineName.Trim()) > 0)
            {
                // Имя листа само содержит «(ур. …)» — это часть названия, а не суффикс уровня.
                nameWithoutLevel = disciplineName.Trim();
                requestedLevel = null;
            }
            disciplineResolvedName = nameWithoutLevel;
            if (requestedLevel.HasValue)
            {
                var sheetLevel = VampireAdvantagesResolver.GetDisciplineValue(character, disciplineResolvedName);
                if (sheetLevel <= 0)
                    throw new ArgumentException(
                        $"Дисциплина «{disciplineResolvedName}» не изучена персонажем.");
                if (requestedLevel.Value > sheetLevel)
                    throw new ArgumentException(
                        $"«{disciplineResolvedName}» изучена до уровня {sheetLevel} — «(ур. {requestedLevel.Value})» в броске недоступно.");
            }
            (disciplineValue, disciplinePoolBonus, disciplineNote) =
                VampireRollModifierResolver.ResolveDiscipline(
                    character, disciplineResolvedName, characteristicNameNorm, requestedLevel);
            if (disciplineValue <= 0)
                throw new ArgumentException(
                    $"Дисциплина «{disciplineResolvedName}» не изучена персонажем.");
        }

        // Авто-модификаторы достоинств/недостатков + ситуативные подсказки для СТ.
        var modifiers = new List<VampireRollModifier>();
        var conditionalHints = new List<string>();
        var advantages = VampireRollModifierResolver.ResolveAdvantages(
            character,
            characteristicNameNorm,
            hasAbility ? abilityResolvedName : null,
            effectiveDifficulty);
        modifiers.AddRange(advantages.Modifiers);
        conditionalHints.AddRange(advantages.ConditionalHints);

        // Выбранные боевой модификатор / броня (этап 4).
        if (!string.IsNullOrWhiteSpace(combatModifierKey))
        {
            var combatMod = VampireRollModifierResolver.ResolveCombatModifier(combatModifierKey);
            if (combatMod == null)
                throw new ArgumentException(
                    $"«{combatModifierKey}» — неизвестный боевой модификатор. Однозначную механику " +
                    "имеют: атака_с_фланга, атака_с_тыла, обездвижен_противник, ослепленный_противник.");
            modifiers.Add(combatMod);
        }
        if (!string.IsNullOrWhiteSpace(armorKey))
        {
            var armorMod = VampireRollModifierResolver.ResolveArmorComfort(armorKey, characteristicNameNorm);
            if (armorMod == null)
                throw new ArgumentException($"Броня «{armorKey}» не найдена в таблице брони V20.");
            modifiers.Add(armorMod);
        }

        // V20 стр. 302: штраф за раны вычитается из пула автоматически.
        // Используем TablePenalty (по V20 стр. 302): 0 для «помят», -1 для
        // «легко ранен» / «ранен», -2 для «серьёзно» / «тяжело», -5 для
        // «едва жив», 0 для «при смерти» (там IsIncapacitated).
        // Не путать с Health.Penalty — это индекс ячейки, а не штраф.
        // TablePenalty по построению ≤ 0, поэтому просто складываем.
        int healthPenalty = character.Health?.TablePenalty ?? 0;
        int bonusWithPenalty = bonusDice + healthPenalty;

        int modifierPoolDelta = modifiers.Sum(m => m.PoolDelta);
        int modifierDifficultyDelta = modifiers.Sum(m => m.DifficultyDelta);

        int pool = characteristicValue + abilityValue + disciplinePoolBonus
            + bonusWithPenalty + modifierPoolDelta;
        if (pool < 1)
            throw new ArgumentException(
                $"Итоговый пул {pool} < 1 (хар-ка {characteristicValue}, навык {abilityValue}, " +
                $"дисциплина +{disciplinePoolBonus} из {disciplineValue}, бонус {bonusDice}, " +
                $"штраф за здоровье {healthPenalty}, модификаторы {modifierPoolDelta}).");

        // Итоговая сложность: ручная (+1 без навыка) ± авто-модификаторы, кламп в 2..10.
        effectiveDifficulty = Math.Clamp(effectiveDifficulty + modifierDifficultyDelta, 2, 10);

        var hunger = Math.Clamp(character.Hunger, 0, VampireDicePool.MaxHunger);

        return new BuildResult(
            PoolSize: pool,
            Hunger: hunger,
            Difficulty: effectiveDifficulty,
            CharacteristicName: characteristicNameNorm,
            CharacteristicValue: characteristicValue,
            AbilityName: hasAbility ? abilityResolvedName : null,
            AbilityValue: abilityValue,
            Specialization: specialization,
            DisciplineName: disciplineResolvedName,
            DisciplineValue: disciplineValue,
            BonusDice: bonusDice,
            AbilityMissingPenalty: !hasAbility,
            HealthPenalty: healthPenalty,
            Modifiers: modifiers,
            ConditionalHints: conditionalHints,
            DisciplineNote: disciplineNote);
    }

    /// <summary>
    /// Разобрать суффикс уровня « (ур. K)» из value автокомплита /v_roll:
    /// возвращает имя без суффикса и запрошенный уровень (null, если суффикса
    /// нет — например, при ручном вводе имени дисциплины).
    /// </summary>
    private static (string Name, int? RequestedLevel) SplitDisciplineLevelSuffix(string raw)
    {
        var s = raw.Trim();
        if (!s.EndsWith(")", StringComparison.Ordinal)) return (s, null);
        var open = s.LastIndexOf('(');
        if (open <= 0) return (s, null);
        var inner = s[(open + 1)..^1].Trim();
        if (!inner.StartsWith("ур", StringComparison.Ordinal)) return (s, null);
        var digits = inner["ур".Length..].TrimStart('.', ' ');
        if (int.TryParse(digits, out var lvl) && lvl >= 1)
            return (s[..open].TrimEnd(), lvl);
        return (s, null);
    }

    /// <summary>
    /// Строка поля «Проверка» (какая характеристика/навык сложены в пул).
    /// Один источник для embed'а броска и для снапшота реестра — иначе
    /// переброс за волю и повторная попытка показывали бы другой формат.
    /// </summary>
    public static string BuildCheckLine(BuildResult build)
    {
        if (build == null) throw new ArgumentNullException(nameof(build));
        return string.IsNullOrEmpty(build.AbilityName)
            ? $"{build.CharacteristicName} ({build.CharacteristicValue}) — без навыка, сложность +1"
            : $"{build.AbilityName} ({build.AbilityValue})\n" +
              $"+ характеристика {build.CharacteristicName} ({build.CharacteristicValue})";
    }

    /// <summary>
    /// Полный снапшот собранного пула для embed'а и реестра.
    /// </summary>
    public sealed record BuildResult(
        int PoolSize,
        int Hunger,
        int Difficulty,
        string CharacteristicName,
        int CharacteristicValue,
        string? AbilityName,
        int AbilityValue,
        string? Specialization,
        string? DisciplineName,
        int DisciplineValue,
        int BonusDice,
        bool AbilityMissingPenalty,
        int HealthPenalty,
        IReadOnlyList<VampireRollModifier> Modifiers,
        IReadOnlyList<string> ConditionalHints,
        string? DisciplineNote);
}

/// <summary>
/// Контекст активного чарника для handler'а (списание WP).
/// </summary>
public sealed record VampireActiveContext(
    RPBot.VtM.VampireStorage Storage,
    RPBot.VtM.VampireCharacter Character);
