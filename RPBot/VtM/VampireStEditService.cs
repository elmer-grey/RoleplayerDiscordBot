using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RPBot;
using RPBot.Util;

namespace RPBot.VtM
{
    /// <summary>Что именно правим в листе (опция «поле» /v_stedit).</summary>
    public enum StEditKind
    {
        WillpowerMax,
        WillpowerPoints,
        Hunger,
        Humanity,
        Virtue,
        Attribute,
        Ability,
        Discipline,
        Merit,
        Flaw,
        Health,
        Experience,
    }

    /// <summary>Семантика действия (опция «действие» /v_stedit).</summary>
    public enum StEditAction
    {
        Set,
        Add,
        Sub,
        Heal,
        Reset,
    }

    /// <summary>Тип урона/лечения (опция «тип»).</summary>
    public enum StEditDamageType
    {
        None,
        NonLethal,
        Lethal,
        Aggravated,
    }

    /// <summary>
    /// Заявка на точечную правку листа: собрана из опций slash-команды,
    /// подтверждается кнопкой в ephemeral-ответе.
    /// </summary>
    public sealed class StEditRequest
    {
        public ulong GuildId { get; init; }
        public Guid CharacterId { get; init; }
        public string CharacterName { get; init; } = "";
        public StEditKind Kind { get; init; }
        public StEditAction Action { get; init; }
        public StEditDamageType DamageType { get; init; }
        public string TargetName { get; init; } = "";
        public int Amount { get; init; }
        public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

        /// <summary>Человекочитаемое название типа урона («лёгкий»/…).</summary>
        public string DamageTypeName => DamageTypeHuman(DamageType);

        private static string DamageTypeHuman(StEditDamageType type) => type switch
        {
            StEditDamageType.NonLethal => "лёгкий",
            StEditDamageType.Lethal => "тяжёлый",
            StEditDamageType.Aggravated => "губительный",
            _ => "",
        };
    }

    /// <summary>
    /// План правки: строки для подтверждения + делегат, вносящий изменения
    /// в персонажа. Выполняется ТОЛЬКО после подтверждения кнопкой; перед
    /// применением план всегда строится заново на актуальном состоянии.
    /// </summary>
    public sealed class StEditPlan
    {
        public IReadOnlyList<string> Lines { get; init; } = Array.Empty<string>();
        public Action<VampireCharacter> Apply { get; init; } = _ => { };
    }

    /// <summary>
    /// Ядро инструментария рассказчика (блок D): сборка заявки /v_stedit,
    /// построение плана правки и его применение. Без систем прав — по решению
    /// владельца (Пункт 11) новые ST-гейты не вводятся; каждое применение
    /// попадает в лог [v_stedit][APPLIED] и запускает немедленную
    /// синхронизацию листа.
    /// </summary>
    /// <remarks>
    /// <para>Контракт: <see cref="TryBuildRequest"/> проверяет только комбинацию
    /// опций (быстрый ephemeral-отказ), <see cref="Plan"/> строит план БЕЗ
    /// изменения персонажа (здоровье считается на копии шкалы) и ругается на
    /// неверные диапазоны, <see cref="ApplyAsync"/> выполняет план и сохраняет.
    /// План строится дважды — на превью и на подтверждении кнопки — так что
    /// правка применяется к актуальному состоянию листа, а не к снэпшоту.</para>
    /// </remarks>
    public static class VampireStEditService
    {
        public const int MaxDamageMarks = 7;

        private static readonly IReadOnlyList<string> AttributeCatalog =
            VampireParameterCatalog.Physical
                .Concat(VampireParameterCatalog.Social)
                .Concat(VampireParameterCatalog.Mental)
                .ToList();

        private static readonly IReadOnlyList<string> AbilityCatalog =
            VampireParameterCatalog.Talents
                .Concat(VampireParameterCatalog.Skills)
                .Concat(VampireParameterCatalog.Knowledges)
                .ToList();

        /// <summary>Токены опции «поле» → <see cref="StEditKind"/>.</summary>
        public static bool TryKind(string token, out StEditKind kind)
        {
            switch (token)
            {
                case "воля": kind = StEditKind.WillpowerMax; return true;
                case "точки воли": kind = StEditKind.WillpowerPoints; return true;
                case "голод": kind = StEditKind.Hunger; return true;
                case "здоровье": kind = StEditKind.Health; return true;
                case "человечность": kind = StEditKind.Humanity; return true;
                case "совесть": kind = StEditKind.Virtue; return true;
                case "самоконтроль": kind = StEditKind.Virtue; return true;
                case "смелость": kind = StEditKind.Virtue; return true;
                case "опыт": kind = StEditKind.Experience; return true;
                case "атрибут": kind = StEditKind.Attribute; return true;
                case "навык": kind = StEditKind.Ability; return true;
                case "дисциплина": kind = StEditKind.Discipline; return true;
                case "достоинство": kind = StEditKind.Merit; return true;
                case "изъян": kind = StEditKind.Flaw; return true;
                default: kind = StEditKind.WillpowerMax; return false;
            }
        }

