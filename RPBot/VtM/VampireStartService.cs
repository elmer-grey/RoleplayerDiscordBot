using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM;

/// <summary>
/// Пошаговая инициализация VtM-модуля на сервере. Вызывается из
/// <c>/vampire_start</c>:
/// <list type="number">
///   <item><b>Шаг 1.</b> Проверка <see cref="ServerConfig.VtMRollChannelID"/>.
///         Если 0 — стоп, инструкция, как задать канал.</item>
///   <item><b>Шаг 2.</b> Работа с JSON-справочниками: копирование
///         шаблона <c>weapons.json</c> при первом запуске + апгрейд
///         всех каталогов из embedded-ресурсов (по полю
///         <c>schema_version</c>): расстройства, клановые изъяны, оружие.
///         Если на диске файл старее embedded — пересеивается целиком.
///         Не требует Discord API — только диск.</item>
///   <item><b>Шаг 3.</b> Отправка тестового персонажа в DM тому, кто вызвал команду.</item>
///   <item><b>Шаг 4.</b> Тестовый бросок в VtMRollChannel.</item>
/// </list>
/// </summary>
public static class VampireStartService
{
    /// <summary>
    /// Id DM-сообщения с тестовым листом для каждого пользователя.
    /// При повторном <c>/vampire_start</c> предыдущее сообщение удаляется,
    /// чтобы DM не замусоривались. Хранится в памяти процесса — после
    /// рестарта бота старые сообщения остаются, но новые не плодятся.
    /// </summary>
    private static readonly ConcurrentDictionary<ulong, ulong> TestSheetDmMessageIds = new();

    public sealed class StartResult
    {
        /// <summary>Список событий по каталогам для шага 2 (диагностика).</summary>
        public System.Collections.Generic.List<(string Catalog, CatalogUpdater.UpgradeResult Result)> Upgrades { get; } = new();
        public bool StoppedAtVtMRollCheck { get; set; }
        public bool DmSent { get; set; }
        public bool TestRollPosted { get; set; }
        public string? ChannelName { get; set; }
        public string? Error { get; set; }

        public string ToHumanLines()
        {
            var lines = new System.Collections.Generic.List<string>();

            if (StoppedAtVtMRollCheck)
            {
                lines.Add("❌ Инициализация остановлена на шаге 1.");
                lines.Add("");
                lines.Add("**Шаг 1 — задать канал для VtM-бросков:**");
                lines.Add("1. Создайте канал, куда бот будет публиковать броски.");
                lines.Add("2. В Discord ПКМ по каналу → «Копировать ID канала».");
                linesAddHelp(lines);
                lines.Add("После задания канала снова выполните `/vampire_start`.");
                return string.Join("\n", lines);
            }
            if (Error != null)
            {
                lines.Add($"❌ Ошибка: {Error}");
                return string.Join("\n", lines);
            }

            // Шаг 1 — VtMRollChannel задан.
            lines.Add($"✅ **Шаг 1** — VtMRollChannel задан: <#{VtMRollChannelIdSnapshot}>.");

            // Шаг 2 — JSON-справочники: галочка + список файлов одним блоком,
            // без отдельных эмодзи-маркеров (только `✅` на самом шаге).
            // Каждая строка рассказывает, ЧТО ИМЕННО бот сделал с файлом
            // (а не просто «актуален»): скопировал / обновил / проверил /
            // оставил как есть.
            lines.Add("✅ **Шаг 2** — JSON-справочники:");
            if (Upgrades.Count > 0)
            {
                foreach (var (catalog, r) in Upgrades)
                {
                    var word = r switch
                    {
                        CatalogUpdater.UpgradeResult.Upgraded => "обновлён с предыдущей версии до текущей",
                        CatalogUpdater.UpgradeResult.Seeded => "создан впервые из шаблона сборки",
                        CatalogUpdater.UpgradeResult.UpToDate => "проверен, версия совпадает — без изменений",
                        CatalogUpdater.UpgradeResult.DowngradeRefused => "на диске новее, чем в сборке — оставлено без изменений",
                        CatalogUpdater.UpgradeResult.ResourceMissing => "шаблон в сборке не найден — файл не тронут",
                        _ => r.ToString(),
                    };
                    lines.Add($"• `{catalog}` — {word}.");
                }
            }
            else
            {
                lines.Add("(апгрейд не выполнялся)");
            }

            // Шаг 3 — тестовый персонаж в DM.
            lines.Add(DmSent
                ? "✅ **Шаг 3** — тестовый персонаж отправлен в ЛС."
                : "⚠️ **Шаг 3** — не удалось отправить ЛС (проверьте, что ЛС открыты).");

            // Шаг 4 — тестовый бросок в VtMRollChannel.
            if (TestRollPosted)
                lines.Add($"✅ **Шаг 4** — тестовый бросок опубликован в <#{VtMRollChannelIdSnapshot}>.");
            else if (ChannelName != null)
                lines.Add($"⚠️ **Шаг 4** — канал <#{VtMRollChannelIdSnapshot}> недоступен.");
            return string.Join("\n", lines);
        }

