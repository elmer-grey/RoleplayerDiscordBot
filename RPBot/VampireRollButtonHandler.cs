using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.SlashModules;
using RPBot.VtM;

namespace RPBot;

/// <summary>
/// Обработчик кнопок под сообщением с результатом броска VtM:
///   • <c>vam_reroll</c> — открыть picker выбора числа кубиков для переброса за волю.
///   • <c>vam_reroll_menu</c> — SelectMenu с 3 опциями (1/2/3 кубика).
///   • <c>vam_reroll_back</c> — вернуть исходный набор кнопок.
///   • <c>vam_repeat</c> — повторный бросок (V20: пул N−1, берётся новый результат).
///   • <c>vam_done</c> — снять кнопки (подтверждение, что выбор сделан).
/// </summary>
/// <remarks>
/// <para>Все кнопки авторизованы по <c>component.User.Id == originalUserId</c> —
/// инициировать переброс/повтор может только автор броска.</para>
/// <para>Доступ к <see cref="VampireRollRegistry"/> и активному чарнику —
/// через <see cref="RollContext"/> (DI-точка).</para>
/// </remarks>
public sealed class VampireRollButtonHandler
{
    /// <summary>
    /// TTL для кнопок после переброса/повтора: минута после действия.
    /// После переброса за волю или повтора реестр пустеет — если игрок
    /// не успеет нажать кнопки за это время, они автоматически снимаются.
    /// Защищает от «приложение не отвечает»: нажатие после TTL найдёт
    /// пустой реестр и кнопок на UI уже нет, чтобы на них кликать.
    /// </summary>
    private static readonly TimeSpan PostActionButtonTtl = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Запланировать автоснятие кнопок на текущем сообщении через
    /// <see cref="PostActionButtonTtl"/>. Используется после действий,
    /// которые перерисовывают сообщение (переброс за волю / повтор).
    /// </summary>
    private static void SchedulePostActionExpiry(SocketMessageComponent component)
    {
        if (component?.Message == null) return;
        var message = component.Message;
        var messageId = message.Id;
        VampireRollMenuAutoRollback.ScheduleRollExpiry(
            messageId,
            component.User.Id,
            async _ =>
            {
                try
                {
                    await message.ModifyAsync(msg => msg.Components = null);
                }
                catch
                {
                    // Сообщение удалено / бот потерял доступ — тихо игнорируем.
                }
                    // Привязка PNG → embed больше не нужна: игрок не сможет
                    // нажать новую кнопку, а память освободим.
                    VampireRollChannelPublisher.ForgetAttachment(messageId);
                },
                PostActionButtonTtl);
        }

    /// <summary>
    /// Главный диспетчер: префиксы customId из <see cref="VampireRollComponents"/>.
    /// </summary>
    public async Task<bool> HandleAsync(SocketMessageComponent component)
    {
        if (component?.Data?.CustomId is not { } cid) return false;

        if (VampireRollComponents.IsRerollOpenButton(cid, out var rerollOwner))
            return await HandleOpenPickerAsync(component, rerollOwner);

        if (VampireRollComponents.TryParseRerollMenu(cid, out var menuOwner))
            return await HandleMenuAsync(component, menuOwner, cid);

        if (VampireRollComponents.IsRerollBackButton(cid, out var backOwner))
            return await HandleBackAsync(component, backOwner);

        if (VampireRollComponents.IsRepeatButton(cid, out var repeatOwner))
            return await HandleRepeatAsync(component, repeatOwner);

        if (VampireRollComponents.IsDoneButton(cid, out var doneOwner))
            return await HandleDoneAsync(component, doneOwner);

        return false;
    }

    private static async Task<bool> ReplyNotYoursAsync(SocketMessageComponent component, string text)
    {
        await component.RespondAsync(text, ephemeral: true);
        return true;
    }

    private static bool Authorizes(SocketMessageComponent component, ulong originalUserId)
    {
        return component.User.Id == originalUserId;
    }

