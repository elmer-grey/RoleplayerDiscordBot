using System;
using System.Text.Json;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты для <see cref="HealthState"/> по книжной модели V20
/// (рус. печатное издание, стр. 302–305).
/// <para>Размер шкалы = 7. Ячейки: 0..6 сверху вниз. Render(): S = пусто,
/// / = лёгкое, X = тяжёлое, A = губительное.</para>
/// <para>Правила записи (печатные 304–305): более опасное рисуется в самой
/// верхней клетке с менее опасным повреждением, сдвигая остальные на строчку
/// вниз; лёгкие и тяжёлые всегда рисуются ниже губительных и лечатся первыми.
/// Переполнение (печатные 303–305): при смерти + лёгкое/тяжёлое → Торпор;
/// при смерти/в торпоре + губительное → Окончательная смерть.</para>
/// </summary>
public class HealthStateTests
{
    private static HealthState H() => new(7);

    private static HealthState Filled(string render) => new(7, ParseRender(render, 7));

    // ─── Нелетальный (лёгкое) урон ───────────────────────────────────────

    [Fact]
    public void N1_Empty_TracksTopmostCell()
    {
        // SSSSSSS + / → /SSSSSS
        var h = H();
        h.ApplyNonLethal(1);
        Assert.Equal("/SSSSSS", h.Render());
    }

    [Fact]
    public void N2_BelowExistingDamage_BookExample()
    {
        // Книга (печатная 305): «Х» в «Помят», затем лёгкое строчкой ниже:
        // [Х,S,…] + / → [Х,/,S,…]
        var h = Filled("XSSSSSS");
        h.ApplyNonLethal(1);
        Assert.Equal("X/SSSSS", h.Render());
    }

    [Fact]
    public void N3_MixedFillsFirstEmpty()
    {
        // XX///SS + / → XX////S
        var h = Filled("XX///SS");
        h.ApplyNonLethal(1);
        Assert.Equal("XX////S", h.Render());
    }

    [Fact]
    public void N4_FullScale_GoesTorpor_ScaleUnchanged()
    {
        // При смерти (вся шкала занята) + ещё лёгкое → Торпор, шкала не меняется.
        var h = Filled("///////");
        h.ApplyNonLethal(1);
        Assert.Equal("///////", h.Render());
        Assert.True(h.IsTorpor);
        Assert.False(h.IsDead);
        Assert.True(h.IsIncapacitated);
    }

    [Fact]
    public void N5_FullMixedXSlash_GoesTorpor()
    {
        // Полный смешанный трек = «при смерти»; ещё лёгкое → торпор.
        var h = Filled("XXX////");
        h.ApplyNonLethal(1);
        Assert.Equal("XXX////", h.Render());
        Assert.True(h.IsTorpor);
        Assert.False(h.IsDead);
    }

    [Fact]
    public void N6_SlashesTrackDown()
    {
        // /////SS + / → //////S
        var h = Filled("/////SS");
        h.ApplyNonLethal(1);
        Assert.Equal("//////S", h.Render());
    }

    // ─── Летальный (тяжёлое) урон ───────────────────────────────────────

    [Fact]
    public void L1_Empty_OccupiesOneCell_BookExample()
    {
        // Книга (печатная 305): невредимый персонаж получает тяжёлое повреждение:
        // «Х» рисуется в клетке «Помят» — ОДНА ячейка.
        var h = H();
        h.ApplyLethal(1);
        Assert.Equal("XSSSSSS", h.Render());
    }

    [Fact]
    public void L2_DegradesSlashAndShiftsItDown()
    {
        // Книга (печатная 305): имеющийся «/» смещается на строку ниже,
        // «Х» занимает его место: [Х,/,…] + Х → [Х,Х,/,…]
        var h = Filled("X/SSSSS");
        h.ApplyLethal(1);
        Assert.Equal("XX/SSSS", h.Render());
    }

    [Fact]
    public void L3_ShiftsAllSlashesDown()
    {
        // [/​,/,/,S,S,S,S] + Х → [Х,/,/,/​,S,S,S]
        var h = Filled("///SSSS");
        h.ApplyLethal(1);
        Assert.Equal("X///SSS", h.Render());
    }

    [Fact]
    public void L4_FillsFirstEmptyWhenNoSlashes()
    {
        // XXSSSSS + Х → XXXSSSS
        var h = Filled("XXSSSSS");
        h.ApplyLethal(1);
        Assert.Equal("XXXSSSS", h.Render());
    }