        private static void linesAddHelp(System.Collections.Generic.List<string> lines)
        {
            lines.Add("3. Выполните `/set_server_property key:vtm_roll_channel value:<ID>` "
                + "(или в BotUI: `set vtm_roll_channel <ID>`).");
            lines.Add("");
            lines.Add("> Подсказка: ID канала — это длинное число, например `123456789012345678`.");
        }
    }

    /// <summary>
    /// Технический снимок ID канала для отчёта. Заполняется внутри
    /// <see cref="RunAsync"/> до того, как сообщение уходит пользователю.
    /// </summary>
    public static ulong? VtMRollChannelIdSnapshot { get; private set; }

    /// <summary>
    /// Выполнить пошаговую инициализацию.
    /// </summary>
    /// <param name="command">Slash-команда, вызвавшая инициализацию.</param>
    /// <param name="cfg">Текущий <see cref="ServerConfig"/> для гильдии.</param>
    /// <param name="ct">Cancellation.</param>
    public static async Task<StartResult> RunAsync(
        SocketSlashCommand command, ServerConfig cfg, System.Threading.CancellationToken ct)
    {
        var result = new StartResult();

        // ─── Шаг 1. Проверка VtMRollChannelID. ──────────────────────────
        // Без канала бот не сможет публиковать тестовый бросок на шаге 4 —
        // останавливаемся с подсказкой. Каталоги данных обрабатываем
        // ПОСЛЕ этой проверки (нужен хоть какой-то валидный cfg).
        if (cfg.VtMRollChannelID == 0UL)
        {
            result.StoppedAtVtMRollCheck = true;
            return result;
        }
        VtMRollChannelIdSnapshot = cfg.VtMRollChannelID;

        // ─── Шаг 2. JSON-справочники. ──────────────────────────────────
        // Один проход на каждый каталог: UpgradeIfStale сам делает
        // первичный seed при отсутствии файла (возвращает Seeded),
        // иначе — Upgraded/UpToDate/DowngradeRefused/ResourceMissing.
        // Никакого отдельного EnsureSeeded не требуется — это бы
        // привело к двойной проверке диска и двойной строке в выводе.
        // Шаг целиком не требует Discord API — только диск.
        result.Upgrades.Add(("derangements", VampireDerangementCatalog.UpgradeIfStale()));
        result.Upgrades.Add(("clan_flaws", VampireClanFlawCatalog.UpgradeIfStale()));
        result.Upgrades.Add(("weapons", VampireWeaponsCatalog.UpgradeIfStale()));
        result.Upgrades.Add(("specialization_examples", VampireSpecializationCatalog.UpgradeIfStale()));
        result.Upgrades.Add(("help_archetypes", VampireHelpArchetypeCatalog.UpgradeIfStale()));
        result.Upgrades.Add(("help_attributes", VampireHelpAttributesCatalog.UpgradeIfStale()));
        result.Upgrades.Add(("help_backgrounds", VampireHelpBackgroundsCatalog.UpgradeIfStale()));
        result.Upgrades.Add(("help_disciplines", VampireHelpDisciplinesCatalog.UpgradeIfStale()));
        result.Upgrades.Add(("help_virtues", VampireHelpVirtuesCatalog.UpgradeIfStale()));
        result.Upgrades.Add(("help_willpower_health", VampireHelpWillpowerHealthCatalog.UpgradeIfStale()));

        // ─── Шаг 3. Тестовый персонаж в DM. ──────────────────────────────
        var dm = await command.User.CreateDMChannelAsync();
        var testChar = BuildTestCharacter(command.User);
        var eb = VampireSheetEmbed.Build(testChar);

        // Удаляем предыдущий тестовый лист этого пользователя, чтобы DM
        // не замусоривались при повторных /vampire_start. Бот может
        // удалять только свои сообщения — а id в TestSheetDmMessageIds
        // это и есть наши сообщения (мы их сами туда положили после
        // SendMessageAsync). Сообщения пользователя бот удалить не может
        // (ограничение Discord API); пользователь сам чистит их у себя
        // на стороне клиента.
        if (TestSheetDmMessageIds.TryGetValue(command.User.Id, out var prevId))
        {
            try
            {
                var prev = await dm.GetMessageAsync(prevId);
                if (prev is IUserMessage um)
                {
                    await um.DeleteAsync();
                }
            }
            catch
            {
                // Сообщение уже удалено пользователем или DM недоступен.
            }
            TestSheetDmMessageIds.TryRemove(command.User.Id, out _);
        }

        try
        {
            var sent = await dm.SendMessageAsync(
                "👋 Привет! Это **тестовый персонаж** — посмотри, как будет выглядеть лист.",
                embed: eb);
            TestSheetDmMessageIds[command.User.Id] = sent.Id;
            result.DmSent = true;
        }
        catch (Discord.Net.HttpException)
        {
            result.DmSent = false;
        }

        // ─── Шаг 4. Тестовый бросок в VtMRollChannel. ───────────────────
        // Используем PublishForStartAsync вместо PublishAsync(command, ...),
        // потому что PublishAsync делает command.RespondAsync внутри,
        // а slash уже задеферен в VampireStartSlashModule — повторный
        // ack кидает InvalidOperationException
        // ("Cannot respond twice to the same interaction").
        var (rollEb, rollAttachments) = BuildTestRollEmbed(command.User);
        var rollResult = await VampireRollChannelPublisher.PublishForStartAsync(
            command.GuildId!.Value, rollEb, rollAttachments);
        result.TestRollPosted = rollResult.IsPublished;
        result.ChannelName = rollResult.IsPublished
            ? "VtMRollChannel"
            : rollResult.Status switch
            {
                VampireRollChannelPublisher.StartPublishStatus.ChannelNotConfigured =>
                    "VtMRollChannel (не задан)",
                VampireRollChannelPublisher.StartPublishStatus.ChannelUnavailable =>
                    $"VtMRollChannel (канал #{rollResult.ChannelId} недоступен)",
                VampireRollChannelPublisher.StartPublishStatus.ConfigMissing =>
                    "VtMRollChannel (конфиг не загружен)",
                VampireRollChannelPublisher.StartPublishStatus.SendFailed =>
                    $"VtMRollChannel (SendMessageAsync упал: {rollResult.ErrorMessage})",
                _ => "VtMRollChannel",
            };

        return result;
    }