    private async Task<bool> HandleOpenPickerAsync(SocketMessageComponent component, ulong originalUserId)
    {
        if (!Authorizes(component, originalUserId))
            return await ReplyNotYoursAsync(component, "Это не твой бросок.");

        // Сначала ack'аем — Discord ждёт ответа ≤3 сек, иначе «приложение не отвечает».
        try
        {
            await component.DeferAsync(ephemeral: true);
        }
        catch (Discord.Net.HttpException dex) when (dex.HttpCode == HttpStatusCode.NotFound)
        {
            // Токен взаимодействия уже истёк — отвечать поздно. Всё равно
            // пробуем нарисовать picker: ModifyAsync всё ещё может сработать.
        }

        // Даём диспатчеру Discord дойти до нашего ack — без этого Modify
        // иногда приходит раньше ack'а и компонент зависает.
        await Task.Yield();

        try
        {
            await component.Message.ModifyAsync(msg =>
            {
                msg.Components = VampireRollComponents.BuildRerollAmountPicker(originalUserId);
            });
        }
        catch
        {
            // Сообщение удалено / бот потерял доступ — тихо игнорируем.
            return true;
        }

        // 15-секундный автооткат: если пользователь не выберет 1/2/3,
        // picker сам откатится к основному набору кнопок.
        var messageId = component.Message.Id;
        var message = component.Message;
        VampireRollMenuAutoRollback.Schedule(
            messageId,
            VampireRollMenuAutoRollback.MenuState.RerollPicker(originalUserId),
            async _ =>
            {
                try
                {
                    await message.ModifyAsync(msg =>
                    {
                        msg.Components = VampireRollComponents.BuildRollButtons(originalUserId);
                    });
                }
                catch
                {
                    // Сообщение удалено / бот потерял доступ — тихо игнорируем.
                }
            });

        return true;
    }

