using System;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot
{
    /// <summary>
    /// Диспетчер для кнопок карточки «Ярость» (префикс <c>vam_frenzy:*</c>).
    /// Авторизация по владельцу персонажа (character.PlayerId).
    /// </summary>
    public sealed class VampireFrenzyButtonHandler
    {
        private readonly VampireStorage _storage;
        private readonly IRandom _rng;

        public VampireFrenzyButtonHandler(VampireStorage storage, IRandom rng)
        {
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _rng = rng ?? throw new ArgumentNullException(nameof(rng));
        }

        public async Task HandleAsync(SocketMessageComponent component, ulong guildId)
        {
            if (component == null) return;
            if (!VampireFrenzyComponents.TryParse(component.Data.CustomId,
                    out var action, out var characterId, out var kind))
            {
                return;
            }

            // Поднимаем 3-сек окно до 15 минут: бросок + UpsertAsync +
            // RequestDebounceAsync + Build embed могут не уложиться в срок,
            // и Discord показывает «Приложение не отвечает».
            bool deferred = false;
            try
            {
                await component.DeferAsync(ephemeral: true);
                deferred = true;
            }
            catch
            {
                // На случай уже ответившего interaction — продолжаем без deferral.
            }

            try
            {
                var character = _storage.GetByCharacterId(characterId);
                if (character == null)
                {
                    await ReplySafeAsync(component, deferred, "❌ Персонаж не найден.", ephemeral: true);
                    return;
                }

                if (component.User.Id != character.PlayerId)
                {
                    await ReplySafeAsync(component, deferred, "⛔ Это не твой персонаж.", ephemeral: true);
                    return;
                }

                switch (action)
                {
                    case VampireFrenzyAction.RollFrenzy:
                        // V20 даёт на выбор несколько стимулов (стр. 323) с разной
                        // сложностью. Раньше мы всегда бросали против 6 — это
                        // слишком грубо. Теперь открываем SelectMenu с
                        // таблицей стимулов; игрок выбирает → бросок идёт.
                        await HandleStimulusMenuAsync(component, character, VampireFrenzyResolver.FrenzyKind.Frenzy, guildId, deferred).ConfigureAwait(false);
                        break;
                    case VampireFrenzyAction.RollRotschreck:
                        await HandleStimulusMenuAsync(component, character, VampireFrenzyResolver.FrenzyKind.Rötschreck, guildId, deferred).ConfigureAwait(false);
                        break;
                    case VampireFrenzyAction.ClearAtavism:
                        await HandleClearAtavism(component, character, guildId, deferred).ConfigureAwait(false);
                        break;
                    case VampireFrenzyAction.ResetAccumulators:
                        await HandleResetAccumulators(component, character, guildId, deferred).ConfigureAwait(false);
                        break;
                    case VampireFrenzyAction.SpendWillpowerHold:
                        await HandleSpendWillpowerHold(component, character, guildId, deferred).ConfigureAwait(false);
                        break;
                    default:
                        await ReplySafeAsync(component, deferred, "❓ Неизвестное действие.", ephemeral: true);
                        break;
                }
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.Discord,
                    $"VampireFrenzyButtonHandler failed: action={action} charId={characterId} ex={ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Единый ответ на компонент: RespondAsync, если interaction ещё не
        /// отвечен, иначе FollowupAsync. Ветки вида «if (!deferred)» после
        /// успешного дефера молча пропускали ответ — пользователь не получал
        /// никакого сообщения.
        /// </summary>
        private static async Task ReplySafeAsync(
            SocketMessageComponent component, bool deferred, string text, bool ephemeral)
        {
            try
            {
                if (deferred)
                    await component.FollowupAsync(text, ephemeral: ephemeral).ConfigureAwait(false);
                else
                    await component.RespondAsync(text, ephemeral: ephemeral).ConfigureAwait(false);
            }
            catch
            {
                // Токен истёк / interaction уже отвечен — молча глотаем.
            }
        }

        private async Task HandleClearAtavism(SocketMessageComponent component, VampireCharacter character, ulong guildId, bool deferred)
        {
            if ((character.ActiveAtavismEntries == null || character.ActiveAtavismEntries.Count == 0)
                && (character.ActiveAtavisms == null || character.ActiveAtavisms.Count == 0))
            {
                await ReplySafeAsync(component, deferred,
                    "ℹ️ Нет активных атавизмов, которые можно удалить.", ephemeral: true);
                return;
            }
            var removed = VampireFrenzyResolver.ClearLastAtavism(character);
            await _storage.UpsertAsync(character).ConfigureAwait(false);
            await VampireSyncHelper.RequestDebounceAsync(guildId, character.CharacterId, component.User.Id).ConfigureAwait(false);
            await ReplySafeAsync(component, deferred,
                removed != null
                    ? $"✅ Атавизм «{removed}» снят."
                    : "✅ Последний атавизм снят.",
                ephemeral: true);
        }

        /// <summary>
        /// Сбросить аккумуляторы успехов сдерживания (Frenzy и Rötschreck).
        /// Используется рассказчиком вручную: например, при начале новой
        /// сцены, когда персонаж «остыл», или после долгого перерыва в
        /// приступе. По правилам V20 аккумулятор обнуляется автоматически
        /// при FullySuppressed, но явная кнопка удобна для админ-сценариев.
        /// </summary>
        private async Task HandleResetAccumulators(
            SocketMessageComponent component,
            VampireCharacter character,
            ulong guildId,
            bool deferred)
        {
            var frBefore = character.FrenzyAccumulatedSuccesses;
            var rsBefore = character.RötschreckAccumulatedSuccesses;
            if (frBefore == 0 && rsBefore == 0)
            {
                await ReplySafeAsync(component, deferred,
                    "ℹ️ Аккумуляторы уже пусты.", ephemeral: true);
                return;
            }
            VampireFrenzyResolver.ResetAccumulators(character);
            await _storage.UpsertAsync(character).ConfigureAwait(false);
            await VampireSyncHelper.RequestDebounceAsync(guildId, character.CharacterId, component.User.Id).ConfigureAwait(false);
            var reply =
                $"🧹 Аккумуляторы сброшены " +
                $"(было: ярость {frBefore}, Ротшрек {rsBefore}).";
            await ReplySafeAsync(component, deferred, reply, ephemeral: true);
        }

        /// <summary>
        /// «Взять себя в руки» (V20 печатная 324): потрать 1 пк воли —
        /// персонаж контролирует себя один ход, пока проверка ярости не
        /// окончательно пройдена или не решён рассказчик. Аккумулятор
        /// сдерживания НЕ меняется: это не успех проверки, а прямое усилие воли.
        /// </summary>
        private async Task HandleSpendWillpowerHold(
            SocketMessageComponent component,
            VampireCharacter character,
            ulong guildId,
            bool deferred)
        {
            // П.6 фидбека: перед тратой подтягиваем запас WP к потолку
            // (Смелость + bonus) — иначе старый персонаж с легаси-дефолтом 5
            // получит отказ «воли не осталось» при честном потолке 6+.
            character.EnsureWillpowerPointsValid();
            if (character.WillpowerPoints <= 0)
            {
                await ReplySafeAsync(component, deferred,
                    "❌ Воли не осталось — взять себя в руки нечем.", ephemeral: true);
                return;
            }

            var wpBefore = character.WillpowerPoints;
            character.WillpowerPoints -= 1;
            await _storage.UpsertAsync(character).ConfigureAwait(false);
            await VampireSyncHelper.RequestDebounceAsync(guildId, character.CharacterId, component.User.Id).ConfigureAwait(false);

            BotLogger.Info(LogCategory.VtM,
                $"[FrenzyWpHold] charId={character.CharacterId} wpBefore={wpBefore} wpAfter={character.WillpowerPoints}.");

            await ReplySafeAsync(component, deferred,
                $"🧠 Персонаж потратил 1 пункт воли и взял себя в руки на ход " +
                $"(воля: {wpBefore} → {character.WillpowerPoints}). " +
                "После хода Зверь снова берёт верх, если ярость не исчерпана.",
                ephemeral: true);
        }

        /// <summary>
        /// Открыть SelectMenu со списком стимулов V20 для выбранного типа ярости.
        /// Меню шлётся в DM как новое эфемерное сообщение с кратким пояснением.
        /// </summary>
        private async Task HandleStimulusMenuAsync(
            SocketMessageComponent component,
            VampireCharacter character,
            VampireFrenzyResolver.FrenzyKind kind,
            ulong guildId,
            bool deferred)
        {
            var stimuli = kind == VampireFrenzyResolver.FrenzyKind.Frenzy
                ? VampireFrenzyResolver.FrenzyStimuli
                : VampireFrenzyResolver.RötschreckStimuli;
            var menuBuilder = new SelectMenuBuilder()
                .WithCustomId(VampireFrenzyStimulusComponents.BuildMenuId(kind, character.CharacterId))
                .WithPlaceholder(kind == VampireFrenzyResolver.FrenzyKind.Frenzy
                    ? "Что вызвало приступ ярости? (V20 стр. 323)"
                    : "Что вызвало Ротшрек? (V20 стр. 324)")
                .WithMinValues(1)
                .WithMaxValues(1);
            foreach (var s in stimuli)
            {
                // «Ужасный поступок» (V20 стр. 323) — сложность вычисляется от Совести, а не берётся из таблицы.
                var isHorrorAct = kind == VampireFrenzyResolver.FrenzyKind.Frenzy
                    && string.Equals(s.Key, "horror_act", StringComparison.OrdinalIgnoreCase);
                menuBuilder.AddOption(
                    isHorrorAct
                        ? $"{s.Label}  —  сложность 9 − совесть"
                        : $"{s.Label}  —  сложность {s.Complexity}",
                    s.Key,
                    s.Hint);
            }
            var components = new ComponentBuilder().WithSelectMenu(menuBuilder).Build();

            var title = kind == VampireFrenzyResolver.FrenzyKind.Frenzy
                ? "🩸 Стимул ярости"
                : "🌑 Стимул Ротшрека";
            var text = $"{title}\nВыбери причину приступа — от неё зависит сложность проверки сдерживания.";
            if (deferred)
                await component.FollowupAsync(text, components: components, ephemeral: true).ConfigureAwait(false);
            else
                await component.RespondAsync(text, components: components, ephemeral: true).ConfigureAwait(false);
        }

        /// <summary>
        /// Обработка выбора стимула из меню: бросок проверки сдерживания
        /// с указанной сложностью. Сложность берётся из таблицы
        /// <see cref="VampireFrenzyResolver.FrenzyStimuli"/>/
        /// <see cref="VampireFrenzyResolver.RötschreckStimuli"/>, потом
        /// прогоняется через <see cref="VampireFrenzyResolver.ComputeDifficulty"/>
        /// (Бруха +2, кэп 10).
        /// </summary>
        public async Task HandleStimulusSelectedAsync(SocketMessageComponent component)
        {
            if (component == null) return;
            // Бросок на сервере публикуем обычным сообщением в канал — кубы
            // должны быть видны всем («все кубики на сервере — не эфемерные»).
            // В ЛС остаёмся ephemeral. Ошибки всегда ephemeral: их текст
            // доставляется и после дефера (прежде ветки «if (!deferred)»
            // молча пропадали — выбор меню «не реагировал»).
            bool publicRoll = component.GuildId.HasValue;
            bool deferred = false;
            try
            {
                await component.DeferAsync(ephemeral: !publicRoll);
                deferred = true;
            }
            catch
            {
                // На случай уже ответившего interaction — продолжаем без deferral.
            }

            try
            {
                if (!VampireFrenzyStimulusComponents.TryParseMenu(component.Data.CustomId,
                        out var kind, out var characterId))
                {
                    await ReplySafeAsync(component, deferred,
                        "⚠️ Не удалось разобрать выбор стимула.", ephemeral: true);
                    return;
                }
                var guildId = component.GuildId.HasValue ? component.GuildId.Value : 0;
                if (guildId == 0)
                {
                    // Из DM — берём по последней активной гильдии игрока.
                    var ownerId = component.User.Id;
                    guildId = VampireActiveRegistry.Instance.GetLastGuildForPlayer(ownerId);
                    if (guildId == 0)
                    {
                        await ReplySafeAsync(component, deferred,
                            "⚠️ Не удалось определить сервер листа.", ephemeral: true);
                        return;
                    }
                }
                var storage = await VampireStorageCache.GetAsync(guildId);
                var character = storage.GetByCharacterId(characterId);
                if (character == null)
                {
                    await ReplySafeAsync(component, deferred,
                        "❌ Персонаж не найден.", ephemeral: true);
                    return;
                }
                if (component.User.Id != character.PlayerId)
                {
                    await ReplySafeAsync(component, deferred,
                        "⛔ Это не твой персонаж.", ephemeral: true);
                    return;
                }

                var selected = component.Data.Values?.FirstOrDefault();
                if (string.IsNullOrEmpty(selected))
                {
                    await ReplySafeAsync(component, deferred,
                        "⚠️ Стимул не выбран.", ephemeral: true);
                    return;
                }
                var stimulus = VampireFrenzyResolver.FindStimulus(kind, selected);
                if (stimulus == null)
                {
                    await ReplySafeAsync(component, deferred,
                        $"⚠️ Неизвестный стимул: {selected}.", ephemeral: true);
                    return;
                }

                var conscience = character.Virtues?.TryGetValue(VampireParameterCatalog.VirtueConscience, out var cons) == true ? cons : 1;
                // «Ужасный поступок» (V20 стр. 323): сложность = 9 − Совесть вместо табличной.
                var stimComplexity = kind == VampireFrenzyResolver.FrenzyKind.Frenzy
                    && string.Equals(stimulus.Key, "horror_act", StringComparison.OrdinalIgnoreCase)
                    ? VampireFrenzyResolver.HorrorActDifficulty(conscience)
                    : stimulus.Complexity;
                var computedDifficulty = VampireFrenzyResolver.ComputeDifficulty(
                    kind: kind,
                    stimulusComplexity: stimComplexity,
                    conscience: conscience,
                    clan: character.Clan ?? "",
                    character: character);

                var accumulated = VampireFrenzyResolver.GetAccumulated(character, kind);
                var result = VampireFrenzyResolver.Roll(
                    character: character,
                    kind: kind,
                    difficulty: computedDifficulty,
                    accumulatedSuccesses: accumulated,
                    rng: _rng,
                    rollAtavism: true);
                character.LastFrenzyRollSummary = result.Describe();
                await storage.UpsertAsync(character).ConfigureAwait(false);
                await VampireSyncHelper.RequestDebounceAsync(guildId, character.CharacterId, component.User.Id).ConfigureAwait(false);

                var brief = result.Describe();
                var dicePreview = FormatDiceRoll(result);
                var stimulusText = $"🎯 Стимул: **{stimulus.Label}** (сложность {computedDifficulty})";
                var reply = $"{stimulusText}\n{brief}\nКубы: {dicePreview}";
                await ReplySafeAsync(component, deferred, reply, ephemeral: !publicRoll);
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.Discord,
                    $"VampireFrenzyButtonHandler.HandleStimulusSelected failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private async Task HandleRoll(SocketMessageComponent component, VampireCharacter character,
            VampireFrenzyResolver.FrenzyKind kind, int difficulty, ulong guildId, bool deferred)
        {
            // Полная логика через VampireFrenzyResolver:
            //   • Пули: добродетель (Самоконтроль / Смелость), кэп 5.
            //   • Бруха: сложность +2 (кэп 10) через ComputeDifficulty.
            //   • Инстинкты → автопровал.
            //   • Гангрел: при провале автоматически выбирается атавизм.
            //   • Учитывается accumulatedSuccesses (для повторных попыток в том же ходу) —
            //     хранится на персонаже (FrenzyAccumulatedSuccesses / RötschreckAccumulatedSuccesses).
            var computedDifficulty = VampireFrenzyResolver.ComputeDifficulty(
                kind: kind,
                stimulusComplexity: difficulty,
                conscience: character.Virtues?.TryGetValue(VampireParameterCatalog.VirtueConscience, out var cons) == true ? cons : 1,
                clan: character.Clan ?? "",
                character: character);

            var accumulated = VampireFrenzyResolver.GetAccumulated(character, kind);

            var result = VampireFrenzyResolver.Roll(
                character: character,
                kind: kind,
                difficulty: computedDifficulty,
                accumulatedSuccesses: accumulated,
                rng: _rng,
                rollAtavism: true);

            // Сохраняем краткую сводку на персонаже — она пойдёт в embed блока ярости
            // и в DM-уведомление без полного дубля статуса.
            character.LastFrenzyRollSummary = result.Describe();

            // Если что-то поменялось на персонаже (атавизм, аккумулятор) — сохранить и
            // синхронизировать открытые DM-блоки (атавизм виден в листе/блоках).
            await _storage.UpsertAsync(character).ConfigureAwait(false);
            await VampireSyncHelper.RequestDebounceAsync(guildId, character.CharacterId, component.User.Id).ConfigureAwait(false);

            // В DM шлём КОРОТКОЕ уведомление: одна строка результата, без полного
            // дубля статуса, который уже показывается в блоке ярости на листе.
            var brief = result.Describe();
            var dicePreview = FormatDiceRoll(result);
            if (deferred)
            {
                await component.FollowupAsync(
                    $"{brief}\nКубы: {dicePreview}",
                    ephemeral: true).ConfigureAwait(false);
            }
            else
            {
                await component.RespondAsync(
                    $"{brief}\nКубы: {dicePreview}",
                    ephemeral: true).ConfigureAwait(false);
            }
        }

        /// <summary>Превью значений кубов для embed из фактического броска (без повторного rng).</summary>
        private static string FormatDiceRoll(VampireFrenzyResolver.FrenzyRollResult result)
        {
            if (result.PoolSize == 0 || result.Dice == null || result.Dice.Count == 0)
                return "—";
            return string.Join(" ", result.Dice);
        }
    }
}
