using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace RPBot.VtM;

/// <summary>
/// Состояние одной ячейки шкалы здоровья.
/// </summary>
public enum CellState
{
    /// <summary>Пустая ячейка (S).</summary>
    Empty,

    /// <summary>Нелетальный урон — косая линия (/).</summary>
    NonLethal,

    /// <summary>Летальный урон — крест (X).</summary>
    Lethal,

    /// <summary>Агравированный урон — закрашенная ячейка (A).</summary>
    Aggravated
}

/// <summary>
/// Описание одной строки таблицы здоровья V20 (стр. 302 печатного издания / стр. 92 англ.).
/// <para>Индекс 0 — самый лёгкий уровень («Помят»); индекс 6 — «При смерти».</para>
/// </summary>
public readonly record struct HealthRow(int Index, string Name, int Penalty)
{
    /// <summary>Пустой штраф (для «Помят» и «При смерти»).</summary>
    public string PenaltyText => Penalty switch
    {
        0 => " ",
        _ => Penalty.ToString("+#;-#;0"),
    };
}

/// <summary>
/// 7 уровней здоровья по таблице V20 (стр. 302 рус. печатного издания / 92 англ.).
/// Названия — как в книге: «Едва жив» (−5) и «При смерти» (штрафа нет, персонаж
/// выбывает из строя).
/// </summary>
public static class HealthTable
{
    public const int Size = 7;

    public static readonly IReadOnlyList<HealthRow> Rows = new HealthRow[]
    {
        new HealthRow(0, "Помят",           0),
        new HealthRow(1, "Легко ранен",    -1),
        new HealthRow(2, "Ранен",          -1),
        new HealthRow(3, "Серьёзно ранен", -2),
        new HealthRow(4, "Тяжело ранен",   -2),
        new HealthRow(5, "Едва жив",       -5),
        new HealthRow(6, "При смерти",      0),
    };

    /// <summary>Символ ячейки для индекса <paramref name="rowIndex"/>.</summary>
    /// <remarks>
    /// Визуально:
    /// <list type="bullet">
    ///   <item>пустая — <c>□</c> (контур);</item>
    ///   <item>нелетальный урон — <c>╱</c> (одна косая черта);</item>
    ///   <item>летальный урон — <c>✕</c> (крест);</item>
    ///   <item>агравированный урон — <c>■</c> (полностью закрашенный квадрат).</item>
    /// </list>
    /// Те же символы использует <see cref="HealthState.Render"/> для отладки.
    /// </remarks>
    public static string CellGlyph(HealthState h, int rowIndex)
    {
        if (h == null || rowIndex < 0 || rowIndex >= h.Size) return "□";
        var c = h.Cells[rowIndex];
        return c switch
        {
            CellState.Empty     => "□",
            CellState.NonLethal => "╱",
            CellState.Lethal    => "✕",
            CellState.Aggravated => "■",
            _ => "?",
        };
    }
}

/// <summary>
/// Шкала здоровья VtM-персонажа. Правила — по книге (V20, рус. изд., печатные
/// стр. 302–305): один уровень урона = одна ячейка.
/// </summary>
/// <remarks>
/// <para>Шкала фиксирована: 7 ячеек (V20 стр. 263 / печатная 302). Направление:
/// <b>яч.0 = «Помят» (самый лёгкий) сверху</b>, яч.6 = «При смерти» (самый тяжёлый) снизу.</para>
/// <para>Запись урона (печатная 304–305): «более опасное рисуется в самой верхней
/// клетке с менее опасным повреждением, сдвигая остальные менее опасные повреждения
/// на одну строчку вниз». Лёгкие и тяжёлые «всегда рисуются ниже [губительных]
/// и, соответственно, лечатся первыми».</para>
/// <para>Правила записи (книжное описание эквивалентно вставке со сдвигом):
/// <list type="bullet">
///   <item>лёгкое (/) — в первую ПУСТУЮ ячейку;</item>
///   <item>тяжёлое (Х) — в первую / (все /-ты от неё сдвигаются на строчку вниз
///         до первой пустой) или в первую пустую, если / нет;</item>
///   <item>губительное (Ж) — в первую не-Ж ячейку, всё содержимое от неё сдвигается
///         на строчку вниз (пример книги: Х/ + Ж → ЖХ/: «Х» превращается в «Ж»,
///         «/» в «легко ранен» — в «Х», «в строке ранен рисуется ещё один /»).</item>
/// </list></para>
/// <para>При смерти и торпор (печатные 303, 305):
/// <list type="bullet">
///   <item>«При смерти» = вся шкала занята. Персонаж падает на землю, может только
///         тратить кровь на лечение;</item>
///   <item>«находящийся при смерти получает ещё хотя бы одно лёгкое или тяжёлое
///         повреждение — впадает в Торпор» (шкала не меняется, ставится флаг <see cref="IsTorpor"/>);</item>
///   <item>«если вампир находится при смерти или в торпоре и при этом получает хотя бы
///         одно губительное повреждение, он умирает во второй раз, и в этот раз уже
///         окончательно» (<see cref="IsDead"/>).</item>
/// </list></para>
/// <para>Штраф для броска — по строке нижней ЗАНЯТОЙ ячейки таблицы (печатная 302:
/// «Помят» +0, «Легко ранен» −1, «Ранен» −1, «Серьёзно ранен» −2, «Тяжело ранен» −2,
/// «Едва жив» −5, «При смерти» — без штрафа, персонаж не действует — <see cref="IsIncapacitated"/>).</para>
/// <para>Инвариант после любых операций: <c>[A…A][X…X][/…/][S…S]</c>
/// (губительные сверху, ниже тяжёлые, ниже лёгкие, ниже пустые).</para>
/// </remarks>
public sealed class HealthState
{
    private CellState[] _cells;

