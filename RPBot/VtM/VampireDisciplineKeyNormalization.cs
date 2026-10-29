using System;
using System.Collections.Generic;
using System.Text;

namespace RPBot.VtM;

/// <summary>
/// Миграция нормализации ключей словарей дисциплин при загрузке хранилища.
///
/// <para>История Армаделла (форензика 29.10.2026) показала, что ключи
/// <see cref="VampireCharacter.Disciplines"/> и
/// <see cref="VampireCharacter.FreebieDisciplines"/> могли переживать смену
/// клана (фикс чистки добавлен коммитом 1993421 уже ПОСЛЕ инцидента) и
/// содержать имена вне каталога V20 (опечатки «Затмени», каитиф-призраки).
/// Такой ключ невидим для UI-гейтов и накручивает «сумму дисциплин» на листе.</para>
///
/// <para>Что делает миграция:</para>
/// <list type="bullet">
/// <item>Регистровые варианты каталожных имён канонизируются
/// («затмение» → «Затмение»); конфликт (канонический ключ уже занят) —
/// только предупреждение, значения не теряются.</item>
/// <item>Ключи, отсутствующие в каталоге дисциплин, НЕ трогаются, но
/// логируются как «чужие» — у не-Каитифа это всегда след сбоя или ручной
/// правки; у Каитифа свободные имена слотов — легитимный контракт, поэтому
/// для него чужие ключи не логируются.</item>
/// </list>
///
/// <para>Миграция идемпотентна: канонические ключи остаются без изменений,
/// повторный запуск ничего не меняет и не логирует.</para>
/// </summary>
public static class VampireDisciplineKeyNormalization
{
    /// <summary>
    /// Применить нормализацию ко всем персонажам. Возвращает количество
    /// персонажей, у которых реально что-то поменялось (для решения
    /// «переписывать ли файл на диск» в <see cref="VampireStorage"/>).
    /// </summary>
    public static int Normalize(IDictionary<Guid, VampireCharacter> characters)
    {
        if (characters == null || characters.Count == 0) return 0;

        int changed = 0;
        foreach (var c in characters.Values)
        {
            if (c == null) continue;
            if (NormalizeCharacter(c)) changed++;
        }
        return changed;
    }

    /// <summary>Нормализовать словари дисциплин одного персонажа.</summary>
    public static bool NormalizeCharacter(VampireCharacter c)
    {
        if (c == null) return false;
        return NormalizeDict(c, c.Disciplines, "disciplines")
               | NormalizeDict(c, c.FreebieDisciplines, "disciplines_freebie");
    }

    private static bool NormalizeDict(
        VampireCharacter c, Dictionary<string, int>? dict, string label)
    {
        if (dict == null || dict.Count == 0) return false;

        // Каитиф: свободные имена слотов («Дисциплина 1» → «Воздействие») —
        // часть контракта Шага 4.1, чужой ключ у него не аномалия.
        bool isCaitiff = VampireAdvantagesCatalog.IsCaitiff(c.Clan);

        // 1) Чужие ключи: только диагностика, данные не трогаем — автоматическое
        //    удаление «некаталожных» ключей опасно (это чьи-то очки).
        foreach (var key in dict.Keys)
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            if (!isCaitiff && VampireParameterCatalog.NormalizeDiscipline(key) == null)
                BotLogger.Warn(LogCategory.VtM,
                    $"[DisciplineKeys] Персонаж {c.CharacterName} ({c.CharacterId:N}): " +
                    $"ключ «{key}» в {label} отсутствует в каталоге дисциплин V20 — оставлен без изменений (требует зачистки вручную)");
        }

        // 2) Регистровые варианты канонических имён — чиним.
        bool any = false;
        foreach (var (oldKey, canonical) in CollectCaseRenames(dict))
        {
            if (dict.ContainsKey(canonical))
            {
                BotLogger.Warn(LogCategory.VtM,
                    $"[DisciplineKeys] Персонаж {c.CharacterName} ({c.CharacterId:N}): " +
                    $"«{oldKey}» → «{canonical}» не выполнено — канонический ключ уже занят, значение «{oldKey}»={dict[oldKey]} сохранено");
                continue;
            }
            var value = dict[oldKey];
            dict.Remove(oldKey);
            dict[canonical] = value;
            any = true;
            BotLogger.Info(LogCategory.VtM,
                $"[DisciplineKeys] Персонаж {c.CharacterName} ({c.CharacterId:N}): " +
                $"ключ «{oldKey}» нормализован → «{canonical}» ({label})");
        }
        return any;
    }

    /// <summary>Снимок регистровых вариантов канонических имён до мутации словаря.</summary>
    private static List<(string Old, string Canonical)> CollectCaseRenames(
        Dictionary<string, int> dict)
    {
        var renames = new List<(string, string)>();
        foreach (var kv in dict)
        {
            var canonical = VampireParameterCatalog.NormalizeDiscipline(kv.Key);
            if (canonical == null
                || string.Equals(canonical, kv.Key, StringComparison.Ordinal))
                continue;
            renames.Add((kv.Key, canonical));
        }
        return renames;
    }
}