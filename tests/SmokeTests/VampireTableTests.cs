using System;
using System.Collections.Generic;
using System.Linq;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты блока J: панель «Стол партии» — <see cref="VampireTableEmbed"/>
/// и <see cref="VampireTableComponents"/>.
/// </summary>
public class VampireTableTests
{
    private static VampireCharacter NewChar(
        string name, ulong playerId = 1UL, string player = "nut68")
        => new VampireCharacter
        {
            CharacterId = Guid.NewGuid(),
            CharacterName = name,
            PlayerId = playerId,
            PlayerName = player,
        };

    // ── Общие правила панели ────────────────────────────────────────

    [Fact]
    public void Build_EmptyParty_NoFields_WithHint()
    {
        var embed = VampireTableEmbed.Build(new List<VampireCharacter>());
        Assert.NotNull(embed);
        Assert.Empty(embed!.Fields);
        Assert.Contains("Нет привязанных персонажей", embed.Description);
    }

    [Fact]
    public void Build_SkipsUnboundCharacters()
    {
        var unbound = NewChar("Свободный", playerId: 0);
        var bound = NewChar("Виктор", playerId: 1000);
        var embed = VampireTableEmbed.Build(new List<VampireCharacter> { unbound, bound });
        Assert.Single(embed!.Fields);
        Assert.Equal("Виктор", embed.Fields[0].Name);
    }

    [Fact]
    public void Build_SortsByCharacterName()
    {
        var list = new List<VampireCharacter>
        {
            NewChar("Борис", playerId: 1),
            NewChar("Ася", playerId: 2),
        };
        var embed = VampireTableEmbed.Build(list);
        Assert.Equal("Ася", embed!.Fields[0].Name);
        Assert.Equal("Борис", embed.Fields[1].Name);
    }

    [Fact]
    public void Build_MoreThan25_TakesFirst25_FooterMentionsCount()
    {
        var list = Enumerable.Range(0, 26)
            .Select(i => NewChar("Персонаж " + i.ToString("00"), playerId: (ulong)(i + 1)))
            .ToList();
        var embed = VampireTableEmbed.Build(list);
        Assert.Equal(VampireTableEmbed.MaxCharacters, embed!.Fields.Count());
        Assert.Contains("26", embed.Footer!.ToString());
    }

    // ── Поле персонажа ──────────────────────────────────────────────

    [Fact]
    public void Field_DefaultCharacter_WillpowerHungerExperience()
    {
        var c = NewChar("Виктор");
        var value = VampireTableEmbed.BuildField(c).Value.ToString()!;
        Assert.Contains("👤 nut68", value);
        // Знаменатель — вычисляемая Воля (Смелость + бонус, кэп 1..10),
        // а не легаси raw Willpower=5: у дефолтного персонажа Смелость 1
        // и бонуса нет, значит потолок 1, а запас клампится к потолку.
        // Прежнее ожидание «Воля: 5/5» фиксировало баг отображения.
        Assert.Contains("Воля: 1/1", value);
        Assert.Contains(VampireSheetEmbed.DotsString(1, 5), value);
        Assert.Contains("Голод: " + VampireSheetEmbed.DotsString(1, 5), value);
        Assert.Contains("(**1**)", value);
        Assert.Contains("Опыт: 0/0", value);
    }

    [Fact]
    public void Field_WillpowerBonus_RaisesCeilingAboveLegacyFive()
    {
        // Баг-репорт 2026-10-28: персонаж с Волей 6 (Смелость 3 + бонус 3)
        // показывался как «6/5» — знаменатель брался из устаревшего
        // c.Willpower (легаси-дефолт 5). Теперь потолок вычисляемый.
        var c = NewChar("Жаклин");
        c.Virtues[VampireParameterCatalog.VirtueCourage] = 3;
        c.WillpowerBonus = 3; // ComputeWillpower = 6
        c.WillpowerPoints = 6;
        var value = VampireTableEmbed.BuildField(c).Value.ToString()!;
        Assert.Contains("Воля: 6/6", value);
    }

    [Fact]
    public void Field_WillpowerPointsClampedToCeiling()
    {
        // Легаси-запас 5 при вычисляемом потолке 2 — table не должен
        // показывать запас больше потолка.
        var c = NewChar("Кевин");
        c.Virtues[VampireParameterCatalog.VirtueCourage] = 2;
        c.WillpowerBonus = 0; // ComputeWillpower = 2
        c.WillpowerPoints = 5;
        var value = VampireTableEmbed.BuildField(c).Value.ToString()!;
        Assert.Contains("Воля: 2/2", value);
    }

