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
/// <para>Файлы ищутся в <c>%LocalAppData%\RPBot\Data\Numbers\d10_regular\N.png</c>
/// и <c>%LocalAppData%\RPBot\Data\Numbers\d10_hunger\N.png</c>.</para>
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

    /// <summary>Имя подпапки для bonus-куба (mutual crit).</summary>
    public const string BonusFolder = "d10_bonus";

    /// <summary>Размер одного куба в склеенном strip'е (px). Discord ограничивает inline-картинку ~300px по ширине, но 5 кубов по 56px = 280, плюс разделитель — влезает.</summary>
    public const int StripDieSize = 56;

    /// <summary>Горизонтальный отступ между кубиками в склейке (px).</summary>
    public const int StripGap = 8;

    /// <summary>Внешний padding всего strip'а (px).</summary>
    public const int StripPadding = 6;

    /// <summary>
    /// Собрать PNG-вложения для броска: сначала все regular-кубики,
    /// затем все hunger-кубики (по согласованию 2026-09-09: regular слева,
    /// hunger справа; если файл не найден — кубик пропускается).
    /// </summary>
    /// <param name="regularDice">Значения regular-кубиков (1..10).</param>
    /// <param name="hungerDice">Значения hunger-кубиков (1..10).</param>
    /// <param name="numbersDir">
    /// Корневая папка с подпапками <see cref="RegularFolder"/>/<see cref="HungerFolder"/>.
    /// Если <c>null</c> — используется <c>LocalAppData\RPBot\Data\Numbers</c>.
    /// </param>
    public static VampireDiceImages Build(
        IReadOnlyList<int> regularDice,
        IReadOnlyList<int> hungerDice,
        string? numbersDir = null)
    {
        var files = new List<FileAttachment>();
        var missing = new List<int>();

        var root = numbersDir
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RPBot", "Data", "Numbers");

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
    /// Склеить все кубы (regular + hunger + опциональный bonus) в один
    /// горизонтальный PNG-strip. Используется в <c>/vampire_start</c>:
    /// в embed прикладываем ОДИН файл — Discord встраивает его inline
    /// справа от текста, и кубы всегда идут «в одну строку».
    /// </summary>
    /// <param name="regularDice">Regular-кубы (1..10).</param>
    /// <param name="hungerDice">Hunger-кубы (1..10).</param>
    /// <param name="bonusDie">Bonus-куб mutual crit. <c>null</c> — не показывать.</param>
    /// <param name="numbersDir">Корень с подпапками d10_regular/d10_hunger/d10_bonus.</param>
    /// <param name="missing">Сюда добавляются значения, для которых PNG не найден.</param>
    /// <returns>PNG-стрип или <c>null</c>, если ни один куб не удалось собрать.</returns>
    public static FileAttachment? BuildStrip(
        IReadOnlyList<int> regularDice,
        IReadOnlyList<int> hungerDice,
        int? bonusDie = null,
        string? numbersDir = null,
        List<int>? missing = null)
    {
        missing ??= new List<int>();
        var root = numbersDir
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RPBot", "Data", "Numbers");

        // Собираем список: (значение, имя подпапки).
        var items = new List<(int Value, string Folder)>();
        CollectItems(regularDice, Path.Combine(root, RegularFolder), items, missing);
        CollectItems(hungerDice, Path.Combine(root, HungerFolder), items, missing);
        if (bonusDie.HasValue)
            CollectItems(new[] { bonusDie.Value }, Path.Combine(root, BonusFolder), items, missing);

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
        return new FileAttachment(ms, "vampire_roll_strip.png");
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