    /// <summary>
    /// Пользователь выбрал 1/2/3 кубика — перебрасываем ВСЕ доступные (с лимитом),
    /// списываем 1 пункт воли с активного чарника, перерисовываем embed с новым результатом.
    /// </summary>
    private async Task<bool> HandleMenuAsync(SocketMessageComponent component, ulong originalUserId, string customId)
    {
        BotLogger.Info(LogCategory.VtM,
            $"[WillpowerReroll] Старт: user={component.User.Id} messageId={component.Message.Id} " +
            $"customId='{customId}'");

        if (!Authorizes(component, originalUserId))
        {
            BotLogger.Warn(LogCategory.VtM,
                $"[WillpowerReroll] Отказ: чужой бросок. component.User={component.User.Id} " +
                $"owner={originalUserId}.");
            return await ReplyNotYoursAsync(component, "Это не твой бросок.");
        }

        // Ack до любых долгих операций (Discord ждёт ответа ≤3 сек).
        try
        {
            await component.DeferAsync(ephemeral: true);
            BotLogger.Info(LogCategory.VtM, "[WillpowerReroll] DeferAsync OK.");
        }
        catch (Discord.Net.HttpException dex) when (dex.HttpCode == HttpStatusCode.NotFound)
        {
            BotLogger.Warn(LogCategory.VtM,
                $"[WillpowerReroll] DeferAsync 404 (токен истёк): {dex.Message}. Продолжаем.");
        }
        catch (Exception dex)
        {
            BotLogger.Error(LogCategory.VtM, $"[WillpowerReroll] DeferAsync упал: {dex}");
            return true;
        }
        await Task.Yield();

        var value = component.Data.Values?.FirstOrDefault();
        if (!VampireRollComponents.TryParseRerollMenuValue(value, out var requestedCount))
        {
            BotLogger.Warn(LogCategory.VtM,
                $"[WillpowerReroll] Не удалось разобрать выбор: value='{value}'.");
            await component.FollowupAsync("Не удалось разобрать выбор количества кубиков.", ephemeral: true);
            return true;
        }
        BotLogger.Info(LogCategory.VtM,
            $"[WillpowerReroll] Запрошено кубиков: {requestedCount} (regularCount в снапшоте будет проверен ниже).");

        var registry = RollContext.Registry;
        if (registry == null)
        {
            BotLogger.Error(LogCategory.VtM,
                "[WillpowerReroll] Отказ: RollContext.Registry == null.");
            await component.FollowupAsync("Реестр бросков не инициализирован.", ephemeral: true);
            return true;
        }
        if (!registry.TryGet(originalUserId, out var snapshot) || snapshot == null)
        {
            BotLogger.Warn(LogCategory.VtM,
                $"[WillpowerReroll] Снапшот не найден для user={originalUserId}. Скорее всего, " +
                "истёк TTL или игрок уже сделал переброс в этом броске.");
            await component.FollowupAsync(
                "Снапшот броска истёк или отсутствует. Кидай заново через /vampire_roll.",
                ephemeral: true);
            return true;
        }
        if (snapshot.MessageId != component.Message.Id)
        {
            BotLogger.Warn(LogCategory.VtM,
                $"[WillpowerReroll] Снапшот от другого сообщения: snapshot.MessageId={snapshot.MessageId} " +
                $"component.MessageId={component.Message.Id}.");
            await component.FollowupAsync(
                "Это не тот бросок (ID сообщения не совпадает). Кидай заново через /vampire_roll.",
                ephemeral: true);
            return true;
        }
        if (snapshot.IsMessy)
        {
            // Кровавый исход (🩸 Messy Triumph / Messy Failure) фиксируется
            // сразу — перебрасывать за волю нельзя (по согласованию с пользователем).
            // Снапшот остаётся, чтобы кнопка «Повторить» тоже была заблокирована
            // ниже.
            BotLogger.Info(LogCategory.VtM,
                $"[WillpowerReroll] Отказ: бросок кровавый, переброс запрещён. user={originalUserId}.");
            await component.FollowupAsync(
                "🩸 Кровавый исход — переброс за волю невозможен.",
                ephemeral: true);
            return true;
        }

        BotLogger.Info(LogCategory.VtM,
            $"[WillpowerReroll] Снапшот валиден: regularCount={snapshot.RegularCount} " +
            $"hungerCount={snapshot.HungerDice?.Length ?? 0} spec={snapshot.Specialization}.");

        // Пользователь успел выбрать число кубиков — отменяем 15-секундный
        // автооткат picker'а, чтобы он не «дёргал» сообщение после переброса.
        VampireRollMenuAutoRollback.Cancel(component.Message.Id);

        var activeLookup = RollContext.ActiveCharacterLookup;
        if (activeLookup == null || component.GuildId == null)
        {
            BotLogger.Warn(LogCategory.VtM,
                $"[WillpowerReroll] Отказ: нет активного чарника или гилда. " +
                $"lookup={(activeLookup == null ? "null" : "ok")} " +
                $"guildId={(component.GuildId?.ToString() ?? "null")}.");
            await component.FollowupAsync(
                "Переброс за волю требует активного чарника на сервере. " +
                "Сначала используй /vampire_bind в канале.",
                ephemeral: true);
            return true;
        }

        var active = await activeLookup(component.GuildId.Value, originalUserId);
        if (active == null)
        {
            BotLogger.Warn(LogCategory.VtM,
                $"[WillpowerReroll] Отказ: lookup не нашёл активного персонажа. " +
                $"guild={component.GuildId} user={originalUserId}.");
            await component.FollowupAsync(
                "Не нашёл активного персонажа. Используй /vampire_bind на сервере.",
                ephemeral: true);
            return true;
        }

        // WillpowerPoints устарел для листа, но это runtime-хранилище для
        // механики переброса за волю (V20 стр. 286): игрок тратит 1 пункт
        // воли за повторный бросок худших regular-кубов. Один pragma-блок
        // на всю операцию, чтобы не разбрасывать disable/restore по строкам.
#pragma warning disable CS0618
        if (active.Character.WillpowerPoints < 1)
        {
            BotLogger.Warn(LogCategory.VtM,
                $"[WillpowerReroll] Отказ: не хватает WP. user={originalUserId} " +
                $"wp={active.Character.WillpowerPoints}.");
            await component.FollowupAsync(
                "Не хватает пунктов воли (нужен ≥ 1). " +
                $"Сейчас {active.Character.WillpowerPoints}.",
                ephemeral: true);
            return true;
        }

        // V20+V5: перебрасываются худшие regular-кубы (V5-разбиение),
        // hunger не трогаем; специализация (V20) применяется к regular.
        var actualCount = WillpowerReroll.ActualRerollCount(snapshot.RegularCount, requestedCount);
        if (actualCount < requestedCount)
        {
            BotLogger.Info(LogCategory.VtM,
                $"[WillpowerReroll] Запрошено {requestedCount}, доступно {snapshot.RegularCount}. " +
                $"Перебрасываем {actualCount} (все доступные).");
        }

        var rng = new SystemRandomAdapter();
        var newRegular = WillpowerReroll.RerollDice(snapshot.RegularDice, actualCount, rng);

        // Пересчитаем успехи ДО переброса — для лога и сравнения «до/после».
        var hybridBefore = VampireDicePool.EvaluateHybrid(
            snapshot.RegularDice ?? Array.Empty<int>(),
            snapshot.HungerDice ?? Array.Empty<int>(),
            snapshot.Specialization);

        // Картинку кубов рисуем ДО долгих сетевых вызовов (Upsert + SendFiles),
        // чтобы System.Drawing + PNG-кодирование не съели 3-секундное окно
        // Discord на ответ. После BuildStrip остаются только сетевые await'ы —
        // они уже под защитой DeferAsync (15-минутное окно).
        var strip = VampireDiceImageProvider.BuildStrip(
            newRegular, snapshot.HungerDice ?? Array.Empty<int>());

        // Списываем 1 пункт воли и сохраняем.
        var wpBefore = active.Character.WillpowerPoints;
        active.Character.WillpowerPoints -= 1;
        await active.Storage.UpsertAsync(active.Character);

        // Удаляем запись (1 переброс = одно списание).
        registry.Forget(originalUserId);

        // V20+V5: пересчёт через EvaluateHybrid (regular новый, hunger прежний).
        var hybridAfter = VampireDicePool.EvaluateHybrid(
            newRegular, snapshot.HungerDice, snapshot.Specialization);
        var labelSuffix = actualCount < requestedCount
            ? $"(запрошено {requestedCount}, доступно {snapshot.RegularCount})"
            : "";
        var embed = BuildRerollEmbed(newRegular, snapshot.HungerDice, snapshot.Specialization,
            actualCount, hybridAfter, active.Character.WillpowerPoints, labelSuffix);

        BotLogger.Info(LogCategory.VtM,
            $"[WillpowerReroll] Переброс выполнен: user={originalUserId} " +
            $"requested={requestedCount} actual={actualCount} " +
            $"beforeTotal={hybridBefore.Total} afterTotal={hybridAfter.Total} " +
            $"beforeOutcome={hybridBefore.Outcome} afterOutcome={hybridAfter.Outcome} " +
            $"wpBefore={wpBefore} wpAfter={active.Character.WillpowerPoints}.");

        // Снимаем picker, рисуем кнопки «🔁 Повторить + Готово»:
        // повторная попытка (V20 стр. 286) по-прежнему доступна,
                // а переброс за волю повторно в этом броске уже невозможен (запись удалена).
                // Без кнопки «Специализация»: после переброса новые действия недоступны,
                // и индикатор специализации уже отображается в самом embed.
                var attachments = ToAttachmentList(strip);
        await VampireRollChannelPublisher.ReplaceEmbedAndSendAttachmentsAsync(
            component.Message, embed,
            components: VampireRollComponents.BuildRepeatOnlyButtons(originalUserId),
            extraAttachments: attachments);
        await component.FollowupAsync(
            $"Переброс за волю: −1 WP (осталось {active.Character.WillpowerPoints}).",
            ephemeral: true);
#pragma warning restore CS0618

        // Кнопки после переброса живут минуту — потом автоматически снимаются.
        // Иначе игрок, отвлёкшийся после переброса, кликает в «приложение не отвечает».
        SchedulePostActionExpiry(component);
        return true;
    }

