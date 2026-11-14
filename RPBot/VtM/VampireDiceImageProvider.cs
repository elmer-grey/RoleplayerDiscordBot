using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using Discord;

namespace RPBot.VtM;

/// <summary>
/// Результат подготовки PNG-вложений для броска VtM.
/// </summary>
/// <param name="Files">Найденные PNG-файлы. Если файл не найден — соответствующий кубик пропускается.</param>
/// <param name="MissingValues">Список значений (1..10), для которых PNG не нашёлся (для fallback-текста).</param>
public sealed record VampireDiceImages(IReadOnlyList<FileAttachment> Files, IReadOnlyList<int> MissingValues)
{
    /// <summary>Есть ли хотя бы одна картинка (имеет смысл показывать сообщение).</summary>
    public bool HasAny => Files.Count > 0;
}

/// <summary>
/// Сборщик PNG-картинок d10 для броска VtM.
/// </summary>
/// <remarks>
/// <para>По согласованию 2026-09-09: в embed'е броска VtM-броска картинки
/// «первые 5 обычные и последние 2 голодные» идут отдельным сообщением
/// (Discord ограничивает один embed одной картинкой).</para>
///
/// <para>Файлы ищутся в <c>&lt;DataRoot&gt;/Data/Numbers/d10_regular/N.png</c>
/// и <c>&lt;DataRoot&gt;/Data/Numbers/d10_hunger/N.png</c>, где &lt;DataRoot&gt;
/// резолвится <see cref="BotConfig"/> (RPBOT_DATA_DIR или LocalAppData).</para>
///
/// <para>Если файлов нет — возвращается пустой набор и список «пропущенных
/// значений». Embed остаётся текстовым (без падения).</para>
/// </remarks>
public static class VampireDiceImageProvider
{
    /// <summary>Имя подпапки для regular d10.</summary>
    public const string RegularFolder = "d10_regular";

    /// <summary>Имя подпапки для hunger d10.</summary>
    public const string HungerFolder = "d10_hunger";

    /// <summary>Размер одного куба в склеенном strip'е (px). Discord ограничивает inline-картинку ~300px по ширине, но 5 кубов по 56px = 280, плюс разделитель — влезает.</summary>
    public const int StripDieSize = 56;

    /// <summary>Горизонтальный отступ между кубиками в склейке (px).</summary>
    public const int StripGap = 8;

    /// <summary>Внешний padding всего strip'а (px).</summary>
    public const int StripPadding = 6;

    /// <summary>
    /// Корень с подпапками <see cref="RegularFolder"/>/<see cref="HungerFolder"/>
    /// — общий каталог данных бота (<see cref="BotConfig.GetDataDirectory"/>).
    /// Раньше путь жёстко шился в LocalAppData, из-за чего на VPS
    /// (RPBOT_DATA_DIR=/var/lib/rpbot-test) картинки кубов не находились
    /// и embed уходил без страйпа (фидбек владельца 2026-11-14).
    /// </summary>
    private static string DefaultNumbersRoot() =>
        Path.Combine(BotConfig.GetDataDirectory(), "Numbers");

    /// <summary>
    /// Собрать PNG-вложения для броска: сначала все regular-кубики,
    /// затем все hunger-кубики (по согласованию 2026-09-09: regular слева,
    /// hunger справа; если файл не найден — кубик пропускается).
    /// </summary>
    /// <param name="regularDice">Значения regular-кубиков (1..10).</param>
    /// <param name="hungerDice">Значения hunger-кубиков (1..10).</param>
    /// <param name="numbersDir">
    /// Корневая папка с подпапками <see cref="RegularFolder"/>/<see cref="HungerFolder"/>.
    /// Если <c>null</c> — используется <c>BotConfig.GetDataDirectory()\Numbers</c>.
    /// </param>
    public static VampireDiceImages Build(
        IReadOnlyList<int> regularDice,
        IReadOnlyList<int> hungerDice,
        string? numbersDir = null)
    {
        var files = new List<FileAttachment>();
        var missing = new List<int>();

        var root = numbersDir ?? DefaultNumbersRoot();

        BuildForSet(regularDice, Path.Combine(root, RegularFolder), "reg", files, missing);
        BuildForSet(hungerDice, Path.Combine(root, HungerFolder), "hun", files, missing);

        return new VampireDiceImages(files, missing);
    }