    /// <summary>
    /// Собрать полностью заполненного тестового персонажа по правилам V20.
    /// Используется только для <c>/vampire_start</c> — игрок видит, как
    /// выглядит «настоящий» лист (атрибуты 7/5/3, способности 13/9/5,
    /// дисциплина, добродетели, факты, воля, человечность, здоровье).
    /// </summary>
    /// <remarks>
    /// <para>Стартовый набор (пример):</para>
    /// <list type="bullet">
    ///   <item>Клан Ventrue, поколение 9, природа/маска «Архитектор».</item>
    ///   <item>Атрибуты 7/5/3: Физ=7 (Сила 4, Ловкость 2, Стойкость 1),
    ///         Соц=5 (Харизма 2, Манипулирование 2, Внешность 1),
    ///         Мент=3 (Восприятие 1, Интеллект 1, Сообразительность 1).</item>
    ///   <item>Способности 13/9/5: Таланты=13 (по 4 в Атлетике, Бдительности,
    ///         Лидерстве; 1 в Запугивании), Навыки=9 (по 3 в Скрытности и
    ///         Этикете; по 1 в Вождении, Фехтовании, Ремесле),
    ///         Знания=5 (по 2 в Оккультизме и Расследовании; 1 в Политике).</item>
    ///   <item>Дисциплина: Доминирование 1 (клановый).</item>
    ///   <item>Добродетели: Совесть 2, Самоконтроль 2, Смелость 2.</item>
    ///   <item>Факты (5/5): Стадо 2, Богатство 1, Союзники 1, Влияние 1.</item>
    ///   <item>Специализация: Ремесло → кузнечное дело.</item>
    ///   <item>Воля = Смелость = 2. Человечность = Совесть + Самоконтроль = 4.</item>
    ///   <item>Здоровье: 7 пустых ячеек (V20 шкала фиксирована).</item>
    ///   <item>Клановый изъян Ventrue: утончённый вкус.</item>
    /// </list>
    /// </remarks>
    private static VampireCharacter BuildTestCharacter(IUser owner) => new()
    {
        CharacterId = Guid.NewGuid(),
        PlayerId = owner.Id,
        PlayerName = owner.Username ?? "",
        CharacterName = VampireWizardCommands.DefaultCharacterName,
        Clan = "Вентру",
        Generation = 9,
        Nature = "Архитектор",
        Demeanor = "Архитектор",
        Concept = "Демонстрация листа VtM V20",
        Archetype = "Архитектор",
        Sire = "Сэр Арчибальд Монтегю",
        Weakness = "Утончённый вкус — Вентру не способен питаться кровью людей низкого социального положения.",

        // Атрибуты: V20 (стр. 84) — у каждой характеристики уже есть 1
        // пункт, поверх распределяется **7/5/3 очков приоритета** между
        // тремя характеристиками одной группы. Потолок старта = 5.
        // Физ = 7: Сила 5 (1+4), Ловкость 3 (1+2), Стойкость 2 (1+1).
        // Соц = 5: Обаяние 4 (1+3), Манипулирование 2 (1+1), Внешность 2 (1+1).
        // Мент = 3: 1+1+1 (приоритет 0 в ментальных, +1 к двум и база
        // третьей — итог 2/2/2).
        AttributesStruct = new VampireAttributes
        {
            Strength = 5,
            Dexterity = 3,
            Stamina = 2,
            Charisma = 4,
            Manipulation = 2,
            Appearance = 2,
            Perception = 2,
            Intelligence = 2,
            Wits = 2,
        },
        AttributesPriority = "PhysicalFirst",

        // Способности 13/9/5 (Таланты/Навыки/Знания).
        // Без применения свободных очков. На Шаге 3 максимум 3 в любой
        // способности (правила V20, см. VampireAbilitiesResolver).
        AbilitiesStruct = new VampireAbilities
        {
            // Таланты = 13: Атлетика 3, Бдительность 3, Лидерство 3,
            // Запугивание 2, Эмпатия 2.
            Атлетика = 3,
            Бдительность = 3,
            Драка = 0,
            Запугивание = 2,
            Красноречие = 0,
            Лидерство = 3,
            УличноеЧутьё = 0,
            Хитрость = 0,
            ШестоеЧувство = 0,
            Эмпатия = 2,
            // Навыки = 9: Скрытность 3, Этикет 3, Фехтование 2, Ремесло 1.
            Вождение = 0,
            Воровство = 0,
            Выживание = 0,
            Исполнение = 0,
            ОбращениеСЖивотными = 0,
            Ремесло = 1,
            Скрытность = 3,
            Стрельба = 0,
            Фехтование = 2,
            Этикет = 3,
            // Знания = 5: Оккультизм 3, Расследование 2.
            ГуманитарныеНауки = 0,
            ЕстественныеНауки = 0,
            Информатика = 0,
            Медицина = 0,
            Оккультизм = 3,
            Политика = 0,
            Расследование = 2,
            Финансы = 0,
            Электроника = 0,
            Юриспруденция = 0,
        },
        AbilitiesPriority = "TalentsFirst",

        // Клановая дисциплина — Доминирование 3 (все 3 пункта клан-старта).
        // Вентру начинает с 1 за клан, но в тест-листе показываем полную
        // шкалу, чтобы админ видел формат «●●●» + специализация.
        Disciplines = new System.Collections.Generic.Dictionary<string, int>
        {
            ["Доминирование"] = 3,
        },

        // Добродетели: V20 (стр. 103) — у каждой добродетели уже есть 1
        // пункт, поверх распределяется **7 очков приоритета** между
        // Совестью/Самоконтролем (Смелость — отдельно, +1 за поколение).
        // Потолок старта = 5. Сумма Совесть+Самоконтроль = 1+1+7 = 9.
        // Тестовый набор: Совесть 5 (1+4), Самоконтроль 4 (1+3),
        // Смелость 1 (база). Сумма = 5+4 = 9.
        Virtues = new System.Collections.Generic.Dictionary<string, int>
        {
            [VampireParameterCatalog.VirtueConscience] = 5,
            [VampireParameterCatalog.VirtueSelfControl] = 4,
            [VampireParameterCatalog.VirtueCourage] = 1,
        },

        // Факты биографии (5 очков): 3 + 1 + 1 = 5.
        // Показываем «3» как максимально допустимый стартовый ранг в одном фоне.
        // Имена — канон V20 (стр. 116-124): Стадо, Богатство, Союзники.
        Backgrounds = new System.Collections.Generic.Dictionary<string, int>
        {
            ["Стадо"] = 3,
            ["Богатство"] = 1,
            ["Союзники"] = 1,
        },

        // Специализации: на характеристики (≥4) и на способности (≥4).
        // Лист показывает специализацию при value ≥ 4.
        Specializations = new System.Collections.Generic.Dictionary<string, string>
        {
            ["Сила"] = "фехтование тяжёлым оружием",
            ["Ремесло"] = "кузнечное дело",
        },

        // Достоинства (Merits) — 7 очков на старте. Имена — канон V20.
        Merits = new System.Collections.Generic.Dictionary<string, int>
        {
            ["Громкое имя"] = 2,
            ["Влиятельный сир"] = 2,
            ["Здоровый вид"] = 2,
        },

        // Недостатки (Flaws) — сумма ≥ 7 пунктов не требуется, выбираются
        // произвольно. В тест-листе — типичный набор Вентру. Имена — канон V20.
        Flaws = new System.Collections.Generic.Dictionary<string, int>
        {
            ["Вспыльчивость"] = 2,
            ["Территориальность"] = 1,
        },

        // Без freebie: ExperienceCurrent=0 (опыт не начислен).
        ExperienceCurrent = 0,
        ExperienceTotal = 0,

        // Hunger (V20): стартует с 1; на Шаге 5 не меняется.
        Hunger = 1,

        // Здоровье: V20 шкала фиксирована на 7 ячеек. Инициализируем явно,
        // чтобы первый же бросок (/vampire_roll и т. п.) не падал с
        // "здоровье не инициализировано".
        Health = new HealthState(VampireFinishingResolver.HealthTrackSize),
    };

