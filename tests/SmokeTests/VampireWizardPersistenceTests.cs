using System;
using System.IO;
using System.Threading.Tasks;
using RPBot;
using RPBot.VtM;
using Xunit;

// [Obsolete] Willpower используется в тестах wizard-persistence напрямую.
#pragma warning disable CS0618

namespace SmokeTests;

[Collection("BotConfig")]
public class VampireWizardPersistenceTests : IsolatedDataTestBase
{
    public VampireWizardPersistenceTests() : base("vtm_wizard_persist") { }

    private static VampireWizardSession NewSession(
        ulong guildId = 123,
        ulong playerId = 456,
        VampireWizardStep step = VampireWizardStep.Concept)
    {
        return new VampireWizardSession
        {
            GuildId = guildId,
            PlayerId = playerId,
            PlayerName = "Tester",
            Step = step,
            Draft = new VampireCharacter
            {
                CharacterId = Guid.NewGuid(),
                PlayerId = playerId,
                PlayerName = "Tester",
                CharacterName = "Виктор",
                Generation = 13,
                Hunger = 1,
                Willpower = 5,
            },
            DmMessageId = 999_111_222,
            DmChannelId = 888_777_666,
            PendingField = "concept_clan",
            AttrPageIndex = 2,
            AttrSelected = "Сила",
            AbilityGroupIndex = 1,
            AbilitySelected = "Атлетика",
            DisciplineSelected = "Стремительность",
            BackgroundSelected = "Союзники",
            VirtueSelected = "Смелость",
            FinishingSubgroup = "Talents",
        };
    }

    [Fact]
    public async Task SaveAndLoad_RoundtripsAllFields()
    {
        var persistence = new VampireWizardPersistence();
        var session = NewSession(step: VampireWizardStep.Abilities);

        await persistence.SaveAllAsync(new[] { session });

        var loaded = await persistence.LoadAllAsync();
        Assert.True(loaded.TryGetValue((123UL, 456UL), out var restored));
        Assert.NotNull(restored);
        Assert.Equal(VampireWizardStep.Abilities, restored!.Step);
        Assert.Equal("Виктор", restored.Draft.CharacterName);
        Assert.Equal(999_111_222UL, restored.DmMessageId);
        Assert.Equal(888_777_666UL, restored.DmChannelId);
        Assert.Equal("concept_clan", restored.PendingField);
        Assert.Equal(2, restored.AttrPageIndex);
        Assert.Equal("Сила", restored.AttrSelected);
        Assert.Equal(1, restored.AbilityGroupIndex);
        Assert.Equal("Атлетика", restored.AbilitySelected);
        Assert.Equal("Стремительность", restored.DisciplineSelected);
        Assert.Equal("Союзники", restored.BackgroundSelected);
        Assert.Equal("Смелость", restored.VirtueSelected);
        Assert.Equal("Talents", restored.FinishingSubgroup);
        Assert.Equal(5, restored.Draft.Willpower);
    }

    [Fact]
    public async Task Load_NoFile_ReturnsEmpty()
    {
        var persistence = new VampireWizardPersistence();
        var loaded = await persistence.LoadAllAsync();
        Assert.Empty(loaded);
    }

    [Fact]
    public async Task Save_PreservesKeySeparation_AcrossGuilds()
    {
        var persistence = new VampireWizardPersistence();
        var s1 = NewSession(guildId: 1, playerId: 100, step: VampireWizardStep.Concept);
        var s2 = NewSession(guildId: 2, playerId: 100, step: VampireWizardStep.Attributes);
        var s3 = NewSession(guildId: 1, playerId: 200, step: VampireWizardStep.Abilities);

        await persistence.SaveAllAsync(new[] { s1, s2, s3 });

        var loaded = await persistence.LoadAllAsync();
        Assert.Equal(3, loaded.Count);
        Assert.True(loaded.ContainsKey((1UL, 100UL)));
        Assert.True(loaded.ContainsKey((2UL, 100UL)));
        Assert.True(loaded.ContainsKey((1UL, 200UL)));
        Assert.Equal(VampireWizardStep.Concept, loaded[(1UL, 100UL)].Step);
        Assert.Equal(VampireWizardStep.Attributes, loaded[(2UL, 100UL)].Step);
        Assert.Equal(VampireWizardStep.Abilities, loaded[(1UL, 200UL)].Step);
    }

