using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot.SlashModules;

/// <summary>
/// Slash-команды боевой механики VtM V20:
/// <c>/v_damage</c>, <c>/v_combat_help</c>, <c>/v_maneuver</c>, <c>/v_weapon</c>, <c>/v_armor</c>.
/// </summary>
/// <remarks>
/// <para>Логика расчёта вынесена в <see cref="VampireCombatDamageResolver"/>
/// и <see cref="VampireManeuverCatalog"/>. Здесь только сбор параметров
/// и вывод embed.</para>
/// <para>Справочные команды <c>/v_maneuver</c>, <c>/v_weapon</c>,
/// <c>/v_armor</c> используют одно текстовое поле <c>name</c> с
/// <c>WithAutocomplete(true)</c>. Реальные подсказки (>25) отдаются
/// динамически через <see cref="VampireRollAutocompleteHandler"/>;
/// пользователь видит русское название, а в обработчик уходит <c>Key</c>
/// (slug) записи.</para>
/// </remarks>
public sealed class VampireCombatSlashModule : ISlashCommandModule
{
    public string Name => "v_combat";

    public IReadOnlyCollection<string> CommandNames { get; } = new[]
    {
        "v_damage",
        "v_combat_help",
        "v_maneuver",
        "v_weapon",
        "v_armor",
        "v_soak",
    };