    /// <summary>Сборка embed'а после переброса (V20+V5: regular новый, hunger прежний).</summary>
    private static Embed BuildRerollEmbed(
        int[] newRegular,
        int[] hungerDice,
        string? specialization,
        int rerolledCount,
        HybridRollResult hybrid,
        int willpowerPoints,
        string labelSuffix)
    {
        var eb = new EmbedBuilder
        {
            Title = "🎲 Переброс за волю (−1 WP)",
            Color = new Color(0x5B3A8C),
        };
        var regularStr = newRegular.Length == 0 ? "—" : string.Join(", ", newRegular);
        var hungerStr = hungerDice == null || hungerDice.Length == 0 ? "—" : string.Join(", ", hungerDice);
        eb.AddField(
            "Кубы (regular — обновлены)",
            $"regular ({newRegular.Length}): {regularStr}\nhunger ({hungerDice?.Length ?? 0}): {hungerStr}",
            inline: false);
        eb.AddField("Переброшено", $"{rerolledCount} худших regular {labelSuffix}", inline: true);
        eb.AddField("Воли осталось", willpowerPoints.ToString(), inline: true);

        // Гибридный подсчёт V20+V5 v2 (EvaluateHybrid) — даёт breakdown
        // по regular+hunger и итог с label исхода.
        eb.AddField("Подсчёт успехов",
            BuildHybridBreakdown(newRegular, hungerDice ?? Array.Empty<int>(), specialization, hybrid),
            inline: false);
        eb.AddField("Итог",
            $"**{hybrid.Label()}** — {hybrid.Total} успехов",
            inline: true);
        return eb.Build();
    }