    [Fact]
    public void L5_FullScale_PlusLethal_GoesTorpor_NotDead()
    {
        // Книга (печатная 303): при смерти + ещё тяжёлое → Торпор (НЕ смерть).
        var h = Filled("XXXXXXX");
        h.ApplyLethal(1);
        Assert.Equal("XXXXXXX", h.Render());
        Assert.True(h.IsTorpor);
        Assert.False(h.IsDead);
    }

    [Fact]
    public void L6_FullSlashScale_PlusLethal_GoesTorpor()
    {
        var h = Filled("///////");
        h.ApplyLethal(1);
        Assert.Equal("///////", h.Render());
        Assert.True(h.IsTorpor);
        Assert.False(h.IsDead);
    }

    [Fact]
    public void L7_FullXScale_PlusAggravated_IsDead()
    {
        // При смерти/в торпоре + губительное → Окончательная смерть.
        var h = Filled("XXXXXXX");
        h.ApplyAggravated(1);
        Assert.True(h.IsDead);
        Assert.False(h.IsTorpor);
    }

    // ─── Губительный (агравированный) урон ──────────────────────────────

    [Fact]
    public void A1_Empty_TracksTopmostCell()
    {
        var h = H();
        h.ApplyAggravated(1);
        Assert.Equal("ASSSSSS", h.Render());
    }

    [Fact]
    public void A2_BookExample_ThreeMarks_XSlashPlusAggravated()
    {
        // Книга (печатная 305): «Х» превращается в «Ж», «/» в «легко ранен» —
        // в «Х», «в строке ранен рисуется ещё один /» → Х/ + Ж → ЖХ/.
        var h = Filled("X/SSSSS");
        h.ApplyAggravated(1);
        Assert.Equal("AX/SSSS", h.Render());
    }

    [Fact]
    public void A3_BookExample_FourMarks_ThreeXPlusAggravated()
    {
        // Тот же пример книги, продолжение: ХХ/ + Ж → ЖХХ/.
        var h = Filled("XX/SSSS");
        h.ApplyAggravated(1);
        Assert.Equal("AXX/SSS", h.Render());
    }

    [Fact]
    public void A4_ShiftsOccupiedDownUntilFirstEmpty()
    {
        // XXX//SS + Ж → AXXX//S (сдвиг до первой пустой, вытеснения нет).
        var h = Filled("XXX//SS");
        h.ApplyAggravated(1);
        Assert.Equal("AXXX//S", h.Render());
    }

    [Fact]
    public void A5_FullScale_PlusAggravated_IsDead()
    {
        // Полный смешанный трек = «при смерти»; губительное → Окончательная смерть.
        var h = Filled("XXX////");
        h.ApplyAggravated(1);
        Assert.True(h.IsDead);
        Assert.False(h.IsTorpor);
    }

    [Fact]
    public void A6_FullSlashScale_PlusAggravated_IsDead()
    {
        var h = Filled("///////");
        h.ApplyAggravated(1);
        Assert.True(h.IsDead);
    }

    [Fact]
    public void A7_FullAggravatedScale_IsAlive_NotDead()
    {
        // Книга (печатная 303): полная губительная шкала = «при смерти»,
        // а НЕ смерть. Три губительных на пустой шкале занимают яч.0–2
        // (сдвигать нечего); шкала ещё НЕ полная.
        var h = H();
        h.ApplyAggravated(3);
        Assert.Equal("AAASSSS", h.Render());
        Assert.False(h.IsDead);
        Assert.False(h.IsIncapacitated);
    }

    [Fact]
    public void A8_FullAggravatedScale_PlusLethal_GoesTorpor()
    {
        // Полная губительная шкала = «при смерти»; ещё тяжёлое → Торпор.
        var h = Filled("AAAAAAA");
        h.ApplyLethal(1);
        Assert.True(h.IsTorpor);
        Assert.False(h.IsDead);
        Assert.Equal("AAAAAAA", h.Render());
    }

    [Fact]
    public void A9_FullAggravatedScale_PlusAggravated_IsDead()
    {
        var h = Filled("AAAAAAA");
        h.ApplyAggravated(1);
        Assert.True(h.IsDead);
        Assert.Equal("AAAAAAA", h.Render());
    }

    [Fact]
    public void A10_SlashBelowAggravated_Shifts()
    {
        // A///SSS + Ж → AA///SS: цель — первая не-Ж (яч.1), /-ты сдвигаются.
        var h = Filled("A///SSS");
        h.ApplyAggravated(1);
        Assert.Equal("AA///SS", h.Render());
    }

    // ─── Штрафы по таблице (печатная 302) ───────────────────────────────