    private static void BuildForSet(
        IReadOnlyList<int> dice,
        string folder,
        string prefix,
        List<FileAttachment> files,
        List<int> missing)
    {
        if (dice == null || dice.Count == 0) return;
        if (!Directory.Exists(folder))
        {
            // Папка целиком отсутствует — все значения считаем пропущенными.
            foreach (var d in dice) if (d >= 1 && d <= 10) missing.Add(d);
            return;
        }

        for (int i = 0; i < dice.Count; i++)
        {
            var value = dice[i];
            if (value < 1 || value > 10)
            {
                // d10 — только 1..10. Остальные значения пропускаем.
                continue;
            }
            var path = Path.Combine(folder, $"{value}.png");
            if (!File.Exists(path))
            {
                missing.Add(value);
                continue;
            }
            var uniqueName = $"{prefix}_{i + 1}_{value}.png";
            files.Add(new FileAttachment(path, uniqueName));
        }
    }

    /// <summary>
    /// Склеить все кубы (regular + hunger) в один
    /// горизонтальный PNG-strip. Используется в <c>/v_start</c>:
    /// в embed прикладываем ОДИН файл — Discord встраивает его inline
    /// справа от текста, и кубы всегда идут «в одну строку».
    /// </summary>
    /// <param name="regularDice">Regular-кубы (1..10).</param>
    /// <param name="hungerDice">Hunger-кубы (1..10).</param>
    /// <param name="numbersDir">Корень с подпапками d10_regular/d10_hunger.</param>
    /// <param name="missing">Сюда добавляются значения, для которых PNG не найден.</param>
    /// <returns>PNG-стрип или <c>null</c>, если ни один куб не удалось собрать.</returns>
    public static FileAttachment? BuildStrip(
        IReadOnlyList<int> regularDice,
        IReadOnlyList<int> hungerDice,
        string? numbersDir = null,
        List<int>? missing = null)
    {
        missing ??= new List<int>();
        var root = numbersDir ?? DefaultNumbersRoot();

        // Собираем список: (значение, имя подпапки).
        var items = new List<(int Value, string Folder)>();
        CollectItems(regularDice, Path.Combine(root, RegularFolder), items, missing);
        CollectItems(hungerDice, Path.Combine(root, HungerFolder), items, missing);

        if (items.Count == 0) return null;

        // Все картинки приводим к одному размеру (квадратные d10).
        const int die = StripDieSize;
        const int gap = StripGap;
        const int pad = StripPadding;
        int width = pad * 2 + items.Count * die + (items.Count - 1) * gap;
        int height = pad * 2 + die;

        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(System.Drawing.Color.Transparent);
            g.CompositingMode = CompositingMode.SourceOver;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            for (int i = 0; i < items.Count; i++)
            {
                var path = Path.Combine(root, items[i].Folder, $"{items[i].Value}.png");
                if (!File.Exists(path)) continue;
                using var src = System.Drawing.Image.FromFile(path);
                int x = pad + i * (die + gap);
                int y = pad;
                g.DrawImage(src, x, y, die, die);
            }
        }

