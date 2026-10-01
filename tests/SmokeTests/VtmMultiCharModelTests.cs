using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using RPBot;
using RPBot.VtM;

namespace SmokeTests
{
    /// <summary>
    /// H6 — аудит после бага 34 (vtm-draft-not-finalized) и multi-char модели.
    /// Покрывает три сценария, которые легко регрессировать:
    /// <list type="bullet">
    /// <item>парсер customId для кнопок меню <c>vampire_create</c> (<c>CreateChoice</c>);</item>
    /// <item>логика переключения активного персонажа через
    ///       <c>VampireActiveRegistry</c> — модель нескольких персонажей
    ///       на одного игрока, активный перезаписывается при публикации
    ///       или rerender;</item>
    /// <item>финальная сборка embed'а листа через
    ///       <c>VampireSheetEmbed.Build</c> и <c>VampireWillpowerEmbed.Build</c> —
    ///       убеждаемся, что имя + клановые правила не теряются после
    ///       финализации.</item>
    /// </list>
    /// </summary>
    public class VtmMultiCharModelTests
    {
        // ----- helpers -----

        private static string NewTempDir(string prefix)
        {
            var dir = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                prefix + "_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            return dir;
        }

        private static void TryDeleteDir(string dir)
        {
            try { System.IO.Directory.Delete(dir, recursive: true); } catch { /* best effort */ }
        }

        private static VampireCharacter NewCharacter(
            string characterName,
            ulong playerId,
            string clan = "")
        {
            var c = new VampireCharacter
            {
                CharacterId = Guid.NewGuid(),
                CharacterName = characterName,
                PlayerId = playerId,
                PlayerName = $"player-{playerId}",
                Clan = clan,
                AttributesPriority = VampireAttributePriority.PhysicalPrimary.ToString(),
                AbilitiesPriority = VampireAbilityPriority.TalentsPrimary.ToString(),
            };
            VampireAttributesResolver.ApplyClanRules(c);
            VampireAbilitiesResolver.SetPriority(c, VampireAbilityPriority.TalentsPrimary);
            return c;
        }

        // ----- 1. CreateChoice.TryParse -----

        [Fact]
        public void CreateChoice_TryParse_New_ReturnsTrue()
        {
            var ok = VampireCharacterCommands.CreateChoice.TryParse(
                "vtm_create_choice:new", out var action, out var id);

            Assert.True(ok);
            Assert.Equal("new", action);
            Assert.Equal(Guid.Empty, id);
        }

        [Fact]
        public void CreateChoice_TryParse_Continue_ReturnsTrue()
        {
            var ok = VampireCharacterCommands.CreateChoice.TryParse(
                "vtm_create_choice:continue", out var action, out var id);

            Assert.True(ok);
            Assert.Equal("continue", action);
            Assert.Equal(Guid.Empty, id);
        }

        [Fact]
        public void CreateChoice_TryParse_Rerender_ReturnsTrue_WithCharacterId()
        {
            var guid = Guid.NewGuid();
            var customId = "vtm_create_choice:rerender:" + guid.ToString("N");

            var ok = VampireCharacterCommands.CreateChoice.TryParse(customId, out var action, out var id);

            Assert.True(ok);
            Assert.Equal("rerender", action);
            Assert.Equal(guid, id);
        }

        [Fact]
        public void CreateChoice_TryParse_EmptyString_ReturnsFalse()
        {
            var ok = VampireCharacterCommands.CreateChoice.TryParse(
                string.Empty, out var action, out var id);

            Assert.False(ok);
            Assert.Equal(string.Empty, action);
            Assert.Equal(Guid.Empty, id);
        }

        [Fact]
        public void CreateChoice_TryParse_WrongPrefix_ReturnsFalse()
        {
            var ok = VampireCharacterCommands.CreateChoice.TryParse(
                "vtm_other:new", out _, out _);

            Assert.False(ok);
        }

        [Fact]
        public void CreateChoice_TryParse_Rerender_MissingGuid_ReturnsFalse()
        {
            var ok = VampireCharacterCommands.CreateChoice.TryParse(
                "vtm_create_choice:rerender", out _, out _);

            Assert.False(ok);
        }

        [Fact]
        public void CreateChoice_TryParse_Rerender_BadGuid_ReturnsFalse()
        {
            var ok = VampireCharacterCommands.CreateChoice.TryParse(
                "vtm_create_choice:rerender:not-a-guid", out _, out _);

            Assert.False(ok);
        }