    [Fact]
    public void P1_Empty_NoPenalty()
    {
        var h = H();
        Assert.Equal(0, h.TablePenalty);
        Assert.Equal(0, h.Penalty);
        Assert.False(h.IsIncapacitated);
    }

    [Fact]
    public void P2_OneSlash_Bruised_Zero()
    {
        // Нижняя занятая яч.0 = «Помят» +0.
        var h = H();
        h.ApplyNonLethal(1);
        Assert.Equal(0, h.TablePenalty);
        Assert.Equal("Помят", HealthTable.Rows[h.Penalty].Name);
    }

    [Fact]
    public void P3_ThreeSlashes_Wounded_MinusOne()
    {
        // Книжно лёгкие тоже поднимают уровень: нижняя занятая яч.2 = «Ранен» −1.
        var h = H();
        h.ApplyNonLethal(3);
        Assert.Equal(-1, h.TablePenalty);
        Assert.Equal("Ранен", HealthTable.Rows[h.Penalty].Name);
    }

    [Fact]
    public void P4_SixOccupied_Crippled_MinusFive()
    {
        var h = H();
        h.ApplyLethal(6);
        Assert.Equal(-5, h.TablePenalty);
        Assert.Equal("Едва жив", HealthTable.Rows[h.Penalty].Name);
        Assert.False(h.IsIncapacitated);
    }

    [Fact]
    public void P5_FullScale_Incapacitated_NoPenalty()
    {
        var h = H();
        h.ApplyLethal(7);
        Assert.True(h.IsIncapacitated);
        Assert.Equal(0, h.TablePenalty);
        Assert.Equal("При смерти", HealthTable.Rows[h.Penalty].Name);
    }

    [Fact]
    public void P6_BookComposite_AXSlash_MinusOne()
    {
        // [А,Х,/,S,…]: нижняя занятая яч.2 = «Ранен» −1.
        var h = Filled("AX/SSSS");
        Assert.Equal(-1, h.TablePenalty);
    }

    [Fact]
    public void P7_Composite_AXXXSlashSlashS_MinusFive()
    {
        // [А,Х,Х,Х,/,/​,S]: нижняя занятая яч.5 = «Едва жив» −5.
        var h = Filled("AXXX//S");
        Assert.Equal(-5, h.TablePenalty);
        Assert.Equal("Едва жив", HealthTable.Rows[h.Penalty].Name);
    }

    [Fact]
    public void P8_Composite_AXXXSlashSlashSlashS_MinusFive()
    {
        // [А,Х,Х,Х,/,/​,/​]: нижняя занятая яч.6 = «При смерти» 0 + не действует.
        var h = Filled("AXXX///");
        Assert.True(h.IsIncapacitated);
        Assert.Equal(0, h.TablePenalty);
    }

    [Fact]
    public void P9_ComputeTablePenalty_Statics()
    {
        Assert.Null(HealthState.ComputeTablePenalty(null));
        Assert.Null(HealthState.ComputeTablePenalty(Array.Empty<CellState>()));
        Assert.Equal(0, HealthState.ComputeTablePenalty(ParseRender("SSSSSSS", 7)));
        Assert.Equal(-2, HealthState.ComputeTablePenalty(ParseRender("XX//SSS", 7)));
        Assert.Equal(-5, HealthState.ComputeTablePenalty(ParseRender("AXXX//S", 7)));
    }

    // ─── Флаги состояний ────────────────────────────────────────────────

    [Fact]
    public void S1_Incapacitated_OnlyWhenScaleFull()
    {
        var h = H();
        h.ApplyLethal(6);
        Assert.False(h.IsIncapacitated);
        h.ApplyLethal(1);
        Assert.True(h.IsIncapacitated);
    }

    [Fact]
    public void S2_TorporIsStoredNotComputed()
    {
        // Флаг торпора хранимый: полный трек сам по себе не торпор.
        var h = Filled("XXXXXXX");
        Assert.True(h.IsIncapacitated);
        Assert.False(h.IsTorpor);
        h.ApplyNonLethal(1);
        Assert.True(h.IsTorpor);
    }

    [Fact]
    public void S3_DestroyedIndicator_Computed()
    {
        // IsDestroyed — диагностический индикатор «вся шкала А»,
        // по книге это «при смерти», НЕ смерть.
        var h = H();
        h.ApplyAggravated(7);
        Assert.True(h.IsDestroyed);
        Assert.False(h.IsDead);
    }