        // Пишем в MemoryStream → вложение.
        var ms = new MemoryStream();
        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        ms.Position = 0;
        return new FileAttachment(ms, "v_roll_strip.png");
    }

    /// <summary>
    /// Склеить несколько бросков в вертикальный PNG: по строке на бросок,
    /// внутри строки — regular-кубы, затем hunger-кубы. Используется
    /// мульти-броском <c>/v_stroll</c>: вместо текстовых значений кубов
    /// («[3·5·6], гол [...]») рисуются картинки (фидбек владельца 2026-11-02).
    /// </summary>
    /// <param name="rows">Строки бросков: (regular, hunger) значения.</param>
    /// <param name="maxRows">Лимит строк (защита от гигантского PNG).</param>
    /// <param name="numbersDir">Корень с подпапками d10_regular/d10_hunger.</param>
    /// <returns>PNG-стрип или <c>null</c>, если ни один куб не удалось собрать.</returns>
    public static FileAttachment? BuildStripRows(
        IReadOnlyList<(IReadOnlyList<int> Regular, IReadOnlyList<int> Hunger)> rows,
        int maxRows = 20,
        string? numbersDir = null)
    {
        if (rows == null || rows.Count == 0) return null;
        var root = numbersDir ?? DefaultNumbersRoot();

        const int die = StripDieSize;
        const int gap = StripGap;
        const int pad = StripPadding;
        var rendered = rows.Take(maxRows).ToList();

        // Ячейки каждой строки (value, подпапка) — regular слева, hunger справа.
        var rowCells = new List<List<(int Value, string Folder)>>(rendered.Count);
        foreach (var row in rendered)
        {
            var cells = new List<(int Value, string Folder)>();
            CollectCells(row.Regular, Path.Combine(root, RegularFolder), cells);
            CollectCells(row.Hunger, Path.Combine(root, HungerFolder), cells);
            rowCells.Add(cells);
        }
        if (rowCells.All(c => c.Count == 0)) return null;

        int maxCols = rowCells.Max(c => c.Count);
        int width = pad * 2 + maxCols * die + Math.Max(0, maxCols - 1) * gap;
        int height = pad * 2 + rendered.Count * die + (rendered.Count - 1) * gap;

        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(System.Drawing.Color.Transparent);
            g.CompositingMode = CompositingMode.SourceOver;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            for (int r = 0; r < rowCells.Count; r++)
            {
                int y = pad + r * (die + gap);
                for (int i = 0; i < rowCells[r].Count; i++)
                {
                    var cell = rowCells[r][i];
                    var path = Path.Combine(root, cell.Folder, $"{cell.Value}.png");
                    if (!File.Exists(path)) continue;
                    using var src = System.Drawing.Image.FromFile(path);
                    g.DrawImage(src, pad + i * (die + gap), y, die, die);
                }
            }
        }

        // Пишем в MemoryStream → вложение.
        var ms = new MemoryStream();
        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        ms.Position = 0;
        return new FileAttachment(ms, "v_roll_strip.png");
    }

    /// <summary>
    /// Тот же сбор значений, что <see cref="CollectItems"/> (regular/hunger),
    /// но без списка пропущенных: строка мульти-броска рисуется только
    /// по найденным файлам.
    /// </summary>
    private static void CollectCells(
        IReadOnlyList<int>? dice, string folder,
        List<(int Value, string Folder)> items)
    {
        if (dice == null || dice.Count == 0) return;
        var name = Path.GetFileName(folder);
        foreach (var value in dice)
        {
            if (value < 1 || value > 10) continue;
            if (!File.Exists(Path.Combine(folder, $"{value}.png"))) continue;
            items.Add((value, name));
        }
    }

    private static void CollectItems(
        IReadOnlyList<int>? dice, string folder,
        List<(int Value, string Folder)> items, List<int> missing)
    {
        if (dice == null || dice.Count == 0) return;
        if (!Directory.Exists(folder))
        {
            foreach (var d in dice) if (d >= 1 && d <= 10) missing.Add(d);
            return;
        }
        var name = Path.GetFileName(folder);
        foreach (var value in dice)
        {
            if (value < 1 || value > 10) continue;
            var path = Path.Combine(folder, $"{value}.png");
            if (!File.Exists(path))
            {
                missing.Add(value);
                continue;
            }
            items.Add((value, name));
        }
    }
}
