using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Discord;
using RPBot;
using RPBot.SlashModules;
using RPBot.VtM;
using Xunit;

namespace RPBot.SmokeTests;

/// <summary>
/// Тесты embed'а быстрого броска рассказчика (/v_stroll, блок A
/// ST-инструментария). Метод BuildStrollEmbed приватный — вызываем через
/// reflection (InternalsVisibleTo в проекте нет). Броски берём честные —
/// RollV5 + EvaluateHybrid на SeededRandom, как в проде.
/// </summary>
public class VampireStrollEmbedTests
{
    private const BindingFlags Flags =
        BindingFlags.NonPublic | BindingFlags.Static;

    private static Embed CallBuildStrollEmbed(
        List<(V5RollResult Result, HybridRollResult Hybrid)> rolls,
        int pool, int hunger, int difficulty, string? spec, string? label,
        bool hasStrip)
    {
        var method = typeof(VampireRollSlashModule).GetMethod(
            "BuildStrollEmbed", Flags);
        Assert.NotNull(method);

        var result = method!.Invoke(null, new object?[]
        {
            rolls, pool, hunger, difficulty, spec, label, hasStrip,
        });
        Assert.IsType<Embed>(result);
        return (Embed)result!;
    }

    private static List<(V5RollResult, HybridRollResult)> MakeRolls(
        int count)
    {
        var rolls = new List<(V5RollResult, HybridRollResult)>(count);
        for (var i = 0; i < count; i++)
        {
            var result = VampireDicePool.RollV5(
                poolSize: 4, hunger: 0, rng: new SeededRandom(100 + i));
            var hybrid = VampireDicePool.EvaluateHybrid(
                result.RegularDice ?? Array.Empty<int>(),
                result.HungerDice ?? Array.Empty<int>(),
                null);
            rolls.Add((result, hybrid));
        }
        return rolls;
    }

    [Fact]
    public void SingleRoll_HasPoolAndOutcomeFields()
    {
        var embed = CallBuildStrollEmbed(
            MakeRolls(1), pool: 4, hunger: 0, difficulty: 6,
            spec: null, label: "Проверка двери", hasStrip: false);

        Assert.NotNull(embed.Fields.FirstOrDefault(f => f.Name == "\u200bПодпись"));
        var pool = embed.Fields.First(f => f.Name == "Пул").Value;
        Assert.Contains("**4** d10", pool);
        Assert.Contains("без голода", pool);

        var outcome = embed.Fields.First(f => f.Name == "Итог").Value;
        Assert.Contains("Успехи:", outcome);
        Assert.Contains("Сложность: **6**", outcome);
    }

    [Fact]
    public void MassRoll_HasRollListAndSummary()
    {
        var rolls = MakeRolls(3);
        var embed = CallBuildStrollEmbed(
            rolls, pool: 4, hunger: 0, difficulty: 6,
            spec: null, label: null, hasStrip: false);

        var list = embed.Fields.First(f => f.Name == "Итог по броскам").Value;
        Assert.Contains("Сложность: **6**", list);
        // Картинка strip-строк вытеснила сырые значения: список компактный
        // «#N → итог: исход» (сырые кубы видны только на PNG).
        Assert.Contains("#1 →", list);
        Assert.Contains("#3 →", list);
        Assert.DoesNotContain("[", list);

        var summary = embed.Fields.First(f => f.Name == "Сводка").Value;
        Assert.Contains("Бросков: **3**", summary);
        // Кубов в пуле 4, единиц нет → ботч невозможен; неудача/провал/успех —
        // три броска, каждый принадлежит ровно одной из категорий.
        var wins = summary.Contains("успешных: **1**");
        var fails = summary.Contains("неудач: **1**");
        var botches = summary.Contains("провалов: **1**");
        Assert.Equal(3, new[] { wins, fails, botches }.Count(v => v));
    }

    [Fact]
    public void SpecRoll_PoolFieldMentionsIt()
    {
        // Фиксированный бросок: 10-ка в regular со специализацией даёт
        // SpecBonus = +1 (эталон: спец-бонус только при не-кровавом исходе).
        var hybrid = VampireDicePool.EvaluateHybrid(
            new[] { 10, 4, 4, 4 }, Array.Empty<int>(), "Взлом");
        var fixedRolls = new List<(V5RollResult, HybridRollResult)>
        {
            (new V5RollResult(
                new[] { 10, 4, 4, 4 }, Array.Empty<int>(),
                1, 0, 0, 1, false, false, false), hybrid),
        };

        var embed = CallBuildStrollEmbed(
            fixedRolls, pool: 4, hunger: 0, difficulty: 6,
            spec: "Взлом", label: null, hasStrip: false);

        Assert.Contains("«Взлом»", embed.Fields.First(f => f.Name == "Пул").Value);
        var outcome = embed.Fields.First(f => f.Name == "Итог").Value;
        Assert.Contains("Специализация: +1", outcome);
    }
}