        /// <summary>Токены опции «действие» → <see cref="StEditAction"/>.</summary>
        public static bool TryParseAction(string token, out StEditAction action)
        {
            switch (token)
            {
                case "установить": action = StEditAction.Set; return true;
                case "прибавить": action = StEditAction.Add; return true;
                case "вычесть": action = StEditAction.Sub; return true;
                case "залечить": action = StEditAction.Heal; return true;
                case "сбросить": action = StEditAction.Reset; return true;
                default: action = StEditAction.Set; return false;
            }
        }

        private static bool TryParseDamageType(
            string? token, out StEditDamageType type)
        {
            type = token switch
            {
                "лёгкий" => StEditDamageType.NonLethal,
                "тяжёлый" => StEditDamageType.Lethal,
                "губительный" => StEditDamageType.Aggravated,
                _ => StEditDamageType.None,
            };
            return type != StEditDamageType.None;
        }

        /// <summary>Нормализация имени по каталогу (без учёта регистра).</summary>
        private static string CanonName(IEnumerable<string> catalog, string input)
        {
            foreach (var c in catalog)
                if (string.Equals(c, input, StringComparison.OrdinalIgnoreCase))
                    return c;
            return input.Trim();
        }

        /// <summary>
        /// Собрать заявку из опций slash-команды. Возвращает текст ошибки
        /// (null — ок, заявка в <paramref name="request"/>).
        /// </summary>
        public static string? TryBuildRequest(
            ulong guildId, Guid characterId, string characterName,
            string fieldToken, string actionToken, string? targetName,
            int? amount, string? damageTypeToken, out StEditRequest? request)
        {
            request = null;

            if (characterId == Guid.Empty)
                return "Не удалось определить персонажа.";

            if (!TryKind(fieldToken, out var kind))
                return $"Неизвестное поле «{fieldToken}».";
            if (!TryParseAction(actionToken, out var action))
                return $"Неизвестное действие «{actionToken}».";

            var damageType = StEditDamageType.None;
            if (kind == StEditKind.Health && action != StEditAction.Reset)
            {
                if (!TryParseDamageType(damageTypeToken, out damageType))
                    return "Для здоровья укажи «тип» — лёгкий, тяжёлый или губительный.";
            }

            var target = (targetName ?? "").Trim();

            if (kind is StEditKind.Attribute or StEditKind.Ability
                or StEditKind.Discipline or StEditKind.Merit or StEditKind.Flaw)
            {
                if (target.Length == 0)
                    return $"Для поля «{fieldToken}» укажи «имя».";
                if (target.Length > 64)
                    return "Имя — не длиннее 64 символов.";
            }
            else
            {
                // Для добродетели имя берётся из самой опции «поле»,
                // для скалярных полей опция «имя» игнорируется.
                target = kind == StEditKind.Virtue
                    ? CanonName(VampireParameterCatalog.Virtues, fieldToken)
                    : "";
            }

            if (action is StEditAction.Set or StEditAction.Add or StEditAction.Sub)
            {
                if (amount is null || amount < 0)
                    return "Для этого действия укажи «значение» — целое число ≥ 0.";
            }
            if (kind == StEditKind.Health && action == StEditAction.Add
                && amount is < 1 or > MaxDamageMarks)
                return $"За раз можно записать 1..{MaxDamageMarks} отметок урона.";
            if (kind == StEditKind.Health && action == StEditAction.Heal
                && amount is null or < 1)
                return "Для лечения укажи «значение» ≥ 1 (сколько ячеек залечить).";

            request = new StEditRequest
            {
                GuildId = guildId,
                CharacterId = characterId,
                CharacterName = characterName,
                Kind = kind,
                Action = action,
                DamageType = damageType,
                TargetName = target,
                Amount = amount ?? 0,
            };
            return null;
        }