    /// <summary>Размер шкалы (количество ячеек).</summary>
    [JsonPropertyName("size")]
    public int Size => _cells.Length;

    /// <summary>Текущие ячейки (только для чтения/диагностики).</summary>
    /// <remarks>
    /// Тип — массив, а не <c>IReadOnlyList&lt;…&gt;</c>: System.Text.Json при десериализации
    /// через <c>[JsonConstructor]</c> требует, чтобы тип параметра ctor (<c>CellState[]?</c>)
    /// совпадал с типом свойства. Иначе <c>InvalidOperationException: Each parameter…
    /// must bind to an object property or field</c> — лечится сменой типа на массив.
    /// Массив по-прежнему реализует <c>IReadOnlyList&lt;CellState&gt;</c>, так что
    /// все существующие вызовы <c>h.Cells[i]</c> продолжают работать.
    /// </remarks>
    [JsonPropertyName("cells")]
    public CellState[] Cells => _cells;

    /// <summary>
    /// Индекс нижней занятой ячейки (0 = «Помят»). Прокси для диагностики;
    /// штраф броска смотреть в <see cref="TablePenalty"/>.
    /// </summary>
    [JsonPropertyName("penalty")]
    public int Penalty { get; private set; }

    /// <summary>
    /// Штраф по таблице V20 (печатная 302): строка нижней ЗАНЯТОЙ ячейки.
    /// null — массив ячеек пустой или null.
    /// </summary>
    /// <remarks>
    /// <para>По книге персонаж находится на уровне здоровья строки нижней занятой
    /// ячейки («Помят» +0, «Легко ранен» −1, «Ранен» −1, «Серьёзно ранен» −2,
    /// «Тяжело ранен» −2, «Едва жив» −5, «При смерти» — не действует).</para>
    /// <para>⚠️ Для «При смерти» штраф численно = 0, но персонаж не способен
    /// действовать — проверяйте <see cref="IsIncapacitated"/>.</para>
    /// </remarks>
    [JsonPropertyName("tablePenalty")]
    public int? TablePenalty { get; private set; }

    /// <summary>
    /// При смерти: вся шкала занята. По V20 (печатная 302–303) персонаж не способен
    /// перемещаться и действовать, может только тратить кровь на лечение.
    /// </summary>
    [JsonPropertyName("isIncapacitated")]
    public bool IsIncapacitated { get; private set; }

    /// <summary>
    /// Торпор: персонаж УЖЕ при смерти получил ещё одно лёгкое или тяжёлое
    /// повреждение (печатные 303, 305). Хранимый флаг: в торпор впадают при
    /// переполнении шкалы лёгким/тяжёлым, сам полный трек торпором не является.
    /// </summary>
    [JsonPropertyName("isTorpor")]
    public bool IsTorpor { get; private set; }

    /// <summary>Вся шкала заполнена губительными отметками (диагностический индикатор).</summary>
    /// <remarks>По книге (печатная 303) полная губительная шкала — тоже состояние
    /// «при смерти», а не смерть: Окончательная смерть наступает при получении
    /// следующего губительного повреждения (<see cref="IsDead"/>).</remarks>
    public bool IsDestroyed =>
        _cells.Length > 0 && _cells.All(c => c == CellState.Aggravated);