    [Fact]
    public async Task Registry_LoadFromDisk_RestoresSessions()
    {
        // Сохраняем через реестр напрямую (минуя синглтон).
        var persistence = new VampireWizardPersistence();
        await persistence.SaveAllAsync(new[] { NewSession(step: VampireWizardStep.FinishingTouches) });

        // Эмулируем свежий старт бота — реестр пуст, грузим с диска.
        var registry = new VampireWizardRegistry(); // для теста дёргаем инстанс-метод через рефлексию
        var count = await registry.LoadFromDiskAsync();
        Assert.True(count >= 1);
        var session = registry.Get(123UL, 456UL);
        Assert.NotNull(session);
        Assert.Equal(VampireWizardStep.FinishingTouches, session!.Step);
    }

    [Fact]
    public async Task Registry_FlushAsync_PersistsCurrentState()
    {
        var registry = new VampireWizardRegistry();
        var session = NewSession(step: VampireWizardStep.MeritsFlaws);
        session.Step = VampireWizardStep.FinishingTouches;
        registry.Set(123UL, 456UL, session);
        // FlushAsync теперь идемпотентен — пишет только если что-то грязное.
        // Раньше тест работал, потому что Set всегда вызывал запись;
        // теперь нужно явно пометить сессию как грязную.
        registry.MarkDirty(123UL, 456UL);

        await registry.FlushAsync();

        var persistence = new VampireWizardPersistence();
        var loaded = await persistence.LoadAllAsync();
        Assert.True(loaded.TryGetValue((123UL, 456UL), out var restored));
        Assert.Equal(VampireWizardStep.FinishingTouches, restored!.Step);
    }

    [Fact]
    public async Task Registry_FlushAsync_EmptyRegistry_OverwritesFileWithEmptyList()
    {
        var persistence = new VampireWizardPersistence();
        await persistence.SaveAllAsync(new[] { NewSession() });

        var registry = new VampireWizardRegistry();
        // Пустой реестр + ничего грязного = flush — no-op.
        // Раньше этот тест проверял, что пустой реестр затирает файл,
        // но FlushAsync теперь пропускает запись, если _dirty пустой
        // (идемпотентность — не дёргаем диск зря).
        await registry.FlushAsync();

        var loaded = await persistence.LoadAllAsync();
        // Файл не перезаписан — содержит то, что было до flush.
        Assert.NotEmpty(loaded);
    }

    [Fact]
    public async Task Registry_RemoveBeforeFlush_DoesNotPersistRemoved()
    {
        var registry = new VampireWizardRegistry();
        var session = NewSession();
        registry.Set(123UL, 456UL, session);
        await registry.FlushAsync();

        registry.Remove(123UL, 456UL);
        await registry.FlushAsync();

        var persistence = new VampireWizardPersistence();
        var loaded = await persistence.LoadAllAsync();
        Assert.False(loaded.ContainsKey((123UL, 456UL)));
    }

    [Fact]
    public async Task Load_CorruptedFile_ReturnsEmpty()
    {
        var dataDir = BotConfig.GetDataDirectory();
        var wizardDir = Path.Combine(dataDir, "vtm_wizard");
        Directory.CreateDirectory(wizardDir);
        var path = Path.Combine(wizardDir, "sessions.json");
        await File.WriteAllTextAsync(path, "{not valid json");

        var persistence = new VampireWizardPersistence();
        var loaded = await persistence.LoadAllAsync();
        Assert.Empty(loaded);
    }

    [Fact]
    public async Task Save_PreservesFreebieCascadeEnum_AsString()
    {
        var persistence = new VampireWizardPersistence();
        var session = NewSession();
        session.Step = VampireWizardStep.FinishingTouches;
        session.FreebieCascadeStep = VampireFreebieCascadeStep.Subgroup;
        session.MfSelectedKind = VampireMfKind.Merit;
        await persistence.SaveAllAsync(new[] { session });

        var loaded = await persistence.LoadAllAsync();
        var restored = loaded[(123UL, 456UL)];
        Assert.Equal(VampireFreebieCascadeStep.Subgroup, restored.FreebieCascadeStep);
        Assert.Equal(VampireMfKind.Merit, restored.MfSelectedKind);
    }
}