        /// <summary>
        /// Построить план правки БЕЗ изменения персонажа (здоровье считается
        /// на копии шкалы). Ошибка → текст для пользователя, plan == null.
        /// </summary>
        public static string? Plan(
            StEditRequest request,
            VampireCharacter character,
            out StEditPlan? plan)
        {
            plan = null;
            var lines = new List<string>();

            switch (request.Kind)
            {
                case StEditKind.WillpowerMax:
                    {
                        // Отображаемая Воля вычисляется: Смелость + WillpowerBonus,
                        // кэп 1..10 (VampireFinishingResolver.ComputeWillpower);
                        // прямое свойство c.Willpower obsolete.
                        var courage = VampireAdvantagesResolver.GetVirtueValue(
                            character, VampireParameterCatalog.VirtueCourage);
                        var bonus = character.WillpowerBonus;
                        var cur = VampireFinishingResolver.ComputeWillpower(character);
                        var @new = ComputeScalar(request, cur, 1, 10, out var clamped);
                        if (clamped) return "Воля — от 1 до 10.";
                        var newBonus = @new - courage;
                        lines.Add($"Воля (постоянная): **{cur}** → **{@new}** " +
                            $"(бонус: **{bonus}** → **{newBonus}**)");
                        var value = newBonus;
                        plan = new StEditPlan
                        {
                            Lines = lines,
                            Apply = ch =>
                            {
                                ch.WillpowerBonus = value;
                                ch.EnsureWillpowerPointsValid();
                            },
                        };
                        return null;
                    }
#pragma warning disable CS0618
                case StEditKind.WillpowerPoints:
                    {
                        // Актуальный запас пунктов воли живёт в WillpowerPoints
                        // (его списывают кнопки переброса/истерии); потолок —
                        // ComputeWillpower = Смелость + бонус.
                        var ceiling = VampireFinishingResolver.ComputeWillpower(character);
                        var cur = Math.Min(character.WillpowerPoints, ceiling);
                        var @new = ComputeScalar(request, cur, 0, ceiling, out var clamped);
                        if (clamped) return $"Точки воли — от 0 до {ceiling} (потолок «Воля»).";
                        lines.Add($"Точки воли: **{cur}** → **{@new}** (потолок **{ceiling}**)");
                        var value = @new;
                        plan = new StEditPlan
                        {
                            Lines = lines,
                            Apply = ch =>
                            {
                                // Осознанная установка запаса рассказчиком —
                                // после неё одноразовая легаси-инициализация
                                // (EnsureWillpowerPointsValid тянет points к
                                // потолку для старых персонажей) не должна
                                // перезаписывать осознанное значение:
                                // репорт 2026-10-28 «Set 6 → стало 7/7».
                                ch.WillpowerPointsInitialized = true;
                                ch.WillpowerPoints = value;
                                ch.EnsureWillpowerPointsValid();
                            },
                        };
                        return null;
                    }
#pragma warning restore CS0618

                case StEditKind.Hunger:
                    {
                        var cur = character.Hunger;
                        var @new = ComputeScalar(request, cur, 0, 5, out var clamped);
                        if (clamped) return "Голод — от 0 до 5 (0 = без голода: без кровавых пометок).";
                        lines.Add($"Голод: **{cur}** → **{@new}**");
                        var value = @new;
                        plan = new StEditPlan
                        {
                            Lines = lines,
                            Apply = ch =>
                            {
                                ch.Hunger = value;
                                // Ярость V5 уходит при Голоде ≤ 1 (насытился).
                                VampireHungerFrenzy.SweepFrenzyState(ch);
                            },
                        };
                        return null;
                    }

                case StEditKind.Humanity:
                    {
                        // Отображаемая Человечность вычисляется: Совесть +
                        // Самоконтроль + HumanityBonus (VampireFinishingResolver
                        // .ComputeHumanity; прямое свойство c.Humanity obsolete).
                        var con = VampireAdvantagesResolver.GetVirtueValue(
                            character, VampireParameterCatalog.VirtueConscience);
                        var scl = VampireAdvantagesResolver.GetVirtueValue(
                            character, VampireParameterCatalog.VirtueSelfControl);
                        var bonus = character.HumanityBonus;
                        var cur = VampireFinishingResolver.ComputeHumanity(character);
                        var @new = ComputeScalar(request, cur, 0, 10, out var clamped);
                        if (clamped) return "Человечность — от 0 до 10.";
                        var newBonus = @new - (con + scl);
                        lines.Add($"Человечность: **{cur}** → **{@new}** " +
                            $"(бонус: **{bonus}** → **{newBonus}**)");
                        if (@new == 0)
                            lines.Add("_Отображаемая Человечность не опускается " +
                                "ниже 1 (сырая = 0 хранится в бонусе)._");
                        var value = newBonus;
                        plan = new StEditPlan
                        {
                            Lines = lines,
                            Apply = ch => ch.HumanityBonus = value,
                        };
                        return null;
                    }

                case StEditKind.Virtue:
                    {
                        var name = request.TargetName;
                        var cur = character.Virtues.TryGetValue(name, out var v) ? v : 0;
                        var @new = ComputeScalar(request, cur, 0, 5, out var clamped);
                        if (clamped) return "Добродетель — от 0 до 5.";
                        lines.Add($"Добродетель «{name}»: **{cur}** → **{@new}**");
                        if (name != VampireParameterCatalog.VirtueCourage)
                            lines.Add("_Человечность пересчитается автоматически " +
                                "(Совесть + Самоконтроль + бонус)._");
                        var value = @new;
                        var key = name;
                        plan = new StEditPlan
                        {
                            Lines = lines,
                            Apply = ch => ch.Virtues[key] = value,
                        };
                        return null;
                    }

                case StEditKind.Attribute:
                case StEditKind.Ability:
                    {
                        var canonical = CanonName(
                            request.Kind == StEditKind.Attribute
                                ? AttributeCatalog : AbilityCatalog,
                            request.TargetName);
                        var isAttribute = request.Kind == StEditKind.Attribute;
                        int cur, basis;
                        if (isAttribute)
                        {
                            cur = character.GetAttributeValue(canonical);
                            basis = character.AttributesStruct != null
                                ? VampireAttributesResolver.GetAttributeValue(
                                    character.AttributesStruct, canonical)
                                : 0;
                        }
                        else
                        {
                            cur = character.GetAbilityValue(canonical);
                            basis = character.AbilitiesStruct != null
                                ? VampireAbilitiesResolver.GetAbilityValue(
                                    character.AbilitiesStruct, canonical)
                                : 0;
                        }

                        var label = isAttribute ? "Характеристика" : "Навык";
                        var @new = ComputeScalar(request, cur, 0, 5, out var clamped);
                        if (clamped) return $"{label} «{canonical}» — от 0 до 5.";

                        // Словарь Attributes хранит freebie-НАДБАВКУ к базовому
                        // значению шага визарда (см. GetAttributeValue /
                        // GetAbilityValue) — и для характеристик, и для навыков.
                        var freebie = Math.Clamp(@new - basis, 0, 5);
                        lines.Add($"{label} «{canonical}»: **{cur}** → **{@new}**");
                        var value = freebie;
                        var key = canonical;
                        plan = new StEditPlan
                        {
                            Lines = lines,
                            Apply = ch => ch.Attributes[key] = value,
                        };
                        return null;
                    }

                case StEditKind.Discipline:
                    {
                        var name = CanonName(
                            VampireParameterCatalog.AllDisciplines, request.TargetName);
                        var cur = character.Disciplines.TryGetValue(name, out var v) ? v : 0;
                        var @new = ComputeScalar(request, cur, 0, 5, out var clamped);
                        if (clamped) return "Дисциплина — от 0 до 5.";
                        lines.Add(@new == 0
                            ? $"Дисциплина «{name}»: удалена (была **{cur}**)"
                            : $"Дисциплина «{name}»: **{cur}** → **{@new}**");
                        var value = @new;
                        var key = name;
                        plan = new StEditPlan
                        {
                            Lines = lines,
                            Apply = ch =>
                            {
                                if (value == 0) ch.Disciplines.Remove(key);
                                else ch.Disciplines[key] = value;
                            },
                        };
                        return null;
                    }

                case StEditKind.Merit:
                case StEditKind.Flaw:
                    {
                        var name = request.TargetName;
                        var isMerit = request.Kind == StEditKind.Merit;
                        var dict = isMerit ? character.Merits : character.Flaws;
                        var label = isMerit ? "Достоинство" : "Изъян";
                        var cur = dict.TryGetValue(name, out var v) ? v : 0;
                        var @new = ComputeScalar(request, cur, 0, 5, out var clamped);
                        if (clamped) return $"{label} — ранг от 0 до 5 (0 = удалить).";
                        lines.Add(@new == 0
                            ? $"{label} «{name}»: удалено (было **{cur}**)"
                            : $"{label} «{name}»: **{cur}** → **{@new}**");
                        var value = @new;
                        var key = name;
                        var forKey = isMerit;
                        plan = new StEditPlan
                        {
                            Lines = lines,
                            Apply = ch =>
                            {
                                var d = forKey ? ch.Merits : ch.Flaws;
                                if (value == 0) d.Remove(key);
                                else d[key] = value;
                            },
                        };
                        return null;
                    }

                case StEditKind.Health:
                    {
                        var h = character.Health ?? new HealthState(HealthTable.Size);
                        // План не трогает настоящую шкалу — работаем с копией;
                        // при Apply те же операции переигрываются по заявке.
                        var clone = new HealthState(
                            h.Size, (CellState[])h.Cells.Clone(), h.IsDead, h.IsTorpor);
                        var before = clone.Render();
                        string? healthError = ApplyHealthOps(clone, request, out var note);
                        if (healthError != null) return healthError;
                        lines.Add("Здоровье:");
                        lines.Add($"~ {before}");
                        lines.Add($"→ {clone.Render()}");
                        AddHealthStateNotes(lines, clone);
                        if (note != null) lines.Add(note);
                        plan = new StEditPlan
                        {
                            Lines = lines,
                            Apply = ch =>
                            {
                                ch.Health ??= new HealthState(HealthTable.Size);
                                ApplyHealthOps(ch.Health, request, out _);
                            },
                        };
                        return null;
                    }

                case StEditKind.Experience:
                    {
                        var cur = character.ExperienceCurrent;
                        var total = character.ExperienceTotal;
                        int newCur, newTotal;
                        switch (request.Action)
                        {
                            case StEditAction.Add:
                                newCur = cur + request.Amount;
                                newTotal = total + request.Amount;
                                lines.Add($"Опыт начислен **+{request.Amount}** " +
                                    $"(тек. **{cur}** → **{newCur}**, всего **{total}** → **{newTotal}**)");
                                break;
                            case StEditAction.Sub:
                                // Списание STом — сырая правка, минуя таблицу
                                // покупки по V20 стр. 141: уменьшаем только текущий запас.
                                newCur = Math.Max(0, cur - request.Amount);
                                newTotal = total;
                                lines.Add($"Опыт списан **−{request.Amount}** " +
                                    $"(тек. **{cur}** → **{newCur}**)");
                                break;
                            default:
                                if (request.Amount < 0)
                                    return "Опыт не может быть отрицательным.";
                                newCur = request.Amount;
                                newTotal = total;
                                lines.Add($"Опыт (текущий): **{cur}** → **{newCur}**");
                                break;
                        }
                        var curFinal = newCur;
                        var totalFinal = newTotal;
                        plan = new StEditPlan
                        {
                            Lines = lines,
                            Apply = ch =>
                            {
                                ch.ExperienceCurrent = curFinal;
                                ch.ExperienceTotal = totalFinal;
                            },
                        };
                        return null;
                    }

                default:
                    return "Поле пока не поддерживается.";
            }
        }