    [Fact]
    public void S4_DeadGuards_AllApppliesNoOp()
    {
        var h = Filled("XXXXXXX");
        h.ApplyAggravated(1);
        Assert.True(h.IsDead);

        h.ApplyNonLethal(1);
        h.ApplyLethal(1);
        h.ApplyAggravated(1);
        h.Heal(3);
        Assert.Equal("XXXXXXX", h.Render());
        Assert.True(h.IsDead);
    }

    // ─── Лечение ────────────────────────────────────────────────────────

    [Fact]
    public void H1_Heal_RestoresBottommostSlashFirst()
    {
        // Книга (печатная 305): лёгкие лечатся первыми, снизу вверх.
        var h = Filled("XX////S");
        h.Heal(1);
        Assert.Equal("XX///SS", h.Render());
    }

    [Fact]
    public void H2_Heal_ThenLethal()
    {
        var h = Filled("XX////S");
        h.Heal(4);
        Assert.Equal("XXSSSSS", h.Render());
        h.Heal(1);
        Assert.Equal("XSSSSSS", h.Render());
    }

    [Fact]
    public void H3_Heal_DoesNotTouchAggravated()
    {
        var h = Filled("AXX//SS");
        h.Heal(4);
        Assert.Equal("ASSSSSS", h.Render());
    }

    [Fact]
    public void H4_Heal_NegativeOrZero_NoOp()
    {
        var h = Filled("X/SSSSS");
        h.Heal(0);
        h.Heal(-2);
        Assert.Equal("X/SSSSS", h.Render());
    }

    [Fact]
    public void H5_Heal_OnEmptyScale_NoOp()
    {
        var h = H();
        h.Heal(5);
        Assert.Equal("SSSSSSS", h.Render());
    }

    // ─── Инвариант, Reset, размеры ──────────────────────────────────────

    [Fact]
    public void I1_Constructor_NormalizesInvariant()
    {
        // При десериализации старых/повреждённых данных порядок перестраивается
        // в [A][X][/][S].
        var h = Filled("X/A/SSS");
        Assert.Equal("AX//SSS", h.Render());
    }

    [Fact]
    public void I2_Reset_ClearsEverything()
    {
        var h = Filled("XXXXXXX");
        h.ApplyNonLethal(1); // торпор
        Assert.True(h.IsTorpor);
        h.Reset();
        Assert.Equal("SSSSSSS", h.Render());
        Assert.False(h.IsTorpor);
        Assert.False(h.IsDead);
        Assert.False(h.IsIncapacitated);
        Assert.Equal(0, h.Penalty);
    }

    [Fact]
    public void I3_ZeroSize_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new HealthState(0));
    }

    // ─── Сериализация ───────────────────────────────────────────────────

    [Fact]
    public void J1_Json_RoundTrip_PreservesDeadAndTorpor()
    {
        // Раньше IsDead не восстанавливался из JSON (pre-existing баг) —
        // теперь ctor принимает isDead/isTorpor параметрами.
        var dead = Filled("XXXXXXX");
        dead.ApplyAggravated(1);
        string json = JsonSerializer.Serialize(dead);
        var restored = JsonSerializer.Deserialize<HealthState>(json);
        Assert.NotNull(restored);
        Assert.True(restored!.IsDead);
        Assert.Equal("XXXXXXX", restored.Render());

        var torpor = Filled("XXXXXXX");
        torpor.ApplyLethal(1); // полный + Х → торпор
        string json2 = JsonSerializer.Serialize(torpor);
        var restored2 = JsonSerializer.Deserialize<HealthState>(json2);
        Assert.NotNull(restored2);
        Assert.True(restored2!.IsTorpor);
        Assert.True(restored2.IsIncapacitated);
    }

    [Fact]
    public void J2_Json_RoundTrip_RecalculatesDerived()
    {
        var h = Filled("AXXX//S");
        string json = JsonSerializer.Serialize(h);
        var restored = JsonSerializer.Deserialize<HealthState>(json);
        Assert.NotNull(restored);
        Assert.Equal("AXXX//S", restored!.Render());
        Assert.Equal(-5, restored.TablePenalty);
        Assert.Equal(5, restored.Penalty);
        Assert.False(restored.IsIncapacitated);
    }

    // ─── Хелперы ────────────────────────────────────────────────────────

    private static CellState[] ParseRender(string render, int size)
    {
        var cells = new CellState[size];
        for (int i = 0; i < size; i++)
        {
            cells[i] = render[i] switch
            {
                'S' => CellState.Empty,
                '/' => CellState.NonLethal,
                'X' => CellState.Lethal,
                'A' => CellState.Aggravated,
                _ => throw new ArgumentException($"Неизвестный символ '{render[i]}'")
            };
        }
        return cells;
    }
}