        [Fact]
        public void CreateChoice_BuildId_RoundTrip()
        {
            Assert.Equal("vtm_create_choice:new",
                VampireCharacterCommands.CreateChoice.BuildId("new"));
        }

        [Fact]
        public void CreateChoice_BuildRerenderId_RoundTrip()
        {
            var guid = Guid.NewGuid();
            var id = VampireCharacterCommands.CreateChoice.BuildRerenderId(guid);

            Assert.StartsWith("vtm_create_choice:rerender:", id);
            var ok = VampireCharacterCommands.CreateChoice.TryParse(id, out var action, out var parsed);
            Assert.True(ok);
            Assert.Equal("rerender", action);
            Assert.Equal(guid, parsed);
        }

        // ----- 2. VampireActiveRegistry -----

        [Fact]
        public void ActiveRegistry_PublishNew_OverridesPreviousActive()
        {
            // Имитация «publish, потом publish ещё раз». В multi-char
            // модели активным должен остаться только последний.
            const ulong guildId = 9001;
            const ulong playerId = 8001;

            var first = Guid.NewGuid();
            var second = Guid.NewGuid();

            var reg = VampireActiveRegistry.Instance;
            reg.SetActiveCharacterId(guildId, playerId, first);
            Assert.Equal<Guid?>(first, reg.GetActiveCharacterId(guildId, playerId));

            reg.SetActiveCharacterId(guildId, playerId, second);
            Assert.Equal<Guid?>(second, reg.GetActiveCharacterId(guildId, playerId));
            // Старый автоматически «уходит в неактивные» — то есть просто
            // перестаёт быть возвращаемым значением.
            Assert.NotEqual<Guid?>(first, reg.GetActiveCharacterId(guildId, playerId));
        }

        [Fact]
        public void ActiveRegistry_DifferentPlayers_DoNotInterfere()
        {
            const ulong guildId = 9002;

            var aChar = Guid.NewGuid();
            var bChar = Guid.NewGuid();

            var reg = VampireActiveRegistry.Instance;
            reg.SetActiveCharacterId(guildId, playerId: 1001, aChar);
            reg.SetActiveCharacterId(guildId, playerId: 1002, bChar);

            Assert.Equal<Guid?>(aChar, reg.GetActiveCharacterId(guildId, 1001));
            Assert.Equal<Guid?>(bChar, reg.GetActiveCharacterId(guildId, 1002));
        }

        [Fact]
        public void ActiveRegistry_RerenderAnotherCharacter_SwitchesActive()
        {
            // Сценарий: у игрока есть Альфа, активна она. Игрок ререндерит
            // Бета — теперь активна Бета, Альфа автоматически не активна.
            const ulong guildId = 9003;
            const ulong playerId = 2001;

            var alpha = Guid.NewGuid();
            var beta = Guid.NewGuid();

            var reg = VampireActiveRegistry.Instance;
            reg.SetActiveCharacterId(guildId, playerId, alpha);
            Assert.Equal<Guid?>(alpha, reg.GetActiveCharacterId(guildId, playerId));

            reg.SetActiveCharacterId(guildId, playerId, beta);
            Assert.Equal<Guid?>(beta, reg.GetActiveCharacterId(guildId, playerId));
        }
        [Fact]
        public void ActiveRegistry_UnknownPlayer_ReturnsNull()
        {
            const ulong guildId = 9004;
            const ulong playerId = 3001; // никогда не устанавливался

            // Контракт: для не заданного игрока возвращается null
            // (Guid?), не Guid.Empty. Это разные вещи: Guid.Empty может
            // быть валидным CharacterId у мигрированных персонажей.
            Assert.Null(
                VampireActiveRegistry.Instance.GetActiveCharacterId(guildId, playerId));
        }

        [Fact]
        public void ActiveRegistry_ClearByCharacterId_RemovesForAllPlayers()
        {
            const ulong guildId = 9005;

            var charId = Guid.NewGuid();
            var reg = VampireActiveRegistry.Instance;
            reg.SetActiveCharacterId(guildId, playerId: 4001, charId);
            reg.SetActiveCharacterId(guildId, playerId: 4002, charId);

            reg.ClearByCharacterId(guildId, charId);

            // Оба игрока должны потерять активного (вернётся null).
            Assert.Null(reg.GetActiveCharacterId(guildId, 4001));
            Assert.Null(reg.GetActiveCharacterId(guildId, 4002));
        }

