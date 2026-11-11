using System.Linq;
using Discord;
using RPBot.SlashModules;
using Xunit;

namespace RPBot.Tests;

/// <summary>
/// Тесты для <see cref="VampireTopLevelSlashModule"/> — top-level команд:
/// <c>/v_create</c>, <c>/v_bind</c>, <c>/v_unbind</c>,
/// <c>/v_send</c>, <c>/v_show</c>, <c>/v_list</c>,
/// <c>/v_diablerie</c>.
/// </summary>
public class VampireTopLevelSlashModuleTests
{
    [Fact]
    public void Module_HasExpectedName()
    {
        var module = new VampireTopLevelSlashModule(new VampireCommands());
        Assert.Equal("vampire-top-level", module.Name);
    }

    [Fact]
    public void CommandNames_ContainAllExpected()
    {
        var module = new VampireTopLevelSlashModule(new VampireCommands());
        Assert.Contains("v_create",    module.CommandNames);
        Assert.Contains("v_bind",      module.CommandNames);
        Assert.Contains("v_unbind",    module.CommandNames);
        Assert.Contains("v_send",      module.CommandNames);
        Assert.Contains("v_show",      module.CommandNames);
        Assert.Contains("v_list",      module.CommandNames);
        Assert.Contains("v_diablerie", module.CommandNames);
    }

    [Fact]
    public void Module_RequiresCommandsInstance()
    {
        Assert.Throws<System.ArgumentNullException>(() => new VampireTopLevelSlashModule(null!));
    }

    [Fact]
    public void Register_ReturnsSevenBuilders()
    {
        var module = new VampireTopLevelSlashModule(new VampireCommands());
        var builders = module.Register();
        Assert.Equal(7, builders.Count);
        var names = builders.Select(b => b.Name).ToHashSet();
        Assert.Contains("v_create",    names);
        Assert.Contains("v_bind",      names);
        Assert.Contains("v_unbind",    names);
        Assert.Contains("v_send",      names);
        Assert.Contains("v_show",      names);
        Assert.Contains("v_list",      names);
        Assert.Contains("v_diablerie", names);
    }

    [Fact]
    public void Register_AllHaveNonEmptyDescriptions()
    {
        var module = new VampireTopLevelSlashModule(new VampireCommands());
        var built = module.Register().Select(b => b.Build()).ToList();
        Assert.All(built, b => Assert.False(string.IsNullOrWhiteSpace(b.Description.GetValueOrDefault())));
    }

    [Fact]
    public void Register_Create_HasNoOptions()
    {
        var module = new VampireTopLevelSlashModule(new VampireCommands());
        var built = module.Register().Single(b => b.Name == "v_create").Build();
        var options = built.Options.GetValueOrDefault() ?? new System.Collections.Generic.List<Discord.ApplicationCommandOptionProperties>();
        Assert.Empty(options);
    }

    [Fact]
    public void Register_Bind_RequiresName_HasOptionalUser()
    {
        var module = new VampireTopLevelSlashModule(new VampireCommands());
        var built = module.Register().Single(b => b.Name == "v_bind").Build();
        var options = built.Options.GetValueOrDefault() ?? new System.Collections.Generic.List<Discord.ApplicationCommandOptionProperties>();

        var name = options.Single(o => o.Name == "name");
        Assert.True(name.IsRequired);
        Assert.Equal(ApplicationCommandOptionType.String, name.Type);

        var user = options.Single(o => o.Name == "user");
        Assert.False(user.IsRequired);
        Assert.Equal(ApplicationCommandOptionType.User, user.Type);
    }

    [Fact]
    public void Register_Unbind_RequiresName_NoUser()
    {
        var module = new VampireTopLevelSlashModule(new VampireCommands());
        var built = module.Register().Single(b => b.Name == "v_unbind").Build();
        var options = built.Options.GetValueOrDefault() ?? new System.Collections.Generic.List<Discord.ApplicationCommandOptionProperties>();

        var name = options.Single(o => o.Name == "name");
        Assert.True(name.IsRequired);
        Assert.Equal(ApplicationCommandOptionType.String, name.Type);

        // /v_unbind не имеет опции user — снимает привязку с любого.
        Assert.DoesNotContain(options, o => o.Name == "user");
    }