    /// <summary>
    /// Собрать embed «тестового броска» для Шага 4 <c>/vampire_start</c>.
    ///
    /// Бросаем 5 кубов: 3 regular + 2 hunger. Значения фиксированы
    /// (regular: 1, 6, 10; hunger: 1, 10) — наглядный кейс.
    ///
    /// Правила (V20-гибрид):
    ///   • regular: единицы едят ЛЮБОЙ успех (6–9, 10, в т.ч. удвоенный
    ///     от специализации). Специализация удваивает 10 (V20 стр. 286).
    ///   • hunger: голодные 10 = +1, 1 = Bestial Failure. Специализация
    ///     в hunger НЕ действует (в V5 это правило, в V20 специализация
    ///     ограничена regular-пулом — в обоих случаях в hunger-кубах
    ///     удвоения 10 нет).
    ///   • Mutual crit (X+10 в обоих пулах) кидает bonus-куб.
    ///
    /// Специализация в тесте: «Сила» = 1+4 = 5 (есть, в листе показана).
    /// regular 10 = 2 успеха, regular 6 = 1 успех (сырой: 3), regular 1
    /// ест 1 успех → regular = 2.
    /// hunger 10 = 1 успех, hunger 1 = Bestial (−1).
    /// Итого: **2 успеха** + 🩸 Bestial Failure.
    /// </summary>
    private static (Embed Embed, IReadOnlyList<FileAttachment>? Attachments) BuildTestRollEmbed(IUser user)
    {
        // Фиксированные значения — чтобы админ видел ожидаемый результат.
        // regular [1, 6, 10] + hunger [1, 10] → есть и X, и 10 в обоих
        // пулах → mutual crit → бросаем bonus-куб (6 — тоже константа).
        var regularDice = new[] { 1, 6, 10 };
        var hungerDice = new[] { 1, 10 };
        const int BonusDie = 6;

        // Специализация «Сила» в тест-листе есть (Сила = 5, шкала
        // поднята 1+4 от базы, видна в листе). Удвоение применяется
        // к regular-10, в hunger-пул специализация не идёт.
        const string Spec = "Сила";
        // Используем гибридную оценку V20+V5 v2, чтобы вывод совпадал
        // с реальным /vampire_roll (regular+hunger+специализация+отмены).
        // EvaluateV5 здесь оставлен как fallback для старых визуальных
        // элементов (regular/hunger-разбиение), но число успехов и label
        // идут от EvaluateHybrid.
        var hybrid = VampireDicePool.EvaluateHybrid(regularDice, hungerDice, Spec);
        var roll = VampireDicePool.EvaluateV5(regularDice, hungerDice, bonusDie: BonusDie);

        var eb = new EmbedBuilder
        {
            Title = "🎲 Тестовый бросок (5d10 + bonus)",
            Color = new Color(0x808080),
            Description =
                $"Автоматический тестовый бросок, отправленный {user.Mention} " +
                $"через `/vampire_start`. Если ты это видишь — VtM-модуль живой, " +
                $"кубики кидаются, канал VtMRollChannelID работает.\n" +
                $"**Фикс. значения:** regular = `1, 6, 10`, hunger = `1, 10`, bonus = `6` " +
                $"(взаимный крит X+10 в обоих пулах). Специализация в regular-пуле: `Сила`.\n" +
                $"Итог: **{hybrid.Label}** — {hybrid.Total} успехов.",
        };

        // Кубики regular.
        eb.AddField(
            "⚪ Regular",
            FormatDice(roll.RegularDice),
            inline: false);

        // Кубики hunger.
        eb.AddField(
            "🩸 Hunger",
            FormatDice(roll.HungerDice),
            inline: false);

        // Доп. кубик — кидается, если и в regular, и в hunger есть и X, и 10.
        eb.AddField(
            "🎲 Bonus",
            $"**{BonusDie}**" + (BonusDie >= VampireDicePool.SuccessThreshold ? " (успех)" : ""),
            inline: false);

        // Флаги результата.
        var flags = new List<string>();
        if (roll.IsMessyCritical) flags.Add("🩸 Messy Critical");
        if (roll.IsBestialFailure) flags.Add("🩸 Bestial Failure");
        if (roll.IsBotch) flags.Add("☠️ Ботч");

        // V20-гибрид: regular 10 удваивается (специализация «Сила»),
        // единицы едят успехи в обоих пулах.
        // regular: 10 удвоена (2) + 6 (1) − X (1) = 2
        // hunger:  10 (1) + 1 (-1) = 0
        // bonus-куб 6 (mutual crit) — даёт +1 успех в mutual-пул, но
        // здесь показываем V20-hybrid (без mutual-crit), bonus не учтён.
        int regTens = regularDice.Count(d => d == 10);
        int regSixes = regularDice.Count(d => d >= 6 && d < 10);
        int regOnes = regularDice.Count(d => d == 1);
        int regGross = regTens * 2 + regSixes;
        int regNet = Math.Max(0, regGross - regOnes);
        int hungTens = hungerDice.Count(d => d == 10);
        int hungOnes = hungerDice.Count(d => d == 1);
        int hungNet = hungTens - hungOnes;

        var resultValue = new StringBuilder();
        if (hybrid.Total > 0) resultValue.Append("✅ Успех: **").Append(hybrid.Total).Append("**");
        else resultValue.Append("⚪ Провал: 0 успехов");
        if (flags.Count > 0) resultValue.Append(" (").Append(string.Join(", ", flags)).Append(')');
        resultValue.Append($" _(regular: {regNet}, hunger: {hungNet}, bonus: {BonusDie})_");

        eb.AddField("📊 Результат", resultValue.ToString(), inline: false);

        eb.AddField("Кто", user.Username, inline: true);
        eb.AddField("Когда", DateTimeOffset.UtcNow.ToString("u"), inline: true);
        eb.Footer = new EmbedFooterBuilder
        {
            Text = "VtM V20 /vampire_start — проверка канала VtMRollChannelID.",
        };

        // PNG-кубы: regular + hunger + bonus, склеенные в одну горизонтальную
        // полосу (в одну строку). Если файлов нет — остаётся текстовая форма.
        var missing = new List<int>();
        var strip = VampireDiceImageProvider.BuildStrip(
            regularDice, hungerDice, bonusDie: BonusDie, missing: missing);
        IReadOnlyList<FileAttachment>? attachments = null;
        if (strip is FileAttachment s)
        {
            attachments = new FileAttachment[] { s };
        }

        return (eb.Build(), attachments);
    }

    /// <summary>
    /// Отформатировать массив кубиков в строку вида «1, 6, 10»,
    /// выделяя жирным успехи (6–9 и 10).
    /// </summary>
    private static string FormatDice(int[] dice)
    {
        if (dice == null || dice.Length == 0) return "—";
        var sb = new StringBuilder();
        for (int i = 0; i < dice.Length; i++)
        {
            if (i > 0) sb.Append(", ");
            var d = dice[i];
            bool isSuccess = d >= VampireDicePool.SuccessThreshold;
            if (isSuccess) sb.Append("**");
            sb.Append(d);
            if (isSuccess) sb.Append("**");
        }
        return sb.ToString();
    }
}
