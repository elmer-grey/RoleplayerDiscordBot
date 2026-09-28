using RPBot.VtM;

namespace SmokeTests;

/// <summary>
/// Координатор сброса статических кешей каталогов справки VtM.
/// Все каталоги держат свои данные в <c>private static Document? _cache</c>,
/// который живёт весь процесс xUnit. <see cref="IsolatedDataTestBase"/> меняет
/// переменную окружения <c>RPBOT_DATA_DIR</c> между прогонами — без сброса
/// кеш продолжает возвращать данные из старого каталога (пустой <c>Document</c>
/// после первой неудачной загрузки в новой пустой папке), и тесты падают.
///
/// Каждый каталог экспонирует свой <c>ResetForTests()</c> — здесь они
/// вызываются все скопом.
/// </summary>
internal static class HelpCatalogCacheReset
{
    public static void ResetAll()
    {
        VampireHelpArchetypeCatalog.ResetForTests();
        VampireHelpAttributesCatalog.ResetForTests();
        VampireHelpBackgroundsCatalog.ResetForTests();
        VampireHelpDisciplinesCatalog.ResetForTests();
        VampireHelpVirtuesCatalog.ResetForTests();
        VampireHelpWillpowerHealthCatalog.ResetForTests();
    }
}
