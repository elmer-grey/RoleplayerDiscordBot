using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Discord;
using RPBot.Util;

namespace RPBot.VtM;

/// <summary>
/// Embed «Стол партии» (блок J ST-инструментария): компактная панель
/// состояния всех привязанных персонажей гильдии — Воля, Голод, здоровье
/// (трек V20 + статусы) и Опыт.
/// </summary>
/// <remarks>
/// <para>Панель публикуется командой /v_table в канале и обновляется
/// кнопкой 🔄 (edit-in-place, <see cref="VampireTableComponents"/>).
/// Кровь отдельно не показывается — по V20 её роль играет Голод
/// (как в листе).</para>
/// <para>Статусы здоровья берутся из <see cref="HealthState"/>: ☠ окончательная
/// смерть / 🛏 торпор / ⚠ при смерти; иначе — строка нижней занятой ячейки
/// с её штрафом («Серьёзно ранен -2»). Шкала без урона пометок не имеет.</para>
/// </remarks>
public static class VampireTableEmbed
{
    /// <summary>Максимум персонажей на одной панели (лимит полей embed — 25).</summary>
    public const int MaxCharacters = 25;

    public const string Title = "Стол партии";

    /// <summary>
    /// Собрать панель партии. Список фильтруется по привязке
    /// (<see cref="VampireCharacter.PlayerId"/> != 0) и сортируется по имени.
    /// </summary>
    public static Embed Build(IReadOnlyList<VampireCharacter>? characters)
    {
        var bound = FilterBound(characters);

        var eb = new EmbedBuilder
        {
            Title = Title,
            Color = VampireSheetEmbed.DefaultColor,
        };

        if (bound.Count == 0)
        {
            eb.WithDescription(
                "Нет привязанных персонажей. Привяжите командой " +
                "`/v_bind <имя> <игрок>`.");
            return eb.Build();
        }

        eb.WithDescription(
            "Воля · Голод · Здоровье · Опыт по каждому персонажу партии. " +
            "Обновление — кнопкой 🔄.");

        foreach (var c in bound.Take(MaxCharacters))
            eb.AddField(BuildField(c));

        var footer = "VtM V20 · панель партии";
        if (bound.Count > MaxCharacters)
            footer += $" · показаны первые {MaxCharacters} из {bound.Count}";
        eb.WithFooter(footer);

        return eb.Build();
    }

    /// <summary>Привязанные персонажи, отсортированные по имени.</summary>
    public static List<VampireCharacter> FilterBound(IReadOnlyList<VampireCharacter>? characters)
        => (characters ?? Array.Empty<VampireCharacter>())
            .Where(c => c != null && c.PlayerId != 0)
            .OrderBy(c => c.CharacterName ?? "", StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Inline-поле одного персонажа панели.</summary>
    public static EmbedFieldBuilder BuildField(VampireCharacter c)
    {
        if (c == null) throw new ArgumentNullException(nameof(c));

        var name = (c.CharacterName ?? "").Trim();
        if (name.Length == 0) name = "Безымянный вампир";
        if (name.Length > 100) name = name.Substring(0, 100);

        return new EmbedFieldBuilder
        {
            Name = name,
            Value = BuildFieldValue(c),
            IsInline = true,
        };
    }

    /// <summary>Содержимое поля персонажа: игрок, воля, голод, здоровье, опыт.</summary>
    public static string BuildFieldValue(VampireCharacter c)
    {
        if (c == null) throw new ArgumentNullException(nameof(c));

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(c.PlayerName))
            sb.Append("👤 ").AppendLine(DiscordMarkdown.EscapeText(c.PlayerName.Trim()));

        // Воля: текущий запас пунктов / постоянная Воля.
        // Знаменатель — вычисляемая Воля (Смелость + WillpowerBonus, кэп 1..10),
        // а не obsolete raw c.Willpower: у всех персонажей в нём легаси-дефолт 5,
        // из-за чего table показывал «6/5» при Воля 6 (баг-репорт 2026-10-28).
        var wpCeiling = VampireFinishingResolver.ComputeWillpower(c);
        var wpCurrent = Math.Clamp(c.WillpowerPoints, 0, wpCeiling);
        sb.Append("⚡ Воля: ").Append(wpCurrent)
          .Append('/').AppendLine(wpCeiling.ToString());

        // Голод (V5): точки + число; при 5 — «Зверь в ярости».
        var hunger = Math.Clamp(c.Hunger, 0, 5);
        sb.Append("🩸 Голод: ").Append(VampireSheetEmbed.DotsString(hunger, 5))
          .Append(" (**").Append(hunger).Append("**)").AppendLine();
        if (hunger >= 5)
            sb.AppendLine("**⚠ Зверь в ярости**");

        // Здоровье: трек V20 (7 ячеек) + статус/штраф.
        sb.AppendLine(BuildHealthLine(c));

        // Опыт: текущий запас / суммарный.
        sb.Append("🎓 Опыт: ").Append(c.ExperienceCurrent)
          .Append('/').Append(c.ExperienceTotal.ToString());

        return sb.ToString();
    }

    /// <summary>
    /// Строка здоровья: трек из символов ячеек + статус
    /// (☠ / 🛏 / ⚠) или строка нижней занятой ячейки с штрафом.
    /// </summary>
    public static string BuildHealthLine(VampireCharacter c)
    {
        var health = c?.Health ?? new HealthState(HealthTable.Size);
        var sb = new StringBuilder("❤️ ").Append(BuildTrack(health));

        if (health.IsDead)
        {
            sb.Append(" — ☠ *Окончательная смерть*");
            return sb.ToString();
        }
        if (health.IsTorpor)
            sb.Append(" — 🛏 *Торпор*");
        if (health.IsIncapacitated)
        {
            sb.Append(health.IsTorpor ? " · ⚠ *При смерти*" : " — ⚠ *При смерти*");
            return sb.ToString();
        }

        var rowOpt = BottomOccupiedRow(health);
        if (rowOpt is { } row && row.Index > 0)
        {
            // «Помят» (+0) не отмечаем; остальные строки — с их штрафом.
            sb.Append(" — ").Append(row.Name).Append(' ')
              .Append(row.Penalty.ToString("+#;-#;0"));
        }
        if (!health.IsDead && c?.InFrenzy == true)
            sb.Append(" · 🔥 *Ярость*");
        return sb.ToString();
    }

    /// <summary>Трек шкалы символами ячеек (□ ╱ ✕ ■).</summary>
    public static string BuildTrack(HealthState health)
    {
        if (health == null) return string.Empty;
        var sb = new StringBuilder();
        var rows = Math.Min(health.Size, HealthTable.Rows.Count);
        for (int i = 0; i < rows; i++)
            sb.Append(HealthTable.CellGlyph(health, i));
        return sb.ToString();
    }

    /// <summary>Нижняя занятая строка шкалы (null — шкала пуста).</summary>
    private static HealthRow? BottomOccupiedRow(HealthState health)
    {
        var rows = Math.Min(health.Size, HealthTable.Rows.Count);
        for (int i = rows - 1; i >= 0; i--)
        {
            if (health.Cells[i] != CellState.Empty)
                return HealthTable.Rows[i];
        }
        return null;
    }
}