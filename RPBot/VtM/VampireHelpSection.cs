using System.Collections.Generic;

namespace RPBot.VtM;

/// <summary>
/// Универсальный контейнер одной секции справочника VtM.
/// Используется <see cref="VampireHelpBundle"/> и всеми каталогами
/// (Archetype, Virtues, Attributes, Abilities, Disciplines, Backgrounds,
/// Clans, Merits/Flaws, Willpower/Health).
/// </summary>
/// <remarks>
/// <para>Контракт:</para>
/// <list type="bullet">
/// <item><b>Key</b> — стабильный идентификатор секции (slug, ASCII).
/// Используется в URL-параметрах пагинации.</item>
/// <item><b>Title</b> — заголовок секции для embed'а.</item>
/// <item><b>Topic</b> — короткое описание секции в одну строку
/// (для списка секций под листом).</item>
/// <item><b>Lead</b> — вводный текст (пояснение, что измеряет секция,
/// общие правила уровней).</item>
/// <item><b>Items</b> — список конкретных элементов (атрибутов,
/// дисциплин, добродетелей и т.п.).</item>
/// </list>
/// </remarks>
public sealed class VampireHelpSection
{
    /// <summary>Стабильный идентификатор секции (slug).</summary>
    public string Key { get; }

    /// <summary>Заголовок секции (например, «Атрибуты»).</summary>
    public string Title { get; }

    /// <summary>Краткое описание для списка секций под листом.</summary>
    public string Topic { get; }

    /// <summary>Вводный текст секции (что измеряет, общие правила).</summary>
    public string Lead { get; }

    /// <summary>Список элементов секции (в порядке каталога).</summary>
    public IReadOnlyList<VampireHelpItem> Items { get; }

    public VampireHelpSection(
        string key,
        string title,
        string topic,
        string lead,
        IReadOnlyList<VampireHelpItem> items)
    {
        Key = key ?? "";
        Title = title ?? "";
        Topic = topic ?? "";
        Lead = lead ?? "";
        Items = items ?? new List<VampireHelpItem>();
    }

    /// <summary>Пустая секция-заглушка для разделов, которые ещё не заполнены.</summary>
    public static VampireHelpSection Stub(string key, string title, string topic)
        => new VampireHelpSection(key, title, topic,
            "*Раздел в разработке — текст появится позже.*",
            new List<VampireHelpItem>());
}

/// <summary>
/// Один элемент внутри секции справочника.
/// </summary>
/// <remarks>
/// <para>Контракт:</para>
/// <list type="bullet">
/// <item><b>Key</b> — стабильный идентификатор (slug имени).</item>
/// <item><b>Name</b> — отображаемое имя (русский термин).</item>
/// <item><b>Description</b> — краткое описание (1-3 строки).</item>
/// <item><b>Levels</b> — необязательные описания по уровням 1..5
/// (для атрибутов/способностей/дисциплин).</item>
/// <item><b>Extra</b> — необязательное дополнительное поле
/// (например, «flaw_short» для клана, «restore» для архетипа).</item>
/// </list>
/// </remarks>
public sealed class VampireHelpItem
{
    public string Key { get; }
    public string Name { get; }
    public string Description { get; }
    public IReadOnlyDictionary<int, string>? Levels { get; }
    public string? Extra { get; }

    public VampireHelpItem(
        string key,
        string name,
        string description,
        IReadOnlyDictionary<int, string>? levels = null,
        string? extra = null)
    {
        Key = key ?? "";
        Name = name ?? "";
        Description = description ?? "";
        Levels = levels;
        Extra = extra;
    }
}