    /// <summary>Окончательная смерть: при смерти/в торпоре получено губительное повреждение.</summary>
    [JsonPropertyName("isDead")]
    public bool IsDead { get; private set; }

    /// <summary>Создать пустую шкалу на <paramref name="size"/> ячеек.</summary>
    public HealthState(int size)
    {
        if (size < 1) throw new ArgumentOutOfRangeException(nameof(size), size, "минимум 1 ячейка");
        _cells = Enumerable.Repeat(CellState.Empty, size).ToArray();
        RecomputePenalty();
    }

    /// <summary>Конструктор для десериализации.</summary>
    /// <remarks>
    /// isDead/isTorpor принимаются параметрами, чтобы STJ привязал их из JSON:
    /// раньше IsDead (private set) не восстанавливался из файла и мёртвый персонаж
    /// после перезапуска «оживал».
    /// </remarks>
    [JsonConstructor]
    public HealthState(int size, CellState[]? cells, bool isDead = false, bool isTorpor = false)
    {
        if (size < 1) throw new ArgumentOutOfRangeException(nameof(size), size, "минимум 1 ячейка");
        _cells = cells != null && cells.Length == size
            ? (CellState[])cells.Clone()
            : Enumerable.Repeat(CellState.Empty, size).ToArray();
        NormalizeInvariant();
        IsDead = isDead && _cells.All(c => c != CellState.Empty);
        IsTorpor = isTorpor;
        RecomputePenalty();
    }

    // ─── Публичные API ───────────────────────────────────────────────────

    /// <summary>Применить <paramref name="amount"/> единиц нелетального урона.</summary>
    public void ApplyNonLethal(int amount)
    {
        if (amount <= 0 || IsDead) return;
        for (int i = 0; i < amount; i++) StepNonLethal();
    }

    /// <summary>Применить <paramref name="amount"/> единиц летального урона.</summary>
    public void ApplyLethal(int amount)
    {
        if (amount <= 0 || IsDead) return;
        for (int i = 0; i < amount; i++) StepLethal();
    }

    /// <summary>
    /// Применить <paramref name="amount"/> единиц агравированного урона.
    /// </summary>
    public void ApplyAggravated(int amount)
    {
        if (amount <= 0 || IsDead) return;
        for (int i = 0; i < amount; i++) StepAggravated();
    }

    /// <summary>Вылечить <paramref name="amount"/> ячеек снизу вверх (сначала /, потом X).</summary>
    public void Heal(int amount)
    {
        if (amount <= 0 || IsDead) return;
        for (int i = 0; i < amount; i++) StepHeal();
    }

    /// <summary>Впасть в торпор (флаг; сама шкала не меняется — печатные 303, 305).</summary>
    public void EnterTorpor()
    {
        IsTorpor = true;
        RecomputePenalty();
    }

    /// <summary>
    /// Залечить один уровень нелетального («/») — правую «/», низ «лёгкого»
    /// блока. По инварианту правее неё только пустые ячейки, поэтому сдвига нет.
    /// false: отметок нет, персонаж мёртв или в торпоре.
    /// </summary>
    public bool HealNonLethalCell()
    {
        if (IsDead || IsTorpor) return false;
        return RemoveRightmost(CellState.NonLethal);
    }

    /// <summary>
    /// Залечить один уровень летального («✕») — правую «✕». Зеркало книжной
    /// записи со сдвигом (печатная 304): ячейки правее (блок «/») поднимаются
    /// на одну строчку вверх. false: отметок нет, персонаж мёртв или в торпоре.
    /// </summary>
    public bool HealLethalCell()
    {
        if (IsDead || IsTorpor) return false;
        return RemoveRightmost(CellState.Lethal);
    }

    /// <summary>
    /// Залечить один уровень агравированного («■») — правую «■» (нижнюю из
    /// губительных). Зеркало книжной вставки со сдвигом (печатная 305): «✕» и
    /// «/» правее поднимаются на одну строчку вверх.
    /// false: отметок нет, персонаж мёртв или в торпоре.
    /// </summary>
    public bool HealAggravatedCell()
    {
        if (IsDead || IsTorpor) return false;
        return RemoveRightmost(CellState.Aggravated);
    }