        /// <summary>Новое значение Set/Add/Sub с клэмпом и флагом «срезано».</summary>
        private static int ComputeScalar(
            StEditRequest request, int current, int min, int max, out bool clamped)
        {
            var target = request.Action switch
            {
                StEditAction.Set => request.Amount,
                StEditAction.Add => current + request.Amount,
                StEditAction.Sub => current - request.Amount,
                _ => current,
            };
            var @new = Math.Max(min, Math.Min(max, target));
            clamped = @new != target;
            return @new;
        }

        /// <summary>
        /// Проиграть операции со шкалой здоровья (в реальном объекте или копии).
        /// Возвращает текст ошибки (null — ок); в <paramref name="note"/>
        /// пишется пояснение о частично применённой правке. Правила: полный трек
        /// с добивкой нелетальным/тяжёлым → торпор, губительным → окончательная
        /// смерть (это делает сам HealthState), в торпоре шкала не меняется.
        /// </summary>
        private static string? ApplyHealthOps(
            HealthState h, StEditRequest request, out string? note)
        {
            note = null;

            if (h.IsDead && request.Action != StEditAction.Reset)
                return "☠️ Персонаж окончательно мёртв — доступен только «сбросить».";

            switch (request.Action)
            {
                case StEditAction.Reset:
                    h.Reset();
                    return null;

                case StEditAction.Add:
                    if (h.IsTorpor)
                        return "🛏 Персонаж в торпоре — шкала не меняется, урон не записывается.";
                    for (var i = 0; i < request.Amount; i++)
                    {
                        switch (request.DamageType)
                        {
                            case StEditDamageType.NonLethal: h.ApplyNonLethal(1); break;
                            case StEditDamageType.Lethal: h.ApplyLethal(1); break;
                            default: h.ApplyAggravated(1); break;
                        }
                        // Шкала не меняется после торпора/смерти — дальше писать
                        // нечего; перелив сам выставил флаг.
                        if (h.IsTorpor || h.IsDead)
                        {
                            var applied = i + 1;
                            note = applied < request.Amount
                                ? $"Остановлено на {applied} из {request.Amount} (торпор/смерть)."
                                : null;
                            break;
                        }
                    }
                    return null;

                case StEditAction.Heal:
                    if (h.IsTorpor)
                        return "🛏 Персонаж в торпоре — выход решается по правилам торпора.";
                    var healed = 0;
                    for (var i = 0; i < request.Amount; i++)
                    {
                        var ok = request.DamageType switch
                        {
                            StEditDamageType.NonLethal => h.HealNonLethalCell(),
                            StEditDamageType.Lethal => h.HealLethalCell(),
                            StEditDamageType.Aggravated => h.HealAggravatedCell(),
                            _ => false,
                        };
                        if (!ok) break;
                        healed++;
                    }
                    if (healed == 0)
                        return $"Нет ячеек с {request.DamageTypeName} уроном — лечить нечего.";
                    note = healed < request.Amount
                        ? $"Залечено {healed} из {request.Amount} — ячеек такого типа не хватает."
                        : null;
                    return null;

                default:
                    return "Для здоровья используется: «прибавить» (урон), «залечить», «сбросить».";
            }
        }

