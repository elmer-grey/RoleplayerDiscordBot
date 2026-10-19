using System;
using System.IO;
using System.Linq;
using System.Reflection;
using RPBot;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты на паттерн инициализации VtM JSON-каталогов: embedded-ресурс +
/// <see cref="CatalogUpdater.UpgradeIfStaleAsync"/>.
/// </summary>
[Collection("BotConfig")]
public class VampireSpecializationCatalogTests : IsolatedDataTestBase
{
    public VampireSpecializationCatalogTests() : base("vtm_spec") { }

    [Fact]
    public void EmbeddedResource_IsRegistered()
    {
        var asm = Assembly.GetExecutingAssembly();
        var rpBotAsm = typeof(VampireSpecializationCatalog).Assembly;
        var names = rpBotAsm.GetManifestResourceNames();
        Assert.Contains("RPBot.Resources.specialization_examples.v20.json", names);
    }

    [Fact]
    public void Json_HasSchemaVersion_Three()
    {
        var asm = typeof(VampireSpecializationCatalog).Assembly;
        using var stream = asm.GetManifestResourceStream("RPBot.Resources.specialization_examples.v20.json");
        Assert.NotNull(stream);
        using var doc = System.Text.Json.JsonDocument.Parse(stream!);
        var root = doc.RootElement;
        Assert.Equal(System.Text.Json.JsonValueKind.Object, root.ValueKind);
        Assert.True(root.TryGetProperty("schema_version", out var v),
            "JSON верхнего уровня должен содержать schema_version.");
        Assert.Equal(3, v.GetInt32());
        Assert.True(root.TryGetProperty("examples", out var examples));
        Assert.Equal(System.Text.Json.JsonValueKind.Array, examples.ValueKind);
        Assert.True(examples.GetArrayLength() >= 6,
            "Должно быть ≥6 категорий (3 группы атрибутов + 3 группы способностей).");
    }

    [Fact]
    public void EnsureSeeded_WritesFile_OnFirstRun()
    {
        var result = VampireSpecializationCatalog.EnsureSeeded();
        Assert.True(result, "EnsureSeeded должен вернуть true.");
        Assert.True(File.Exists(VampireSpecializationCatalog.FilePath),
            $"После EnsureSeeded должен существовать файл {VampireSpecializationCatalog.FilePath}.");
    }

    [Fact]
    public void UpgradeIfStale_OnFreshDisk_Seeds()
    {
        // Удалим файл если остался от прошлого запуска теста.
        if (File.Exists(VampireSpecializationCatalog.FilePath))
            File.Delete(VampireSpecializationCatalog.FilePath);

        var result = VampireSpecializationCatalog.UpgradeIfStale();
        Assert.Equal(CatalogUpdater.UpgradeResult.Seeded, result);
        Assert.True(File.Exists(VampireSpecializationCatalog.FilePath));
    }

    [Fact]
    public void UpgradeIfStale_OnUpToDateDisk_NoOp()
    {
        // Принудительно посеем текущей embedded-версией.
        VampireSpecializationCatalog.EnsureSeeded();
        var result = VampireSpecializationCatalog.UpgradeIfStale();
        Assert.Equal(CatalogUpdater.UpgradeResult.UpToDate, result);
    }

    [Fact]
    public void Get_Returns_PhysicalExample_ForAttribute()
    {
        var result = VampireSpecializationCatalog.Get("Сила");
        Assert.NotNull(result);
        Assert.NotEmpty(result);
        // Не должно быть fallback'а (для «Сила» есть явная запись).
        Assert.DoesNotContain("Тёмные ритуалы", result);
        Assert.DoesNotContain("клинки", result);
    }

    [Fact]
    public void Get_Returns_KnowledgeExample_ForAbility()
    {
        var result = VampireSpecializationCatalog.Get("Оккультизм");
        Assert.NotNull(result);
        Assert.NotEmpty(result);
    }

    [Fact]
    public void Get_ReturnsDefault_ForUnknownParameter()
    {
        var result = VampireSpecializationCatalog.Get("НесуществующийПараметр");
        // Должен сработать FallbackExamples.
        Assert.NotNull(result);
        Assert.NotEmpty(result);
    }

    [Fact]
    public void Get_ReturnsEmpty_ForNullOrEmpty()
    {
        Assert.NotNull(VampireSpecializationCatalog.Get(null!));
        Assert.NotNull(VampireSpecializationCatalog.Get(""));
    }
}