    /// <summary>Сбросить шкалу (например, при пересоздании персонажа).</summary>
    public void Reset()
    {
        for (int i = 0; i < _cells.Length; i++) _cells[i] = CellState.Empty;
        IsDead = false;
        IsTorpor = false;
        RecomputePenalty();
    }

    /// <summary>Краткое текстовое представление (S, /, X, A) для отладки.</summary>
    public string Render() => string.Concat(_cells.Select(c => c switch
    {
        CellState.Empty => "S",
        CellState.NonLethal => "/",
        CellState.Lethal => "X",
        CellState.Aggravated => "A",
        _ => "?"
    }));

    // ─── Внутренняя логика ──────────────────────────────────────────────

    private void StepNonLethal()
    {
        // Лёгкое рисуется в первой пустой ячейке (печатная 304: «более опасное
        // рисуется в самой верхней клетке с менее опасным повреждением»; для
        // лёгкого «менее опасное» — только пустая).
        int idx = IndexOfFirst(CellState.Empty);
        if (idx < 0)
        {
            // При смерти + ещё лёгкое → торпор (печатные 303, 305).
            IsTorpor = true;
            RecomputePenalty();
            return;
        }
        _cells[idx] = CellState.NonLethal;
        RecomputePenalty();
    }

    /// <summary>
    /// Тяжёлое рисуется в первой ячейке «менее опасной», чем Х: первая / или
    /// первая пустая (по инварианту / всегда выше пустых). Если там «/», все
    /// лёгкие от неё сдвигаются на строчку вниз до первой пустой (печатная 304),
    /// Х занимает её место.
    /// </summary>
    private void StepLethal()
    {
        int idxEmpty = IndexOfFirst(CellState.Empty);
        if (idxEmpty < 0)
        {
            // При смерти + ещё тяжёлое → торпор (печатные 303, 305).
            IsTorpor = true;
            RecomputePenalty();
            return;
        }
        int idxSlash = IndexOfFirst(CellState.NonLethal);
        if (idxSlash >= 0)
        {
            ShiftOccupiedDownFrom(idxSlash);
            _cells[idxSlash] = CellState.Lethal;
        }
        else
        {
            _cells[idxEmpty] = CellState.Lethal;
        }
        RecomputePenalty();
    }

    /// <summary>
    /// Губительное рисуется в первой не-Ж ячейке (Х, / или пустая), всё содержимое
    /// от неё сдвигается на строчку вниз (печатная 305: «Х» превращается в «Ж»,
    /// имеющиеся повреждения спускаются ниже: Х/ + Ж → ЖХ/). Полная шкала
    /// («при смерти» или торпор) + губительное → Окончательная смерть
    /// (печатная 304).
    /// </summary>
    private void StepAggravated()
    {
        int idxEmpty = IndexOfFirst(CellState.Empty);
        if (idxEmpty < 0)
        {
            // При смерти (все ячейки заняты, в т.ч. полностью губительная
            // шкала — «при смерти» по печатной 303) + губительное =
            // Окончательная смерть (печатная 304).
            IsDead = true;
            RecomputePenalty();
            return;
        }
        int targetIdx = -1;
        for (int i = 0; i < _cells.Length; i++)
        {
            if (_cells[i] != CellState.Aggravated) { targetIdx = i; break; }
        }
        if (targetIdx < 0) return; // недостижимо: вся шкала А ⇒ нет пустых
        ShiftOccupiedDownFrom(targetIdx);
        _cells[targetIdx] = CellState.Aggravated;
        RecomputePenalty();
    }

    /// <summary>
    /// Сдвинуть занятые ячейки на одну строчку вниз, начиная с
    /// <paramref name="fromIdx"/>, по снимку (справа налево затёрся бы порядок) —
    /// до первой пустой. Если занятая цепочка упирается в конец шкалы,
    /// последний уровень «выпадает» за край (в книжном сценарии это невозможно:
    /// на полной шкале Apply-ступени уходят в торпор/смерть до сдвига).
    /// </summary>
    private void ShiftOccupiedDownFrom(int fromIdx)
    {
        var snapshot = (CellState[])_cells.Clone();
        for (int i = fromIdx; i < _cells.Length; i++)
        {
            if (snapshot[i] == CellState.Empty) break;
            if (i + 1 < _cells.Length) _cells[i + 1] = snapshot[i];
        }
    }

