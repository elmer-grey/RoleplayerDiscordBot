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

    /// <summary>
    /// Кнопки под сообщением по состоянию броска (снапшот реестра):
    /// «Переброс за волю» и «Повторить» доступны каждая ровно один раз
    /// на всю жизнь кнопок (решение владельца 2026-11-15) — исполненные
    /// действия не возвращаются после «Назад», автоотката picker'а и
    /// после действий. Возвращает null, если доступных действий нет:
    /// components обнуляются и кнопки снимаются.
    /// </summary>
    private static MessageComponent? BuildButtonsForRollState(ulong userId, VampireRollSnapshot? snapshot)
    {
        var rerollUsed = snapshot?.RerollUsed ?? false;
        var repeatUsed = snapshot?.RepeatUsed ?? false;
        var messy = snapshot?.IsMessy ?? false;

        if (!rerollUsed && !repeatUsed)
        {
            return VampireRollComponents.BuildRollButtons(
                userId, disableReroll: messy, disableRepeat: messy);
        }
        if (rerollUsed && !repeatUsed)
            return messy ? null : VampireRollComponents.BuildRepeatOnlyButtons(userId);
        if (!rerollUsed && repeatUsed)
            return messy ? null : VampireRollComponents.BuildRerollOnlyButtons(userId);
        return null;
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
                    // Кнопки по состоянию реестра: если picker открыт после
                    // повтора, автооткат не должен возвращать пропавшую
                    // «Повторить» (та же защита, что и в HandleBackAsync).
                    VampireRollSnapshot? rollSnap = null;
                    RollContext.Registry?.TryGet(originalUserId, out rollSnap);
                    await message.ModifyAsync(msg =>
                    {
                        msg.Components = BuildButtonsForRollState(originalUserId, rollSnap);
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
                "Снапшот броска истёк или отсутствует. Кидай заново через /v_roll.",
                ephemeral: true);
            return true;
        }
        if (snapshot.MessageId != component.Message.Id)
        {
            BotLogger.Warn(LogCategory.VtM,
                $"[WillpowerReroll] Снапшот от другого сообщения: snapshot.MessageId={snapshot.MessageId} " +
                $"component.MessageId={component.Message.Id}.");
            await component.FollowupAsync(
                "Это не тот бросок (ID сообщения не совпадает). Кидай заново через /v_roll.",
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
        if (snapshot.RerollUsed)
        {
            // Кнопка «Переброс за волю» уже использована: она доступна один
            // раз на всю жизнь кнопок (решение владельца 2026-11-15). В норме
            // кнопка скрыта — сюда попадаем только при расхождении UI с
            // реестром (например, устаревший клиент с старыми компонентами).
            await component.FollowupAsync(
                "Переброс за волю уже был использован в этом броске — " +
                "один раз на бросок.",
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
                "Сначала используй /v_bind в канале.",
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
                "Не нашёл активного персонажа. Используй /v_bind на сервере.",
                ephemeral: true);
            return true;
        }

        // WillpowerPoints устарел для листа, но это runtime-хранилище для
        // механики переброса за волю (V20 стр. 286): игрок тратит 1 пункт
        // воли за повторный бросок худших regular-кубов. Один pragma-блок
        // на всю операцию, чтобы не разбрасывать disable/restore по строкам.
#pragma warning disable CS0618
        // П.6 фидбека: перед тратой подтягиваем запас WP к потолку
        // (Смелость + bonus) — иначе старый персонаж с легаси-дефолтом 5
        // при Воля 7 получит отказ «не хватает» раньше инициализации.
        active.Character.EnsureWillpowerPointsValid();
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

        // V20+V5: пересчёт через EvaluateHybrid (regular новый, hunger прежний).
        var hybridAfter = VampireDicePool.EvaluateHybrid(
            newRegular, snapshot.HungerDice, snapshot.Specialization);

        // Перезаписываем снапшот новыми regular-кубами (вместо Forget):
        // кнопка «🔁 Повторить» после переброса должна работать от
        // обновлённого броска. Раньше запись удалялась («1 переброс =
        // одно списание») и любая кнопка после переброса отвечала
        // «Снапшот броска истёк или отсутствует» (отчёт владельца 2026-11-14).
        // repeatUsed переносится: повтор, исполненный до переброса, не даёт
        // предложить «Повторить» снова — каждая кнопка доступна один раз
        // (решение владельца 2026-11-15); rerollUsed=true фиксирует переброс.
        registry.Record(
            userId: originalUserId,
            messageId: snapshot.MessageId,
            regularDice: newRegular,
            hungerDice: snapshot.HungerDice ?? Array.Empty<int>(),
            specialization: snapshot.Specialization,
            poolSize: snapshot.PoolSize,
            difficulty: snapshot.Difficulty,
            isMessy: hybridAfter.IsMessy,
            checkLine: snapshot.CheckLine,
            repeatUsed: snapshot.RepeatUsed,
            rerollUsed: true);
        var labelSuffix = actualCount < requestedCount
            ? $"(запрошено {requestedCount}, доступно {snapshot.RegularCount})"
            : "";
        var embed = BuildRerollEmbed(newRegular, snapshot.HungerDice, snapshot.Specialization,
            actualCount, hybridAfter, active.Character.WillpowerPoints, snapshot.Difficulty,
            labelSuffix, strip, snapshot);

        BotLogger.Info(LogCategory.VtM,
            $"[WillpowerReroll] Переброс выполнен: user={originalUserId} " +
            $"requested={requestedCount} actual={actualCount} " +
            $"beforeTotal={hybridBefore.Total} afterTotal={hybridAfter.Total} " +
            $"beforeOutcome={hybridBefore.Outcome} afterOutcome={hybridAfter.Outcome} " +
            $"wpBefore={wpBefore} wpAfter={active.Character.WillpowerPoints}.");

        // Снимаем picker. «🔁 Повторить» остаётся, только если ещё не был
        // исполнен и не заблокирован кровавым исходом нового результата:
        // каждая кнопка — один раз на всю жизнь кнопок под сообщением
        // (решение владельца 2026-11-15); иначе кнопки снимаются
        // (components: null). Без кнопки «Специализация»: индикатор
        // уже отображается в самом embed.
        var repeatAvailable = !snapshot.RepeatUsed && !hybridAfter.IsMessy;
        var attachments = ToAttachmentList(strip);
        await VampireRollChannelPublisher.ReplaceEmbedAndSendAttachmentsAsync(
            component.Message, embed,
            components: repeatAvailable
                ? VampireRollComponents.BuildRepeatOnlyButtons(originalUserId)
                : null,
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

    /// <summary>Сборка embed'а после переброса (V20+V5: regular новый, hunger прежний).
    /// Скелет полей одинаковый с обычным /v_roll и повторной попыткой:
    /// нюанс-поле → Проверка → Пул → Специализация → Итог; данные о пуле и
    /// проверке берутся из снапшота (раньше они пропадали — фидбек 2026-11-14).</summary>
    private static Embed BuildRerollEmbed(
        int[] newRegular,
        int[] hungerDice,
        string? specialization,
        int rerolledCount,
        HybridRollResult hybrid,
        int willpowerPoints,
        int difficulty,
        string labelSuffix,
        FileAttachment? strip,
        VampireRollSnapshot snapshot)
    {
        var eb = new EmbedBuilder
        {
            Title = "🎲 Переброс за волю (−1 WP)",
            Color = new Color(0x5B3A8C),
        };
        // Картинка кубов — через attachment-схему, иначе она уезжает под
        // сообщением как обычный файл вместо embed (п.2 фидбека 2026-10-24).
        if (strip != null)
            eb.WithImageUrl("attachment://v_roll_strip.png");
        // Нюанс-поле первым — как «Подпись» в обычном /v_roll. Скелет полей у
        // всех трёх embed'ов одинаковый: нюанс → Проверка → Пул →
        // Специализация → Итог; сложность упомянута один раз — в «Итоге»
        // (фидбек владельца 2026-11-14: «зачем два раза упоминать сложность?»).
        eb.AddField("Переброс",
            $"{rerolledCount} худших обычных {labelSuffix}\n" +
            $"−1 пункт воли (осталось {willpowerPoints})", inline: false);
        if (!string.IsNullOrWhiteSpace(snapshot.CheckLine))
            eb.AddField("Проверка", snapshot.CheckLine, inline: false);
        eb.AddField("Пул",
            $"**{snapshot.PoolSize}** кубов (обычные {snapshot.RegularCount}, " +
            $"голодные {snapshot.HungerCount})", inline: false);

        // Специализация + «Итог» — ровно как при обычном броске (/v_roll),
        // общим кодом (VampireRollOutcomeFormatter): фидбек владельца
        // 2026-10-28 — «идентично тому, что пишется при обычном броске».
        var specLine = VampireRollOutcomeFormatter.SpecializationLine(
            specialization, newRegular);
        if (specLine != null)
        {
            eb.AddField("Специализация", specLine, inline: false);
        }
        eb.AddField("Итог",
            string.Join("\n", VampireRollOutcomeFormatter.OutcomeLines(hybrid, difficulty)),
            inline: false);
        return eb.Build();
    }

    private async Task<bool> HandleBackAsync(SocketMessageComponent component, ulong originalUserId)
    {
        if (!Authorizes(component, originalUserId))
            return await ReplyNotYoursAsync(component, "Это не твой бросок.");

        // Пользователь сам нажал «Назад» — отменяем автооткат.
        VampireRollMenuAutoRollback.Cancel(component.Message.Id);

        // Возвращаемся с picker'а к последнему состоянию броска. Кнопки —
        // по снапшоту реестра: исполненные действия не возвращаются
        // («Повторить» после повтора — фидбек 2026-11-14; каждая кнопка —
        // один раз на всю жизнь кнопок — решение владельца 2026-11-15).
        VampireRollSnapshot? backSnapshot = null;
        var registry = RollContext.Registry;
        if (registry != null)
        {
            registry.TryGet(originalUserId, out backSnapshot);
        }
        var buttonsForBack = BuildButtonsForRollState(originalUserId, backSnapshot);
        await component.Message.ModifyAsync(msg =>
        {
            msg.Components = buttonsForBack;
        });
        await component.DeferAsync(ephemeral: true);

        // Перезапускаем автоснятие кнопок: таймер expiry при открытии
        // picker'а был отменён Schedule'ом (один таймер на сообщение),
        // иначе кнопки остаются навсегда (тот же фидбек 2026-11-14).
        SchedulePostActionExpiry(component);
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
                "Снапшот броска истёк или отсутствует. Кидай заново через /v_roll.",
                ephemeral: true);
            return true;
        }
        if (snapshot.MessageId != component.Message.Id)
        {
            await component.FollowupAsync(
                "Это не тот бросок (ID сообщения не совпадает). Кидай заново через /v_roll.",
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
        if (snapshot.RepeatUsed)
        {
            // Кнопка «Повторить» уже использована: она доступна один раз на
            // всю жизнь кнопок (решение владельца 2026-11-15). В норме кнопка
            // скрыта — сюда попадаем только при расхождении UI с реестром.
            await component.FollowupAsync(
                "Повторная попытка уже была использована в этом броске — " +
                "один раз на бросок.",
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

        // V20+V5 v2: пересчёт через EvaluateHybrid (regular + hunger раздельно).
        var hybridRepeat = VampireDicePool.EvaluateHybrid(
            repeat.NewRegularDice, repeat.NewHungerDice, snapshot.Specialization);

        // Перезаписываем снапшот повторного броска (вместо Forget):
        // сложность выросла на 1, пул переброшен целиком; кнопка
        // «🎲 Переброс за волю» после повтора должна видеть
        // актуальные кубы и новую сложность. repeatUsed=true: «Повторить»
        // больше не предлагается — она доступна один раз на всю жизнь
        // кнопок (решение владельца 2026-11-15); rerollUsed переносится
        // (переброс, исполненный до повтора, не возвращает «Переброс»).
        registry.Record(
            userId: originalUserId,
            messageId: snapshot.MessageId,
            regularDice: repeat.NewRegularDice,
            hungerDice: repeat.NewHungerDice,
            specialization: snapshot.Specialization,
            poolSize: snapshot.PoolSize,
            difficulty: repeat.NewDifficulty,
            isMessy: hybridRepeat.IsMessy,
            checkLine: snapshot.CheckLine,
            repeatUsed: true,
            rerollUsed: snapshot.RerollUsed);
        var eb = new EmbedBuilder
        {
            Title = "🔁 Повторная попытка (сложность +1)",
            Color = new Color(0x5B3A8C),
        };
        // Картинка кубов — через attachment-схему, иначе она уезжает под
        // сообщением как обычный файл вместо embed (п.2 фидбека 2026-10-24):
        // repeat-embed был единственным без WithImageUrl, из-за чего
        // PNG уходил под сообщением и embed выглядел иначе переброса.
        eb.WithImageUrl("attachment://v_roll_strip.png");
        // Нюанс-поле первым (как «Подпись» в обычном /v_roll и «Переброс» в
        // перебросе): изменение сложности видно отдельно; поэтому в «Итоге»
        // сложность не дублируется — убираем первую строку OutcomeLines
        // (фидбек владельца 2026-11-14).
        eb.AddField("Повтор", $"сложность {snapshot.Difficulty} → {repeat.NewDifficulty}", inline: false);
        if (!string.IsNullOrWhiteSpace(snapshot.CheckLine))
            eb.AddField("Проверка", snapshot.CheckLine, inline: false);
        eb.AddField("Пул",
            $"**{snapshot.PoolSize}** кубов (обычные {snapshot.RegularCount}, " +
            $"голодные {snapshot.HungerCount})", inline: false);
        var specLineRepeat = VampireRollOutcomeFormatter.SpecializationLine(
            snapshot.Specialization, repeat.NewRegularDice);
        if (specLineRepeat != null)
        {
            eb.AddField("Специализация", specLineRepeat, inline: false);
        }
        var outcomeLinesRepeat = VampireRollOutcomeFormatter.OutcomeLines(
            hybridRepeat, repeat.NewDifficulty);
        if (outcomeLinesRepeat.Count > 0 &&
            outcomeLinesRepeat[0].StartsWith("Сложность:", StringComparison.Ordinal))
        {
            outcomeLinesRepeat.RemoveAt(0);
        }
        eb.AddField(
            "Итог",
            string.Join("\n", outcomeLinesRepeat),
            inline: false);
        eb.Footer = new EmbedFooterBuilder
        {
            Text = "Повторная попытка не меняет пул, повышает сложность на 1.",
        };

        // «🎲 Переброс за волю» остаётся, только если ещё не был исполнен и
        // не заблокирован кровавым исходом нового результата: каждая кнопка —
        // один раз на всю жизнь кнопок под сообщением (решение владельца
        // 2026-11-15); иначе кнопки снимаются (components: null).
        var rerollAvailable = !snapshot.RerollUsed && !hybridRepeat.IsMessy;
        var attachments = ToAttachmentList(strip);
        await VampireRollChannelPublisher.ReplaceEmbedAndSendAttachmentsAsync(
            component.Message, eb.Build(),
            components: rerollAvailable
                ? VampireRollComponents.BuildRerollOnlyButtons(originalUserId)
                : null,
            extraAttachments: attachments);
        // Followup-уведомление убрано по просьбе владельца 2026-11-14:
        // изменение сложности видно в нюанс-поле «Повтор» самого embed'а,
        // дублировать его ephemeral-сообщением не нужно (DeferAsync уже
        // подтверждено — ничего пользователю не выводим).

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