    [Fact]
    public void Field_HungerFive_WarnsBeastRage()
    {
        var c = NewChar("Виктор");
        c.Hunger = 5;
        var value = VampireTableEmbed.BuildField(c).Value.ToString()!;
        Assert.Contains("Зверь в ярости", value);
        Assert.Contains(VampireSheetEmbed.DotsString(5, 5), value);
    }

    [Fact]
    public void Field_NoPlayerName_OmitsPlayerLine()
    {
        var c = NewChar("Виктор", player: "");
        var value = VampireTableEmbed.BuildField(c).Value.ToString()!;
        Assert.DoesNotContain("👤", value);
    }

    // ── Здоровье ────────────────────────────────────────────────────

    [Fact]
    public void Health_NullHealth_EmptyTrack_NoStatus()
    {
        var c = NewChar("Виктор");
        c.Health = null;
        var value = VampireTableEmbed.BuildFieldValue(c);
        Assert.Contains("❤️ " + new string('□', HealthTable.Size), value);
        Assert.DoesNotContain("При смерти", value);
        Assert.DoesNotContain("Торпор", value);
        Assert.DoesNotContain("Окончательная смерть", value);
        Assert.DoesNotContain("-" , value.Substring(value.IndexOf("❤️", StringComparison.Ordinal)));
    }

    [Fact]
    public void Health_LethalDamage_ShowsTrackAndRowPenalty()
    {
        var c = NewChar("Виктор");
        var h = new HealthState(HealthTable.Size);
        h.ApplyLethal(3); // ✕✕✕□□□□ — нижняя занятая ячейка: «Ранен» −1
        c.Health = h;
        var line = VampireTableEmbed.BuildHealthLine(c);
        Assert.Contains("✕✕✕" + new string('□', HealthTable.Size - 3), line);
        Assert.Contains("Ранен", line);
        Assert.Contains("-1", line);
    }

    [Fact]
    public void Health_OnlyLightDamage_TopRow_NotAnnotated()
    {
        var c = NewChar("Виктор");
        var h = new HealthState(HealthTable.Size);
        h.ApplyNonLethal(1); // «Помят» +0 — не отмечаем
        c.Health = h;
        var line = VampireTableEmbed.BuildHealthLine(c);
        Assert.Contains("╱" , line);
        Assert.Contains(new string('□', HealthTable.Size - 1), line);
        Assert.DoesNotContain("Помят", line);
    }

    [Fact]
    public void Health_FullTrackOverflow_TorporAndIncapacitated()
    {
        var c = NewChar("Виктор");
        var h = new HealthState(HealthTable.Size);
        h.ApplyNonLethal(8); // полный трек + перелив → торпор
        c.Health = h;
        var line = VampireTableEmbed.BuildHealthLine(c);
        Assert.Contains("Торпор", line);
        Assert.Contains("При смерти", line);
        Assert.DoesNotContain("Едва жив", line);
    }

    [Fact]
    public void Health_Dead_ShowsDestroyedStatus()
    {
        var c = NewChar("Виктор");
        var cells = Enumerable.Repeat(CellState.Aggravated, HealthTable.Size).ToArray();
        c.Health = new HealthState(HealthTable.Size, cells, isDead: true);
        var line = VampireTableEmbed.BuildHealthLine(c);
        Assert.Contains("☠", line);
        Assert.Contains("Окончательная смерть", line);
        Assert.DoesNotContain("Торпор", line);
    }

    // ── Компоненты ──────────────────────────────────────────────────

    [Fact]
    public void Components_RefreshButton_ParsesBack()
    {
        const ulong guildId = 777UL;
        var comp = VampireTableComponents.Refresh(guildId);
        Assert.NotNull(comp);

        var id = VampireTableComponents.BuildId(guildId);
        Assert.True(VampireTableComponents.TryParseRefresh(id, out var parsed));
        Assert.Equal(guildId, parsed);
        Assert.True(VampireTableComponents.IsOurButton(id));
    }

    [Fact]
    public void Components_Parse_Garbage_ReturnsFalse()
    {
        Assert.False(VampireTableComponents.TryParseRefresh("", out _));
        Assert.False(VampireTableComponents.TryParseRefresh("vtm_btn:Description", out _));
        Assert.False(VampireTableComponents.TryParseRefresh("vtm_table:boom:777", out _));
        Assert.False(VampireTableComponents.TryParseRefresh("vtm_table:refresh:notanumber", out _));
    }
}