        // ----- 3. Финальный embed: имя + клановые правила не теряются -----

        [Fact]
        public void FinalSheetEmbed_ContainsCharacterName_AndClan()
        {
            var c = NewCharacter("Элизия", playerId: 1, clan: "Тремер");
            var embed = VampireSheetEmbed.Build(c);
            Assert.NotNull(embed);
            var text = $"{embed!.Title}\n{embed.Description}";
            foreach (var f in embed.Fields)
                text += "\n" + f.Name + " " + f.Value;
            // Имя и клан должны быть в финальном embed.
            Assert.Contains("Элизия", text);
            Assert.Contains("Тремер", text);
        }

        [Fact]
        public void FinalWillpowerEmbed_UsesComputeWillpower_FromCourageBonus()
        {
            var c = NewCharacter("Финал", playerId: 1, clan: "Вентру");
            // Смелость (Conscience) у Вентру стартует с 1. Положим бонус
            // через WillpowerBonus = 4, итого потолок воли = 5.
            c.WillpowerBonus = 4;
            var embed = VampireWillpowerEmbed.Build(c);
            Assert.NotNull(embed);
            var text = $"{embed!.Title}\n{embed.Description}";
            foreach (var f in embed.Fields)
                text += "\n" + f.Name + " " + f.Value;
            // Потолок = 5 (ComputeWillpower → ClampWillpower).
            Assert.Contains("5", text);
        }

        // ----- 4. L12 — IsRealDraft (bug 34 контракт) -----

        private static VampireWizardSession NewWizardSession(
            VampireWizardStep step,
            string characterName)
        {
            return new VampireWizardSession
            {
                GuildId = 1,
                PlayerId = 42,
                PlayerName = "Tester",
                Step = step,
                Draft = new VampireCharacter
                {
                    CharacterId = Guid.NewGuid(),
                    CharacterName = characterName,
                    PlayerId = 42,
                    PlayerName = "Tester",
                },
            };
        }

        [Fact]
        public void IsRealDraft_NullSession_ReturnsFalse()
        {
            Assert.False(VampireCharacterCommands.IsRealDraft(null));
        }

        [Fact]
        public void IsRealDraft_NullDraft_ReturnsFalse()
        {
            var s = new VampireWizardSession
            {
                GuildId = 1, PlayerId = 42,
                Step = VampireWizardStep.Concept,
                Draft = null,
            };
            Assert.False(VampireCharacterCommands.IsRealDraft(s));
        }

        [Fact]
        public void IsRealDraft_EmptyName_ReturnsFalse()
        {
            // Игрок только начал и сразу закрыл визард — это «призрак»,
            // и IsRealDraft должен вернуть false, чтобы в меню выбора
            // была только «Создать нового» (см. bug 34).
            var s = NewWizardSession(VampireWizardStep.Advantages, "");
            Assert.False(VampireCharacterCommands.IsRealDraft(s));
        }

        [Fact]
        public void IsRealDraft_WhitespaceName_ReturnsFalse()
        {
            var s = NewWizardSession(VampireWizardStep.Advantages, "   ");
            Assert.False(VampireCharacterCommands.IsRealDraft(s));
        }

        [Fact]
        public void IsRealDraft_CompletedStep_ReturnsFalse()
        {
            // Bug 34: после прохождения всех шагов Step оставался != Completed,
            // и сессия восстанавливалась после рестарта, давая лишнюю кнопку
            // «Продолжить создание». Контракт: Completed → не draft.
            var s = NewWizardSession(VampireWizardStep.Completed, "Виктор");
            Assert.False(VampireCharacterCommands.IsRealDraft(s));
        }

        [Fact]
        public void IsRealDraft_ActiveStepWithName_ReturnsTrue()
        {
            var s = NewWizardSession(VampireWizardStep.Advantages, "Виктор");
            Assert.True(VampireCharacterCommands.IsRealDraft(s));
        }

        [Fact]
        public void IsRealDraft_LastFinishingStep_ReturnsTrue()
        {
            // Bug 34 был особенно неприятен на FinishingTouches: игрок
            // прошёл всё, кнопка «Опубликовать» сработала, но Step не
            // стал Completed — при рестарте визард «продолжался» с шага 5.1.
            // Контракт: до тех пор, пока Step != Completed и имя задано —
            // это draft.
            var s = NewWizardSession(VampireWizardStep.FinishingTouches, "Виктор");
            Assert.True(VampireCharacterCommands.IsRealDraft(s));
        }
    }
}
