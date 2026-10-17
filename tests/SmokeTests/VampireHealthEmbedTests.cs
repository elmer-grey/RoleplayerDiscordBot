using System;
using System.Linq;
using Discord;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

public class VampireHealthEmbedTests
{
    private static VampireCharacter WithHealth(int size = 7, params Action<HealthState>[] steps)
    {
        var c = new VampireCharacter
        {
            PlayerName = "Андрей",
            CharacterName = "Виктор",
            CharacterId = Guid.NewGuid(),
        };
        c.Health = new HealthState(size);
        foreach (var s in steps) s(c.Health);
        return c;
    }

    private static string AllText(Embed embed) =>
        (embed.Description ?? "") + " " + string.Join("|", embed.Fields.Select(f => (f.Name ?? "") + "=" + (f.Value ?? "")));

    [Fact]
    public void Build_NullHealth_ShowsPlaceholder()
    {
        var c = new VampireCharacter { CharacterId = Guid.NewGuid() };
        var text = AllText(VampireHealthEmbed.Build(c));
        // При Health == null показываем пустую 7-уровневую шкалу
        // (V20 шкала фиксирована), а не «не задана».
        Assert.Contains("Помят", text);
        Assert.Contains("При смерти", text);
        Assert.Contains("Едва жив", text);
    }

    [Fact]
    public void Build_FullHealth_NoIncapacitatedShown()
    {
        var c = WithHealth();
        var text = AllText(VampireHealthEmbed.Build(c));
        // На пустой шкале строка «При смерти» встречается только как имя
        // уровня в таблице, без предупреждающего «⚠ *При смерти*».
        Assert.DoesNotContain("⚠ *При смерти*", text);
    }

    [Fact]
    public void Build_DamagedHealth_ShowsPenalty()
    {
        var c = WithHealth(size: 7, h => h.ApplyAggravated(2));
        var text = AllText(VampireHealthEmbed.Build(c));
        Assert.Contains("Здоровье", text);
        Assert.Contains("Штраф", text);
    }

    [Fact]
    public void Build_Incapacitated_OverridesPenalty()
    {
        // Полная губительная шкала = «при смерти», ещё жив (книга,
        // печатная 303) → «⚠ *При смерти*», не «Окончательная смерть».
        var c = WithHealth(size: 7, h => h.ApplyAggravated(7));
        var text = AllText(VampireHealthEmbed.Build(c));
        Assert.Contains("⚠ *При смерти*", text);
        Assert.DoesNotContain("☠ *Окончательная смерть*", text);
    }

    [Fact]
    public void Build_Dead_ShowsFinalDeathInsteadOfIncapacitated()
    {
        // Полная шкала + губительное = Окончательная смерть (печатная 304).
        var c = WithHealth(size: 7, h => h.ApplyAggravated(8));
        var text = AllText(VampireHealthEmbed.Build(c));
        Assert.Contains("☠ *Окончательная смерть*", text);
        Assert.DoesNotContain("⚠ *При смерти*", text);
    }

    [Fact]
    public void Build_AlwaysContainsHealthField()
    {
        var c = WithHealth();
        var embed = VampireHealthEmbed.Build(c);
        Assert.Contains(embed.Fields, f => f.Name == "**Здоровье**");
    }

    [Fact]
    public void Components_HasNineButtonsInThreeRows()
    {
        var c = WithHealth();
        var mc = VampireHealthEmbed.Components(c);
        // Ряд 1 — урон (3), ряд 2 — залечивание (3) + поглощение (1),
        // ряд 3 — пробуждение + охота (2).
        var rows = mc.Components.OfType<ActionRowComponent>().ToArray();
        Assert.Equal(3, rows.Length);
        Assert.Equal(3, rows[0].Components.OfType<ButtonComponent>().Count());
        Assert.Equal(4, rows[1].Components.OfType<ButtonComponent>().Count());
        Assert.Equal(2, rows[2].Components.OfType<ButtonComponent>().Count());
    }

    [Fact]
    public void Components_WakeUpAndHunt_ParseToRightActions()
    {
        var c = WithHealth();
        var mc = VampireHealthEmbed.Components(c);
        var ids = mc.Components.OfType<ActionRowComponent>()
            .SelectMany(r => r.Components).OfType<ButtonComponent>()
            .Select(b => b.CustomId).ToArray();
        Assert.Contains(ids, id => id.Contains(":awake:"));
        Assert.Contains(ids, id => id.Contains(":hunt:"));

        Assert.True(VampireHealthComponents.TryParse(ids.First(i => i.Contains(":awake:")), out var awake, out _));
        Assert.Equal(HealthAction.WakeUp, awake);
        Assert.True(VampireHealthComponents.TryParse(ids.First(i => i.Contains(":hunt:")), out var hunt, out _));
        Assert.Equal(HealthAction.HuntFeed, hunt);
    }

    [Fact]
    public void Build_ShowsHungerDotsAndValue()
    {
        var c = WithHealth();
        c.Hunger = 3;
        var text = AllText(VampireHealthEmbed.Build(c));
        Assert.Contains("Голод", text);
        Assert.Contains("(**3**)", text);
        Assert.DoesNotContain("Зверь в ярости", text);
    }

    [Fact]
    public void Build_HungerFive_ShowsBeastFrenzyWarning()
    {
        var c = WithHealth();
        c.Hunger = 5;
        var text = AllText(VampireHealthEmbed.Build(c));
        Assert.Contains("(**5**)", text);
        Assert.Contains("Зверь в ярости", text);
    }

    [Fact]
    public void BuildHungerLine_ClampsOutOfRange()
    {
        var c = WithHealth();
        c.Hunger = 99;
        Assert.Contains("(**5**)", VampireHealthEmbed.BuildHungerLine(c));
    }

    [Fact]
    public void Components_SoakButtonOpensModal()
    {
        var c = WithHealth();
        var mc = VampireHealthEmbed.Components(c);
        var soak = mc.Components.OfType<ActionRowComponent>()
            .SelectMany(r => r.Components).OfType<ButtonComponent>()
            .First(b => b.CustomId.Contains(":soak:"));
        Assert.True(VampireHealthComponents.TryParse(soak.CustomId, out var action, out var charId));
        Assert.Equal(HealthAction.SoakOpen, action);
        Assert.Equal(c.CharacterId, charId);
    }

    [Fact]
    public void Components_RequiresCharacterId()
    {
        var c = WithHealth();
        c.CharacterId = Guid.Empty;
        Assert.Throws<ArgumentException>(() => VampireHealthEmbed.Components(c));
    }

    [Fact]
    public void Components_ParseRoundtrip()
    {
        var c = WithHealth();
        var mc = VampireHealthEmbed.Components(c);
        foreach (var b in mc.Components.OfType<ActionRowComponent>().SelectMany(r => r.Components).OfType<ButtonComponent>())
        {
            Assert.True(VampireHealthComponents.TryParse(b.CustomId!, out _, out var id));
            Assert.Equal(c.CharacterId, id);
        }
    }

    [Fact]
    public void Build_NotExceedDiscordLimit()
    {
        var c = WithHealth(size: 7, h => h.ApplyAggravated(10));
        var embed = VampireHealthEmbed.Build(c);
        Assert.True(embed.Length <= 6000, $"embed слишком длинный: {embed.Length}");
    }

    [Fact]
    public void Build_NullCharacter_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => VampireHealthEmbed.Build(null!));
    }
}