        private static void AddHealthStateNotes(List<string> lines, HealthState h)
        {
            if (h.IsDead) lines.Add("☠️ Окончательная смерть.");
            else if (h.IsTorpor) lines.Add("🛏 Торпор.");
            else if (h.IsIncapacitated) lines.Add("⚠️ При смерти.");
        }

        /// <summary>
        /// Применить план к персонажу, сохранить и синхронизировать листы.
        /// Возвращает итоговый текст для ответа либо null (персонаж исчез).
        /// </summary>
        public static async Task<string?> ApplyAsync(
            StEditRequest request, ulong executorId, StEditPlan plan)
        {
            var storage = await VampireStorageCache.GetAsync(request.GuildId);
            var character = storage?.GetByCharacterId(request.CharacterId);
            if (storage == null || character == null)
                return null;

            plan.Apply(character);
            await storage.UpsertAsync(character);

            BotLogger.Info(LogCategory.System,
                $"[v_stedit][APPLIED] executor={executorId} " +
                $"guild={request.GuildId} char={character.CharacterId} " +
                $"«{character.CharacterName}» поле={request.Kind} действие={request.Action} " +
                $"цель='{request.TargetName}' значение={request.Amount} тип={request.DamageTypeName}");

            _ = VampireSyncHelper.RequestImmediateSyncAsync(
                request.GuildId, character.CharacterId, executorId);

            return $"✅ «{character.CharacterName}»: " + string.Join("; ", plan.Lines);
        }
    }