    /// <summary>Краткий breakdown для embed'а reroll/repeat: regular+hunger, специализация, отмены.</summary>
    private static string BuildHybridBreakdown(
        int[] regular, int[] hunger, string? specialization, HybridRollResult hybrid)
    {
        bool hasSpec = !string.IsNullOrWhiteSpace(specialization);
        var sb = new System.Text.StringBuilder();
        int regTens = regular.Count(d => d == 10);
        int regSix = regular.Count(d => d >= 6 && d < 10);
        int hunTens = hunger.Count(d => d == 10);
        int hunSix = hunger.Count(d => d >= 6 && d < 10);
        if (hasSpec)
        {
            sb.Append($"regular: 6–9 ×{regSix} + 10 ×{regTens}×2 (спец.) + ");
            sb.Append($"hunger: 6–9 ×{hunSix} + 10 ×{hunTens}×2 (спец.) → ");
        }
        else
        {
            sb.Append($"regular: 6–9 ×{regSix} + 10 ×{regTens} + ");
            sb.Append($"hunger: 6–9 ×{hunSix} + 10 ×{hunTens} → ");
        }
        sb.Append($"итого {hybrid.RegAfter + hybrid.HunAfter}");
        if (hybrid.RegOnes > 0 || hybrid.HunOnes > 0)
        {
            sb.Append($", отмен «1» {hybrid.RegOnes + hybrid.HunOnes}");
        }
        return sb.ToString();
    }