    public IReadOnlyList<SlashCommandBuilder> Register()
    {
        var builder = new List<SlashCommandBuilder>();

        builder.Add(new SlashCommandBuilder()
            .WithName("v_damage")
            .WithDescription(
                "Рассчитать урон V20: база_манёвра + max(0, успехи−1). " +
                "attack — успехи атаки (не кубики).")
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("attack")
                .WithDescription("Успехи проверки атаки (≥0). Не число кубиков.")
                .WithType(ApplicationCommandOptionType.Integer)
                .WithRequired(true))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("манёвр")
                .WithDescription(
                    "Манёвр V20 (напр. «Укус», «Клинч»). " +
                    "Бот подставит базу и тип; нельзя с base/damage_type.")
                .WithType(ApplicationCommandOptionType.String)
                .WithRequired(false)
                .WithAutocomplete(true))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("оружие")
                .WithDescription(
                    "Оружие для манёвров с формулой «Оружие». " +
                    "Бот подставит базу и тип.")
                .WithType(ApplicationCommandOptionType.String)
                .WithRequired(false)
                .WithAutocomplete(true))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("base")
                .WithDescription(
                    "База манёвра/оружия вручную (если манёвр не указан).")
                .WithType(ApplicationCommandOptionType.Integer)
                .WithRequired(false))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("damage_type")
                .WithDescription(
                    "Тип повреждения вручную (если манёвр не указан). " +
                    "Влияет только на текст подписи.")
                .WithType(ApplicationCommandOptionType.String)
                .AddChoice("лёгкое", "light")
                .AddChoice("тяжёлое", "deadly")
                .AddChoice("губительное", "aggravated")
                .WithRequired(false))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("label")
                .WithDescription("Необязательная подпись (например, «кулак», «Beretta»).")
                .WithType(ApplicationCommandOptionType.String)
                .WithRequired(false)));

        builder.Add(new SlashCommandBuilder()
            .WithName("v_combat_help")
            .WithDescription(
                "Справка по боевой проверке, манёврам и таблицам VtM V20 " +
                "(3 страницы).")
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("page")
                .WithDescription("Страница справки (1..3). По умолчанию 1.")
                .WithType(ApplicationCommandOptionType.Integer)
                .WithRequired(false)
                .AddChoice("1 — фазы, формула, здоровье", 1)
                .AddChoice("2 — манёвры ближнего и дистанционного боя", 2)
                .AddChoice("3 — оружие и броня", 3)));

        builder.Add(BuildChoiceCommand(
            "v_maneuver",
            "Описание боевого манёвра по V20 (стр. 295–299).",
            ManeuverChoices()));

        builder.Add(BuildChoiceCommand(
            "v_weapon",
            "Описание оружия по V20 (стр. 300-301).",
            WeaponChoices()));

        builder.Add(BuildChoiceCommand(
            "v_armor",
            "Описание класса брони по V20 (стр. 300).",
            ArmorChoices()));

        builder.Add(new SlashCommandBuilder()
            .WithName("v_soak")
            .WithDescription(
                "Проверка поглощения V20 (стр. 292): Вын+Стойк, губительные — только Стойк. Сложность 6.")
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("урон")
                .WithDescription("Уровней урона по персонажу (0..30).")
                .WithType(ApplicationCommandOptionType.Integer)
                .WithRequired(true))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("тип")
                .WithDescription("Тип повреждений.")
                .WithType(ApplicationCommandOptionType.String)
                .WithRequired(true)
                .AddChoice("лёгкие", "light")
                .AddChoice("тяжёлые", "deadly")
                .AddChoice("губительные", "aggravated"))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("броня")
                .WithDescription(
                    "Класс брони (опция): 1..5, класс_N или название. Износом брони следит игрок.")
                .WithType(ApplicationCommandOptionType.String)
                .WithRequired(false)
                .WithAutocomplete(true)));

        return builder;
    }

    /// <summary>
    /// Построить команду-справочник: одно текстовое поле <c>name</c> с
    /// автокомплитом, handler ниже ищет в каталоге по <c>Key</c>
    /// (<see cref="VampireManeuverCatalog.FindMelee"/> и т. п.).
    /// </summary>
    /// <remarks>
    /// Раньше здесь перечислялись <c>AddChoice</c> для всех записей каталога — это
    /// ломалось на Discord: одна и та же опция <c>name</c> объявлялась N+1 раз,
    /// и при регистрации приходил ответ
    /// <c>APPLICATION_COMMAND_OPTIONS_NAME_INVALID: Option name name is already used</c>.
    /// Сейчас используется <c>WithAutocomplete(true)</c> + динамические подсказки
    /// в <see cref="VampireRollAutocompleteHandler"/>: пользователь видит русское
    /// название, а в обработчик приходит <c>Key</c> записи.
    /// </remarks>
    private static SlashCommandBuilder BuildChoiceCommand(
        string name, string description,
        IReadOnlyList<(string Label, string Value)> _choices)
    {
        return new SlashCommandBuilder()
            .WithName(name)
            .WithDescription(description)
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("name")
                .WithDescription(
                    $"Название или ключ (доступно {_choices.Count} записей; " +
                    "можно начать вводить — бот покажет подсказки).")
                .WithType(ApplicationCommandOptionType.String)
                .WithRequired(true)
                .WithAutocomplete(true));
    }

    public Task<bool> DispatchAsync(SocketSlashCommand command)
    {
        return command.Data.Name switch
        {
            "v_damage" => HandleDamageAsync(command),
            "v_combat_help" => HandleHelpAsync(command),
            "v_maneuver" => HandleManeuverAsync(command),
            "v_weapon" => HandleWeaponAsync(command),
            "v_armor" => HandleArmorAsync(command),
            "v_soak" => HandleSoakAsync(command),
            _ => UnknownAsync(command),
        };
    }

    private static async Task<bool> HandleDamageAsync(SocketSlashCommand command)
    {
        // Бросок можно выполнить в любом канале сервера (пост — в канале
        // вызова); DM запрещён — модуль серверный. Гейт это и проверяет.
        if (!await VampireRollChannelPublisher.GateSlashChannelAsync(command))
            return true;

        // attack всегда обязателен.
        if (!TryGetInt(command, "attack", out var attack))
        {
            await RespondEphemeralAsync(command, 
                "Параметр `attack` должен быть целым числом " +
                "(количество успехов проверки атаки, не число кубиков).",
                ephemeral: true);
            return true;
        }
        if (attack < 0)
        {
            await RespondEphemeralAsync(command, 
                "Параметр `attack` не может быть отрицательным " +
                "(это количество успехов проверки атаки).",
                ephemeral: true);
            return true;
        }

        var maneuverKey = TryGetString(command, "манёвр")?.Trim();
        var weaponKey = TryGetString(command, "оружие")?.Trim();
        var hasBase = TryGetInt(command, "base", out var baseVal);
        var damageTypeRaw = TryGetString(command, "damage_type");
        var label = TryGetString(command, "label");

        // Конфликт: пользователь указал и манёвр, и (base / damage_type).
        var hasManualOverride = hasBase || !string.IsNullOrWhiteSpace(damageTypeRaw);
        if (!string.IsNullOrEmpty(maneuverKey) && hasManualOverride)
        {
            await RespondEphemeralAsync(command, 
                "Указаны и `манёвр`, и `base`/`damage_type`. " +
                "Выбери что-то одно: либо манёвр (бот сам подставит базу и тип), " +
                "либо ручные `base`+`damage_type`.",
                ephemeral: true);
            return true;
        }

        // Резолвим источник базы и тип урона.
        int resolvedBase;
        string resolvedDamageTypeKey; // "light" | "aggravated" | "deadly"
        Maneuver? resolvedManeuver = null;
        Weapon? resolvedWeapon = null;

        if (!string.IsNullOrEmpty(maneuverKey))
        {
            // Ищем манёвр в объединённом списке ближнего и дистанционного боя.
            resolvedManeuver =
                Maneuver.Find(VampireManeuverCatalog.Melee, maneuverKey)
                ?? Maneuver.Find(VampireManeuverCatalog.Ranged, maneuverKey);

            if (resolvedManeuver == null)
            {
                await RespondEphemeralAsync(command, 
                    $"Манёвр «{maneuverKey}» не найден. Используй автокомплит.",
                    ephemeral: true);
                return true;
            }

            // Парсим формулу урона.
            switch (resolvedManeuver.DamageFormula.Trim())
            {
                case "Сила":
                    // «Сила» — чистая Сила активного персонажа.
                    var str = await ResolveActiveStrengthAsync(command);
                    if (str < 0)
                    {
                        await RespondEphemeralAsync(command, 
                            "Манёвр «Сила» требует активного персонажа с заполненной Силой.",
                            ephemeral: true);
                        return true;
                    }
                    resolvedBase = str;
                    break;

                case "Оружие":
                    // Требуется опция `оружие`.
                    if (string.IsNullOrEmpty(weaponKey))
                    {
                    await RespondEphemeralAsync(command, 
                        $"Манёвр «{resolvedManeuver.Name}» требует указания оружия. " +
                        "Добавь опцию `оружие`.",
                        ephemeral: true);
                    return true;
                    }
                    resolvedWeapon = ResolveWeapon(weaponKey);
                    if (resolvedWeapon == null)
                    {
                        await RespondEphemeralAsync(command, 
                        $"Оружие «{weaponKey}» не найдено. Используй автокомплит.",
                        ephemeral: true);
                    return true;
                    }
                    resolvedBase = ResolveBaseFromWeapon(resolvedWeapon);
                    if (resolvedWeapon.DamageFormulaKind == WeaponDamageKind.StrengthPlus)
                    {
                    var s2 = await ResolveActiveStrengthAsync(command);
                    if (s2 < 0)
                    {
                        await RespondEphemeralAsync(command, 
                            $"Оружие «{resolvedWeapon.Name}» требует активного персонажа.",
                            ephemeral: true);
                        return true;
                    }
                    resolvedBase += s2;
                    }
                    break;

                case "—":
                case "Особый":
                    await RespondEphemeralAsync(command, 
                    $"Манёвр «{resolvedManeuver.Name}» не наносит урона числом — " +
                    "это защитное или особое действие.",
                    ephemeral: true);
                    return true;

                default:
                    // Пытаемся распарсить «Сила+N», «Сила + N», «N».
                    if (!TryParseDamageFormula(resolvedManeuver.DamageFormula,
                        out var fixedPart, out var usesStrength))
                    {
                    await RespondEphemeralAsync(command, 
                        $"Не удалось разобрать формулу урона «{resolvedManeuver.DamageFormula}» " +
                        $"для манёвра «{resolvedManeuver.Name}». " +
                        "Укажи `base` и `damage_type` вручную.",
                        ephemeral: true);
                    return true;
                    }

                    if (usesStrength)
                    {
                    // «Сила + N»: база = Сила персонажа + N.
                    var s = await ResolveActiveStrengthAsync(command);
                    if (s < 0)
                    {
                        await RespondEphemeralAsync(command, 
                            $"Манёвр «{resolvedManeuver.Name}» использует Силу, " +
                            "но активный персонаж не привязан.",
                            ephemeral: true);
                        return true;
                    }
                    resolvedBase = s + (fixedPart ?? 0);
                    }
                    else
                    {
                    // Просто число.
                    resolvedBase = fixedPart ?? 0;
                    }
                    break;
            }

            resolvedDamageTypeKey = MapDamageTypeToKey(resolvedManeuver.DamageKind);
        }
        else if (!string.IsNullOrEmpty(weaponKey) && !hasBase)
        {
            // Оружие без манёвра — фиксированная база.
            resolvedWeapon = ResolveWeapon(weaponKey);
            if (resolvedWeapon == null)
            {
                await RespondEphemeralAsync(command, 
                    $"Оружие «{weaponKey}» не найдено. Используй автокомплит.",
                    ephemeral: true);
                return true;
            }
            resolvedBase = ResolveBaseFromWeapon(resolvedWeapon);
            resolvedDamageTypeKey = MapDamageTypeToKey(resolvedWeapon.DamageType);
        }
        else if (hasBase)
        {
            // Ручной режим.
            if (baseVal < 0)
            {
                await RespondEphemeralAsync(command, 
                    "Параметр `base` не может быть отрицательным.",
                    ephemeral: true);
                return true;
            }
            resolvedBase = baseVal;
            resolvedDamageTypeKey = string.IsNullOrWhiteSpace(damageTypeRaw) ? "light" : damageTypeRaw;
        }
        else
        {
            await RespondEphemeralAsync(command, 
                "Укажи либо `манёвр` (и при необходимости `оружие`), либо `base` + `damage_type`.",
                ephemeral: true);
            return true;
        }

        if (resolvedBase < 0)
        {
            await RespondEphemeralAsync(command, 
                "Итоговая база урона не может быть отрицательной.",
                ephemeral: true);
            return true;
        }

        VampireCombatDamageResolver.Pool pool;
        try
        {
                    // Бонус манёвра «к пулу» (например, «Короткая очередь» = +2d10, V20 стр. 291 + 299).
                    // Подмешивается на уровне ComputePool — это фиксированная добавка в d10,
                    // а НЕ модификатор к броскам атаки (это поле Accuracy).
                    var maneuverPoolBonus = resolvedManeuver?.DamagePoolBonus ?? 0;
                    // Accuracy манёвра (например, +1 у «Короткой очереди», V20 стр. 298–299) —
                    // модификатор к броскам **атаки**, не к урону. Бот сам прибавляет
                    // его к введённым успехам атаки, чтобы игрок не считал вручную.
                    // Поле Maneuver.Accuracy хранится как «грязное» смещение —
                    // анализируем строку Stat/DamageFormula; чтобы не плодить поля,
                    // пока читаем через рефлексию (приватный геттер), см.ниже.
                    var maneuverAccuracy = 0;
                    if (resolvedManeuver != null)
                    {
                        maneuverAccuracy = resolvedManeuver.Accuracy;
                    }
                    var effectiveAttack = Math.Max(0, attack + maneuverAccuracy);
                    pool = VampireCombatDamageResolver.ComputePool(resolvedBase, effectiveAttack, maneuverPoolBonus);
                }
                catch (ArgumentOutOfRangeException ex)
                {
                    await RespondEphemeralAsync(command, $"Параметр вне диапазона: {ex.Message}", ephemeral: true);
                    return true;
                }

        var rng = new SystemRandomAdapter();
        var dice = Enumerable.Range(0, pool.DamagePoolSize)
            .Select(_ => rng.Next(1, 10))
            .ToArray();
        var successes = VampireCombatDamageResolver.CountDamageSuccesses(dice);

        var eb = new EmbedBuilder
        {
            Color = new Color(0xC41E3A),
        };

        // Название: либо манёвр, либо оружие, либо подпись.
        var headerName = !string.IsNullOrWhiteSpace(label)
            ? label
            : resolvedManeuver?.Name
              ?? resolvedWeapon?.Name
              ?? "Нанесение урона";
        eb.AddField("Нанесение урона", headerName, inline: false);

        eb.AddField(
            "Формула",
                    $"база ({pool.BaseManeuver})" +
                    (resolvedManeuver?.Accuracy is var acc and not 0
                        ? $" + точность манёвра ({acc:+#;-#;0})"
                        : "") +
                    (pool.DamagePoolBonus > 0 ? $" + бонус манёвра ({pool.DamagePoolBonus})" : "") +
                    $" + max(0, успехи−1) ({pool.ExcessSuccesses}) = **{pool.DamagePoolSize}**",
                    inline: false);

        eb.AddField("Доп. успехи", pool.ExcessSuccesses.ToString(), inline: true);

        eb.AddField("🎲 Пул урона", $"Сложность 6 → **{successes}** успех(ов)", inline: false);

        var strip = VampireDiceImageProvider.BuildStrip(dice, Array.Empty<int>());
        var damageImages = new List<FileAttachment>();
        if (strip is FileAttachment damageStrip)
        {
            eb.WithImageUrl("attachment://" + damageStrip.FileName);
            damageImages.Add(damageStrip);
        }

        var typeText = resolvedDamageTypeKey switch
        {
            "deadly" => "Тяжёлое повреждение (Х)",
            "aggravated" => "Губительное повреждение (Ж)",
            _ => "Лёгкое повреждение (/)",
        };
        eb.AddField("Тип повреждения", typeText, inline: true);

        eb.Footer = new EmbedFooterBuilder
        {
            Text = "Vampire: the Masquerade V20, стр. 291–292.",
        };

        // Публичный defer строго перед публикацией: первый followup после
        // type-5 дефера Discord редактирует loading-сообщение, и его видимость
        // наследуется от дефера (эфемерность followup'а при этом игнорируется).
        // Раньше здесь был эфемерный defer — из-за этого пост с результатом
        // виден только вызвавшему. Ошибки валидации выше идут Respond'ом до
        // дефера и остаются приватными. Публикация (REST) — самая долгая
        // часть пути, её и защищает дефер в 3-секундном окне.
        try { await command.DeferAsync(); }
        catch
        {
            // Токен истёк — PublishAsync вернёт null и залогирует.
        }

        if (await VampireRollChannelPublisher.PublishAsync(command, eb.Build(), null, damageImages) == null)
            return true;
        return true;
    }

    /// <summary>
    /// Ephemeral-ответ, безопасный при уже сделанном defer:
    /// RespondAsync до дефера, FollowupAsync — после него.
    /// Параметр ephemeral оставлен для совместимости с исходными вызовами
    /// RespondAsync (все вызовы в HandleDamageAsync передают ephemeral: true).
    /// </summary>
    private static async Task RespondEphemeralAsync(SocketSlashCommand command, string text, bool ephemeral = true)
    {
        try
        {
            if (command.HasResponded)
                await command.FollowupAsync(text, ephemeral: ephemeral);
            else
                await command.RespondAsync(text, ephemeral: ephemeral);
        }
        catch (Discord.Net.HttpException)
        {
            // Токен взаимодействия истёк / unknown interaction — тихо глотаем.
        }
    }

    /// <summary>
    /// Достаёт Силу активного персонажа. Возвращает -1, если активного чарника нет
    /// или Сила не заполнена.
    /// </summary>
    private static async Task<int> ResolveActiveStrengthAsync(SocketSlashCommand command)
    {
        var lookup = RollContext.ActiveCharacterLookup;
        if (lookup == null || !command.GuildId.HasValue) return -1;
        var active = await lookup(command.GuildId.Value, command.User.Id);
        if (active == null || active.Character == null) return -1;
        // Сила = Шаг 2 + freebie-бонус Шага 5. Хранится в AttributesStruct,
        // а Attributes — это ТОЛЬКО freebie-бонусы, поэтому брать надо итог.
        var strength = active.Character.GetAttributeValue("Сила");
        return strength > 0 ? strength : -1;
    }

    /// <summary>
    /// Ищет оружие по ключу в списке ближнего и дистанционного оружия.
    /// </summary>
    private static Weapon? ResolveWeapon(string key)
    {
        foreach (var w in VampireManeuverCatalog.MeleeWeapons)
            if (w.Key == key) return w;
        foreach (var w in VampireManeuverCatalog.RangedWeapons)
            if (w.Key == key) return w;
        return null;
    }

    /// <summary>
    /// Возвращает числовую базу урона для оружия. Для StrengthPlus — N (без Силы,
    /// потому что Сила прибавляется отдельно в формуле манёвра).
    /// </summary>
    private static int ResolveBaseFromWeapon(Weapon w)
    {
        // У оружия DamageBase уже содержит фиксированную часть: «Сила+2» → 2.
        return w.DamageBase;
    }

    /// <summary>
    /// Парсит формулу урона. Возвращает true, если получилось.
    /// <list type="bullet">
    ///   <item>«Сила» → fixedPart=null, usesStrength=true (но этот случай обработан отдельно).</item>
    ///   <item>«Сила + N» → fixedPart=N, usesStrength=true.</item>
    ///   <item>«N» → fixedPart=N, usesStrength=false.</item>
    /// </list>
    /// </summary>
    private static bool TryParseDamageFormula(
        string formula, out int? fixedPart, out bool usesStrength)
    {
        fixedPart = null;
        usesStrength = false;
        if (string.IsNullOrWhiteSpace(formula)) return false;
        var f = formula.Trim();

        // Только число.
        if (int.TryParse(f, out var justNumber))
        {
            fixedPart = justNumber;
            return true;
        }

        // «Сила» или «Сила+N» или «Сила + N».
        if (f.StartsWith("Сила", StringComparison.OrdinalIgnoreCase))
        {
            var rest = f.Substring("Сила".Length).Trim();
            if (string.IsNullOrEmpty(rest))
            {
                usesStrength = true;
                return true;
            }
            rest = rest.TrimStart('+', ' ').Trim();
            if (int.TryParse(rest, out var n))
            {
                fixedPart = n;
                usesStrength = true;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Маппинг <see cref="DamageType"/> → ключ команды <c>/v_damage</c>.
    /// </summary>
    /// <remarks>
    /// В <c>/v_damage</c> ключи: <c>light</c> = лёгкие (/), <c>deadly</c> = тяжёлые (X),
    /// <c>aggravated</c> = губительные (Ж). Внутренний <see cref="DamageType"/>
    /// совпадает с этим разбиением по сути, но имена в нём: Bashing / Lethal / Aggravated.
    /// </remarks>
    private static string MapDamageTypeToKey(DamageType t) => t switch
    {
        DamageType.Bashing => "light",
        DamageType.Lethal => "deadly",
        DamageType.Aggravated => "aggravated",
        _ => "light",
    };

    /// <summary>
    /// /v_soak — проверка на прочность по V20 стр. 292 и
    /// files/v20-damage-soak-rules-v1.md. Бросок идёт через гибрид
    /// (RollV5 + EvaluateHybrid без специализации). Результат НЕ применяется
    /// к треку здоровья: остаток игрок заносит кнопками панели здоровья.
    /// </summary>
    private static async Task<bool> HandleSoakAsync(SocketSlashCommand command)
    {
        // Бросок можно выполнить в любом канале сервера (пост — в канале
        // вызова); DM запрещён — модуль серверный. Гейт это и проверяет.
        if (!await VampireRollChannelPublisher.GateSlashChannelAsync(command))
            return true;

        if (!TryGetInt(command, "урон", out var rawDamage) || rawDamage < 0)
        {
            await RespondEphemeralAsync(command, "Параметр `урон` — целое неотрицательное число (0..30).");
            return true;
        }
        if (rawDamage > 30)
        {
            await RespondEphemeralAsync(command, "Параметр `урон` не может превышать 30.");
            return true;
        }
        var typeKey = TryGetString(command, "тип");
        var damageType = typeKey switch
        {
            "deadly" => DamageType.Lethal,
            "aggravated" => DamageType.Aggravated,
            _ => DamageType.Bashing,
        };
        var armorKey = TryGetString(command, "броня")?.Trim();
        ArmorClass? armor = null;
        if (!string.IsNullOrEmpty(armorKey))
        {
            try
            {
                armor = VampireSoakModal.ResolveArmor(armorKey);
            }
            catch (ArgumentException ex)
            {
                await RespondEphemeralAsync(command, ex.Message);
                return true;
            }
            if (armor == null)
            {
                await RespondEphemeralAsync(command,
                    $"Броня «{armorKey}» не найдена. Используй автокомплит.");
                return true;
            }
        }

        var lookup = RollContext.ActiveCharacterLookup;
        if (lookup == null || !command.GuildId.HasValue)
        {
            await RespondEphemeralAsync(command,
                "Поглощение по листу работает только на сервере и требует активного чарника. " +
                "Сначала используй /v_bind в канале.");
            return true;
        }
        var active = await lookup(command.GuildId.Value, command.User.Id);
        if (active == null || active.Character == null)
        {
            await RespondEphemeralAsync(command,
                "Не нашёл активного персонажа. Используй /v_bind на сервере.");
            return true;
        }

        var result = VampireSoakResolver.Resolve(active.Character, rawDamage, damageType, armor, new SystemRandomAdapter());

        BotLogger.Info(LogCategory.VtM,
            $"[Soak][SLASH] char={active.Character.CharacterId} user={command.User.Id} type={damageType} raw={rawDamage} " +
            $"pool={result.PoolSize} (Вын={result.Stamina} Стойк={result.Fortitude} броня={result.ArmorProtection}) " +
            $"neutralized={result.Neutralized} remaining={result.Remaining}");

        var eb = new EmbedBuilder { Color = new Color(0x2E7D32) };
        var ownerName = string.IsNullOrWhiteSpace(active.Character.CharacterName)
            ? "персонаж"
            : active.Character.CharacterName;
        eb.Title = $"🛡 Поглощение — {ownerName}";
        eb.AddField("Входящий урон", $"{result.RawDamage} — {DamageTypeName(damageType)}", inline: true);
        eb.AddField("Пул поглощения",
            result.Soakable
                ? $"**{result.PoolSize}** = Вын {result.Stamina} + Стойк {result.Fortitude}" +
                  (result.ArmorProtection > 0 ? $" + броня {result.ArmorProtection}" : "")
                : "—", inline: true);
        eb.AddField("Сложность", VampireSoakResolver.SoakDifficulty.ToString(), inline: true);

        var soakImages = new List<FileAttachment>();
        if (result.Roll != null && result.Evaluation != null)
        {
            var soakStrip = VampireDiceImageProvider.BuildStrip(
                result.RollRegular(), result.RollHunger());
            if (soakStrip is FileAttachment soakStripFile)
            {
                eb.WithImageUrl("attachment://" + soakStripFile.FileName);
                soakImages.Add(soakStripFile);
            }
            var outcomeLine = result.Evaluation.Outcome switch
            {
                HybridOutcome.MessyTriumph => "🩸 Кровавый триумф — нейтрализованы все сырые успехи",
                HybridOutcome.MessyFailure => "🩸 Кровавый провал — поглощение не нейтрализовало ни одного уровня",
                _ => "—",
            };
            eb.AddField("Кровавая проверка", outcomeLine, inline: false);
        }
        else
        {
            eb.AddField("Бросок", result.NotSoakableReason ?? "—", inline: false);
        }
        eb.AddField("Нейтрализовано", result.Soakable ? $"{result.Neutralized} из {result.RawDamage}" : "0", inline: true);
        eb.AddField("Осталось занести",
            result.Halved
                ? $"**{result.Remaining}** (башинг: остаток ({result.RawDamage}−{result.Neutralized}) делится пополам)"
                : $"**{result.Remaining}**", inline: false);
        if (result.Note != null)
            eb.AddField("Примечание", result.Note, inline: false);
        eb.Footer = new EmbedFooterBuilder
        {
            Text = "Занеси остаток кнопками панели здоровья (/, Х, Ж). V20 стр. 292-293, 305.",
        };

        // Публичный defer строго перед публикацией: первый followup после
        // type-5 дефера Discord редактирует loading-сообщение, и его видимость
        // наследуется от дефера (эфемерность followup'а при этом игнорируется).
        // Раньше здесь был эфемерный defer — из-за этого пост с результатом
        // виден только вызвавшему. Ошибки валидации выше идут Respond'ом до
        // дефера и остаются приватными. Публикация (REST) — самая долгая
        // часть пути, её и защищает дефер в 3-секундном окне.
        try { await command.DeferAsync(); }
        catch
        {
            // Токен истёк — PublishAsync вернёт null и залогирует.
        }

        if (await VampireRollChannelPublisher.PublishAsync(command, eb.Build(), null, soakImages) == null)
            return true;
        return true;
    }

    private static string DamageTypeName(DamageType t) => t switch
    {
        DamageType.Lethal => "тяжёлый урон (Х)",
        DamageType.Aggravated => "губительный урон (Ж)",
        _ => "лёгкий урон (/)",
    };

    private static async Task<bool> HandleHelpAsync(SocketSlashCommand command)
    {
        if (TryGetInt(command, "page", out var page))
        {
            if (page < 1) page = 1;
            if (page > VampireCombatDamageResolver.HelpPageCount)
                page = VampireCombatDamageResolver.HelpPageCount;
        }
        else
        {
            page = 1;
        }
        var eb = BuildHelpEmbed(page);
        var components = BuildHelpNav(page);
        await command.RespondAsync(embed: eb, components: components, ephemeral: true);
        return true;
    }

    /// <summary>
    /// Собрать embed одной страницы справки по боевой механике V20.
    /// </summary>
    public static Embed BuildHelpEmbed(int page)
    {
        var lines = VampireCombatDamageResolver.BuildHelpPage(page);
        var eb = new EmbedBuilder
        {
            Title = VampireCombatDamageResolver.HelpPageTitle(page),
            Color = new Color(0x808080),
        };
        eb.Description = string.Join("\n", lines);
        eb.Footer = new EmbedFooterBuilder
        {
            Text = "VtM V20, печатные стр. 290–302.",
        };
        return eb.Build();
    }

    /// <summary>
    /// Кнопки ◀ / ▶ для переключения страниц справки.
    /// CustomId вида <c>vcombat_help:{page}</c> обрабатывается
    /// в <see cref="Program.HandleButtonExecuted"/>.
    /// </summary>
    public static MessageComponent BuildHelpNav(int page)
    {
        var prevPage = page <= 1 ? VampireCombatDamageResolver.HelpPageCount : page - 1;
        var nextPage = page >= VampireCombatDamageResolver.HelpPageCount ? 1 : page + 1;
        var b = new ComponentBuilder();
        b.WithButton("◀ Назад", $"vcombat_help:{prevPage}", ButtonStyle.Secondary,
            disabled: false);
        b.WithButton($"{page}/{VampireCombatDamageResolver.HelpPageCount}",
            "vcombat_help_cur", ButtonStyle.Secondary, disabled: true);
        b.WithButton("▶ Вперёд", $"vcombat_help:{nextPage}", ButtonStyle.Secondary,
            disabled: false);
        return b.Build();
    }

    private static async Task<bool> HandleManeuverAsync(SocketSlashCommand command)
    {
        var key = TryGetString(command, "name");
        if (string.IsNullOrWhiteSpace(key))
        {
            await command.RespondAsync("Укажите название манёвра.", ephemeral: true);
            return true;
        }

        var melee = VampireManeuverCatalog.FindMelee(key);
        var ranged = VampireManeuverCatalog.FindRanged(key);
        var m = melee ?? ranged;
        if (m == null)
        {
            await command.RespondAsync($"Манёвр «{key}» не найден.", ephemeral: true);
            return true;
        }

        var eb = new EmbedBuilder
        {
            Title = $"🤜 {m.Name}",
            Color = new Color(0xC41E3A),
        };
        eb.AddField("Параметры", m.Stat, inline: false);
        eb.AddField("Точность", FormatSigned(m.Accuracy), inline: true);
        eb.AddField("Урон", m.DamageFormula, inline: true);
        if (m.Notes != null)
        {
            eb.AddField("Примечания", m.Notes, inline: false);
        }
        eb.Footer = new EmbedFooterBuilder { Text = "VtM V20, печатные стр. 293–299." };
        await command.RespondAsync(embed: eb.Build(), ephemeral: true);
        return true;
    }

    private static async Task<bool> HandleWeaponAsync(SocketSlashCommand command)
    {
        var key = TryGetString(command, "name");
        if (string.IsNullOrWhiteSpace(key))
        {
            await command.RespondAsync("Укажите название оружия.", ephemeral: true);
            return true;
        }

        var w = VampireManeuverCatalog.FindWeapon(key);
        if (w == null)
        {
            await command.RespondAsync($"Оружие «{key}» не найдено.", ephemeral: true);
            return true;
        }

        var eb = new EmbedBuilder
        {
            Title = $"🗡 {w.Name}",
            Color = new Color(0xC41E3A),
        };
        eb.AddField("Урон", w.DamageFormula, inline: true);
        eb.AddField("Скрытное ношение", w.Concealment, inline: true);
        if (w.Range > 0)
        {
            eb.AddField("Дистанция", $"{w.Range} м (макс {w.MaxRange})", inline: true);
            eb.AddField("Скорострельность", w.RateOfFire.ToString(), inline: true);
            eb.AddField("Боезапас", w.Magazine.ToString(), inline: true);
        }
        if (w.Notes != null)
        {
            eb.AddField("Примечания", w.Notes, inline: false);
        }
        eb.Footer = new EmbedFooterBuilder { Text = "VtM V20, стр. 310-311." };
        await command.RespondAsync(embed: eb.Build(), ephemeral: true);
        return true;
    }

    private static async Task<bool> HandleArmorAsync(SocketSlashCommand command)
    {
        var key = TryGetString(command, "name");
        if (string.IsNullOrWhiteSpace(key))
        {
            await command.RespondAsync("Укажите класс брони.", ephemeral: true);
            return true;
        }

        var a = VampireManeuverCatalog.FindArmor(key);
        if (a == null)
        {
            await command.RespondAsync($"Класс брони «{key}» не найден.", ephemeral: true);
            return true;
        }

        var eb = new EmbedBuilder
        {
            Title = $"🛡 {a.Name}",
            Color = new Color(0x808080),
        };
        eb.AddField("Показатель брони", a.Protection.ToString(), inline: true);
        eb.AddField("Модификатор удобства", FormatSigned(a.ComfortModifier), inline: true);
        eb.Description =
            "Показатель брони прибавляется к пулу прочности от лёгких, тяжёлых и губительных " +
            "(клыки/когти). Не защищает от огня/солнца. Удобство снижает пулы на ловкость.";
        eb.Footer = new EmbedFooterBuilder { Text = "VtM V20, стр. 300." };
        await command.RespondAsync(embed: eb.Build(), ephemeral: true);
        return true;
    }

    private static async Task<bool> UnknownAsync(SocketSlashCommand command)
    {
        await command.RespondAsync("Неизвестная команда.", ephemeral: true);
        return true;
    }

    private static string FormatSigned(int v) => v switch
    {
        > 0 => $"+{v}",
        < 0 => v.ToString(),
        _ => "0",
    };

    private static IReadOnlyList<(string Label, string Value)> ManeuverChoices()
    {
        var list = new List<(string, string)>();
        foreach (var m in VampireManeuverCatalog.Melee)
            list.Add((m.Name, m.Key));
        foreach (var m in VampireManeuverCatalog.Ranged)
            list.Add((m.Name, m.Key));
        return list;
    }

    private static IReadOnlyList<(string Label, string Value)> WeaponChoices()
    {
        var list = new List<(string, string)>();
        foreach (var w in VampireManeuverCatalog.MeleeWeapons)
            list.Add((w.Name, w.Key));
        foreach (var w in VampireManeuverCatalog.RangedWeapons)
            list.Add((w.Name, w.Key));
        return list;
    }

    private static IReadOnlyList<(string Label, string Value)> ArmorChoices()
    {
        var list = new List<(string, string)>();
        foreach (var a in VampireManeuverCatalog.Armor)
            list.Add((a.Name, a.Key));
        return list;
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
}