    [Fact]
    public void Register_Send_RequiresName_HasOptionalUser()
    {
        var module = new VampireTopLevelSlashModule(new VampireCommands());
        var built = module.Register().Single(b => b.Name == "v_send").Build();
        var options = built.Options.GetValueOrDefault() ?? new System.Collections.Generic.List<Discord.ApplicationCommandOptionProperties>();

        var name = options.Single(o => o.Name == "name");
        Assert.True(name.IsRequired);

        var user = options.Single(o => o.Name == "user");
        Assert.False(user.IsRequired);
        Assert.Equal(ApplicationCommandOptionType.User, user.Type);

        // /v_send не должен содержать `where` — это семантика /v_show.
        Assert.DoesNotContain(options, o => o.Name == "where");
    }

    [Fact]
    public void Register_Show_RequiresName_NoUserNoWhere()
    {
        var module = new VampireTopLevelSlashModule(new VampireCommands());
        var built = module.Register().Single(b => b.Name == "v_show").Build();
        var options = built.Options.GetValueOrDefault() ?? new System.Collections.Generic.List<Discord.ApplicationCommandOptionProperties>();

        var name = options.Single(o => o.Name == "name");
        Assert.True(name.IsRequired);
        Assert.Equal(ApplicationCommandOptionType.String, name.Type);

        Assert.DoesNotContain(options, o => o.Name == "user");
        Assert.DoesNotContain(options, o => o.Name == "where");
    }

    [Fact]
    public void Register_Diablerie_RequiresAttackerAndVictim()
    {
        // Вариант мастер-инструмента (решение владельца 2026-11-11): опции —
        // только имена персонажей (String + autocomplete); поколение и
        // Человечность берутся из листов, опции «success» нет — при провале
        // команду не вызывают.
        var module = new VampireTopLevelSlashModule(new VampireCommands());
        var built = module.Register().Single(b => b.Name == "v_diablerie").Build();
        var options = built.Options.GetValueOrDefault() ?? new System.Collections.Generic.List<Discord.ApplicationCommandOptionProperties>();

        var attacker = options.Single(o => o.Name == "атакующий");
        Assert.True(attacker.IsRequired);
        Assert.Equal(ApplicationCommandOptionType.String, attacker.Type);

        var victim = options.Single(o => o.Name == "жертва");
        Assert.True(victim.IsRequired);
        Assert.Equal(ApplicationCommandOptionType.String, victim.Type);

        Assert.All(options, o =>
        {
            if (o.Name != "атакующий" && o.Name != "жертва")
                throw new Xunit.Sdk.XunitException($"Неожиданная опция v_diablerie: {o.Name}");
        });
    }

    [Fact]
    public void Register_BindUnbindAndSend_DoNotRequireStPermissions()
    {
        // Пункт 11: VtM-команды больше НЕ ограничены админскими правами Discord
        // на уровне пре-регистрации. Рассказчик определяется ролью из ServerConfig
        // рантайм (см. VampireCommandHelpers), а не стандартными дискорд-правами.
        var module = new VampireTopLevelSlashModule(new VampireCommands());
        var built = module.Register().ToDictionary(b => b.Name, b => b.Build());

        var bindPerms   = built["v_bind"].DefaultMemberPermissions.GetValueOrDefault();
        var unbindPerms = built["v_unbind"].DefaultMemberPermissions.GetValueOrDefault();
        var sendPerms   = built["v_send"].DefaultMemberPermissions.GetValueOrDefault();
        var createPerms = built["v_create"].DefaultMemberPermissions.GetValueOrDefault();
        var showPerms   = built["v_show"].DefaultMemberPermissions.GetValueOrDefault();

        Assert.Equal(default(GuildPermission), bindPerms);
        Assert.Equal(default(GuildPermission), unbindPerms);
        Assert.Equal(default(GuildPermission), sendPerms);
        Assert.Equal(default(GuildPermission), createPerms);
        Assert.Equal(default(GuildPermission), showPerms);
    }
}