    private void StepHeal()
    {
        // Снизу вверх: сначала все / → S, потом все X → S.
        // (Книга, печатная 305: «лёгкие и тяжёлые… лечатся первыми».)
        for (int i = _cells.Length - 1; i >= 0; i--)
        {
            if (_cells[i] == CellState.NonLethal)
            {
                _cells[i] = CellState.Empty;
                RecomputePenalty();
                return;
            }
        }
        for (int i = _cells.Length - 1; i >= 0; i--)
        {
            if (_cells[i] == CellState.Lethal)
            {
                _cells[i] = CellState.Empty;
                RecomputePenalty();
                return;
            }
        }
        // A и S не лечатся.
    }

    private int IndexOfFirst(CellState state)
    {
        for (int i = 0; i < _cells.Length; i++)
            if (_cells[i] == state) return i;
        return -1;
    }

    /// <summary>
    /// Снять правую ячейку заданного типа: ячейки правее смещаются на одну
    /// строчку вверх (зеркало книжной вставки со сдвигом), хвост шкалы пустеет.
    /// Возвращает false, если ячеек такого типа нет.
    /// </summary>
    private bool RemoveRightmost(CellState type)
    {
        int idx = -1;
        for (int i = _cells.Length - 1; i >= 0; i--)
        {
            if (_cells[i] == type) { idx = i; break; }
        }
        if (idx < 0) return false;
        if (idx < _cells.Length - 1)
            Array.Copy(_cells, idx + 1, _cells, idx, _cells.Length - idx - 1);
        _cells[_cells.Length - 1] = CellState.Empty;
        RecomputePenalty();
        return true;
    }

    /// <summary>
    /// Пересчёт штрафов по книжному правилу (печатная 302): уровень здоровья
    /// персонажа = строка нижней ЗАНЯТОЙ ячейки шкалы (учитываются все типы
    /// отметок, включая лёгкие).
    /// </summary>
    private void RecomputePenalty()
    {
        // Индекс нижней занятой ячейки.
        int last = -1;
        for (int i = 0; i < _cells.Length; i++)
        {
            if (_cells[i] != CellState.Empty) last = i;
        }
        Penalty = Math.Max(0, last);
        IsIncapacitated = last == _cells.Length - 1 && last >= 0;

        TablePenalty = last < 0 ? 0 : PenaltyByIndex(last);
    }

    /// <summary>
    /// Штраф по таблице V20 (печатная 302 / стр. 92 англ.) на основе индекса ячейки.
    /// </summary>
    public static int PenaltyByIndex(int idx) => idx switch
    {
        0 => 0,
        1 => -1,
        2 => -1,
        3 => -2,
        4 => -2,
        5 => -5,
        _ => 0, // 6+ — «При смерти»: не действует, но штрафа на броски нет
    };

    /// <summary>
    /// Статический расчёт штрафа по массиву ячеек (для тестов и обратной совместимости).
    /// Штраф = строка нижней занятой ячейки; null — для пустого массива.
    /// </summary>
    public static int? ComputeTablePenalty(CellState[] cells)
    {
        if (cells is null || cells.Length == 0) return null;
        int last = -1;
        for (int i = 0; i < cells.Length; i++)
        {
            if (cells[i] != CellState.Empty) last = i;
        }
        return last < 0 ? 0 : PenaltyByIndex(last);
    }

    /// <summary>
    /// Привести состояние к инварианту [A…A][X…X][/…/][S…S].
    /// Используется при десериализации из старого/повреждённого файла.
    /// </summary>
    private void NormalizeInvariant()
    {
        int aCount = _cells.Count(c => c == CellState.Aggravated);
        int xCount = _cells.Count(c => c == CellState.Lethal);
        int slashCount = _cells.Count(c => c == CellState.NonLethal);
        int sCount = _cells.Count(c => c == CellState.Empty);
        int total = aCount + xCount + slashCount + sCount;
        if (total != _cells.Length)
        {
            // Что-то неизвестное — сбрасываем в S.
            _cells = Enumerable.Repeat(CellState.Empty, _cells.Length).ToArray();
            return;
        }
        var rebuilt = new CellState[_cells.Length];
        int pos = 0;
        for (int i = 0; i < aCount; i++) rebuilt[pos++] = CellState.Aggravated;
        for (int i = 0; i < xCount; i++) rebuilt[pos++] = CellState.Lethal;
        for (int i = 0; i < slashCount; i++) rebuilt[pos++] = CellState.NonLethal;
        for (int i = 0; i < sCount; i++) rebuilt[pos++] = CellState.Empty;
        _cells = rebuilt;
    }
}