    /// <summary>
    /// Ждущие подтверждения заявки /v_stedit. Одна заявка на пользователя —
    /// правки сериальны, повторный вызов команды перезаписывает предыдущую.
    /// TTL 15 минут; подтверждение забирает заявку (Take).
    /// </summary>
    public static class VampireStEditPendingStore
    {
        private const int TtlMinutes = 15;

        private sealed record Pending(StEditRequest Request, Guid CharacterId);

        private static readonly
            ConcurrentDictionary<ulong, Pending> _pending = new();

        public static void Put(ulong userId, StEditRequest request) =>
            _pending[userId] = new Pending(request, request.CharacterId);

        /// <summary>
        /// Забрать заявку (удаляет её). null — нет заявки, протухла (TTL 15 мин)
        /// или подтверждение относится к другому персонажу. Чужая кнопка НЕ
        /// снимает заявку: новая (актуальная) остаётся подтверждаемой.
        /// </summary>
        public static StEditRequest? Take(ulong userId, Guid characterId)
        {
            if (!_pending.TryGetValue(userId, out var pending))
                return null;
            if (pending.CharacterId != characterId)
                return null;
            if (!_pending.TryRemove(userId, out _))
                return null;
            if (DateTime.UtcNow - pending.Request.CreatedAt
                > TimeSpan.FromMinutes(TtlMinutes))
                return null;
            return pending.Request;
        }

        public static void Clear(ulong userId) => _pending.TryRemove(userId, out _);
    }
}