    private async Task<bool> HandleBackAsync(SocketMessageComponent component, ulong originalUserId)
    {
        if (!Authorizes(component, originalUserId))
            return await ReplyNotYoursAsync(component, "Это не твой бросок.");

        // Пользователь сам нажал «Назад» — отменяем автооткат.
        VampireRollMenuAutoRollback.Cancel(component.Message.Id);

        // Возвращаемся с picker'а обратно к исходному embed.
        // Кнопки не рисуем: до повтора/переброса пользователь должен снова
        // видеть результат, а повторные действия применятся по исходным кнопкам
        // (которые были показаны при первоначальном броске).
        // На случай если embed был утерян — кнопки «Переброс / Готово / Повторить»
        // можно отдать заново, без индикатора «Специализация» (его перебьёт embed).
        await component.Message.ModifyAsync(msg =>
        {
            msg.Components = VampireRollComponents.BuildRollButtons(originalUserId);
        });
        await component.DeferAsync(ephemeral: true);
        return true;
    }

    /// <summary>
    /// Повторный бросок по правилу V20 стр. 286: пул не меняется,
    /// сложность возрастает на 1 пункт, берётся новый результат.
    /// </summary>
    private async Task<bool> HandleRepeatAsync(SocketMessageComponent component, ulong originalUserId)
    {
        if (!Authorizes(component, originalUserId))
            return await ReplyNotYoursAsync(component, "Это не твой бросок.");

        // Ack до любых долгих операций — иначе Discord отвалит взаимодействие
        // по таймауту и пользователь увидит «приложение не отвечает».
        try
        {
            await component.DeferAsync(ephemeral: true);
        }
        catch (Discord.Net.HttpException dex) when (dex.HttpCode == HttpStatusCode.NotFound)
        {
            // Токен истёк — всё равно продолжаем; ModifyAsync ещё может сработать.
        }

        // Даём диспатчеру Discord дойти до нашего ack.
        await Task.Yield();

        var registry = RollContext.Registry;
        if (registry == null)
        {
            await component.FollowupAsync("Реестр бросков не инициализирован.", ephemeral: true);
            return true;
        }
        if (!registry.TryGet(originalUserId, out var snapshot) || snapshot == null)
        {
            await component.FollowupAsync(
                "Снапшот броска истёк или отсутствует. Кидай заново через /vampire_roll.",
                ephemeral: true);
            return true;
        }
        if (snapshot.MessageId != component.Message.Id)
        {
            await component.FollowupAsync(
                "Это не тот бросок (ID сообщения не совпадает). Кидай заново через /vampire_roll.",
                ephemeral: true);
            return true;
        }
        if (snapshot.IsMessy)
        {
            // Кровавый исход — повторная попытка тоже невозможна (по согласованию
            // с пользователем): 🩸 Messy Triumph / Messy Failure фиксируется
            // сразу, без пересмотра.
            await component.FollowupAsync(
                "🩸 Кровавый исход — повторная попытка невозможна.",
                ephemeral: true);
            return true;
        }

        if (snapshot.PoolSize < VampireRepeatReroll.MinRepeatPool)
        {
            await component.FollowupAsync(
                "Пул < 1. Повторный бросок невозможен.",
                ephemeral: true);
            return true;
        }

        // V20 стр. 286: повторная попытка = тот же пул, новая сложность = старая + 1.
        var repeat = VampireRepeatReroll.RollRepeat(
            originalPoolSize: snapshot.PoolSize,
            originalDifficulty: snapshot.Difficulty,
            regularCount: snapshot.RegularCount,
            hungerCount: snapshot.HungerCount,
            rng: new SystemRandomAdapter());

                // Картинку рисуем ДО сетевых await'ов (ReplaceAsync + SendFilesAsync),
                // чтобы System.Drawing + PNG не съели 3-секундное окно ответа Discord.
                var strip = VampireDiceImageProvider.BuildStrip(
                    repeat.NewRegularDice, repeat.NewHungerDice);

                // Удаляем запись: 1 повтор = один бросок.
                registry.Forget(originalUserId);

        // V20+V5 v2: пересчёт через EvaluateHybrid (regular + hunger раздельно).
        var hybridRepeat = VampireDicePool.EvaluateHybrid(
            repeat.NewRegularDice, repeat.NewHungerDice, snapshot.Specialization);
        var regStr = repeat.NewRegularDice.Length == 0 ? "—" : string.Join(", ", repeat.NewRegularDice);
        var hunStr = repeat.NewHungerDice.Length == 0 ? "—" : string.Join(", ", repeat.NewHungerDice);
        var eb = new EmbedBuilder
        {
            Title = "🔁 Повторная попытка (сложность +1)",
            Color = new Color(0x5B3A8C),
        };
        eb.AddField("Сложность", $"{snapshot.Difficulty} → {repeat.NewDifficulty}", inline: true);
        eb.AddField("Пул", $"{snapshot.PoolSize} (не изменился)", inline: true);
        eb.AddField(
            "Кубы (regular)",
            $"{repeat.NewRegularDice.Length}: {regStr}",
            inline: false);
        eb.AddField(
            "Кубы (hunger)",
            $"{repeat.NewHungerDice.Length}: {hunStr}",
            inline: false);
        eb.AddField(
            "Подсчёт успехов",
            BuildHybridBreakdown(repeat.NewRegularDice, repeat.NewHungerDice, snapshot.Specialization, hybridRepeat),
            inline: false);
        eb.AddField(
            "Итог",
            $"**{hybridRepeat.Label()}** — {hybridRepeat.Total} успехов" +
            (!string.IsNullOrEmpty(snapshot.Specialization)
                ? $" (с учётом специализации «{snapshot.Specialization}», 10 = 2)"
                : ""),
            inline: false);
        eb.Footer = new EmbedFooterBuilder
        {
            Text = "Повторная попытка не меняет пул, повышает сложность на 1.",
        };

        // Оставляем «🎲 Переброс за волю + Готово»: переброс на новом пуле снова доступен,
                // но ещё одна повторная попытка подряд уже не предлагается (рассказчик решает,
                // продолжать ли рост сложности дальше через ещё один «Повторить»).
                var attachments = ToAttachmentList(strip);
        await VampireRollChannelPublisher.ReplaceEmbedAndSendAttachmentsAsync(
            component.Message, eb.Build(),
            components: VampireRollComponents.BuildRerollOnlyButtons(originalUserId),
            extraAttachments: attachments);
        await component.FollowupAsync(
            $"Повторная попытка: сложность {snapshot.Difficulty} → {repeat.NewDifficulty}.",
            ephemeral: true);

        // Кнопки «Переброс / Готово» после повтора живут минуту — потом
        // автоматически снимаются (см. SchedulePostActionExpiry).
        SchedulePostActionExpiry(component);
        return true;
    }

    private async Task<bool> HandleDoneAsync(SocketMessageComponent component, ulong originalUserId)
    {
        if (!Authorizes(component, originalUserId))
            return await ReplyNotYoursAsync(component, "Это не твой бросок.");

        try
        {
            await component.Message.ModifyAsync(msg =>
            {
                msg.Components = VampireRollComponents.BuildEmpty();
            });
        }
        catch (Discord.Net.HttpException ex) when (ex.HttpCode == HttpStatusCode.NotFound)
        {
            // Сообщение уже удалено (вручную / автоочистка кнопок) — цель
            // «снять кнопки» достигнута; лог 2026-10-24 18:11: vam_done сыпал
            // 10008 Uncaught в верховный обработчик.
        }
        await component.DeferAsync(ephemeral: true);
        return true;
    }

    /// <summary>
    /// Преобразовать nullable <see cref="FileAttachment"/> (результат
    /// <see cref="VampireDiceImageProvider.BuildStrip"/>) в список для
    /// Discord API. <c>null</c> → пустой список.
    /// </summary>
    private static List<FileAttachment> ToAttachmentList(FileAttachment? attachment)
    {
        var list = new List<FileAttachment>();
        if (attachment is FileAttachment a) list.Add(a);
        return list;
    }
}
