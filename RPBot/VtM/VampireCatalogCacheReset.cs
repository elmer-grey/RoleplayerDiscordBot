namespace RPBot.VtM;

/// <summary>
/// Координатор сброса статических кешей каталогов-словарей VtM.
///
/// Каждый каталог держит загруженный JSON в <c>private static ... _cache</c>.
/// <see cref="VampireStartService"/> Шаг 2 (<c>UpgradeIfStale</c>) пересеивает
/// файлы НА ДИСКЕ, но кеш в памяти продолжает возвращать прежние данные —
/// /vampire_help до рестарта бота показывал старые тексты словарей.
/// После шага пересева все кеши сбрасываются: при первом же обращении
/// каталог лениво перечитает уже обновлённый файл.
///
/// Методы каталогов исторически называются <c>ResetForTests()</c> (имя дано
/// по первому потребителю — изолированным тестам), но это обычный публичный
/// сброс кеша, безопасный и в рабочем коде.
/// </summary>
public static class VampireCatalogCacheReset
{
    /// <summary>Сбросить кеши всех словарей, пересеиваемых Шагом 2.</summary>
    public static void ResetAll()
    {
        VampireSpecializationCatalog.ResetForTests();
        VampireHelpArchetypeCatalog.ResetForTests();
        VampireHelpAttributesCatalog.ResetForTests();
        VampireHelpBackgroundsCatalog.ResetForTests();
        VampireHelpDisciplinesCatalog.ResetForTests();
        VampireHelpMeritsFlawsCatalogFromJson.ResetForTests();
        VampireHelpVirtuesCatalog.ResetForTests();
        VampireHelpWillpowerHealthCatalog.ResetForTests();
    }
}