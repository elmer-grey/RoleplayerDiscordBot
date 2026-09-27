using System.Linq;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Bug #17: в каталоге дистанционного оружия параметры Range/MaxRange
/// были перепутаны — оптимальная дистанция была больше предельной
/// (винтовка .30-06 — 200/40). После правки и инварианта в CreateRanged
/// все записи должны удовлетворять MaxRange ≥ Range.
/// </summary>
public class VampireWeaponRangeInvariantTests
{
    [Fact]
    public void AllRangedWeapons_HaveMaxRange_AtLeastOptimal()
    {
        var violations = VampireManeuverCatalog.RangedWeapons
            .Where(w => w.MaxRange < w.Range)
            .Select(w => $"{w.Name}: range={w.Range}, max={w.MaxRange}")
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void RangedWeapons_ContainRifle()
    {
        var rifle = VampireManeuverCatalog.FindWeapon("винтовка");
        Assert.NotNull(rifle);
        Assert.True(rifle!.MaxRange >= rifle.Range,
            $"Винтовка: range={rifle.Range}, max={rifle.MaxRange} — должно быть max ≥ range.");
        // Конкретно по V20 стр. 311 винтовка .30-06 — 200/400.
                Assert.Equal(200, rifle.Range);
                Assert.Equal(400, rifle.MaxRange);
                // Скор-ть 3, магазин 13+1 — тоже по таблице стр. 311.
                Assert.Equal(3, rifle.RateOfFire);
                Assert.Equal(13, rifle.Magazine);
            }

            [Fact]
            public void RangedWeapons_ContainAssaultRifle()
            {
                var ar = VampireManeuverCatalog.FindWeapon("автомат");
                Assert.NotNull(ar);
                Assert.True(ar!.MaxRange >= ar.Range,
                    $"Автомат: range={ar.Range}, max={ar.MaxRange} — должно быть max ≥ range.");
                // Конкретно по V20 стр. 311 автомат FN SCAR — 150/300, скор. 5, магазин 30+1.
                Assert.Equal(150, ar.Range);
                Assert.Equal(300, ar.MaxRange);
                Assert.Equal(5, ar.RateOfFire);
                Assert.Equal(30, ar.Magazine);
            }

            [Fact]
            public void CreateRanged_SwapsArguments_WhenMaxLessThanOptimal()
            {
                // Если кто-то снова передаст параметры в обратном порядке —
                // CreateRanged автоматически их поменяет местами и залогирует.
                var w = Weapon.CreateRanged(
                    key: "test", name: "Test rifle",
                    damageBase: 8, range: 500, maxRange: 150,
                    rateOfFire: 1, magazine: 3,
                    concealment: "Н", damageType: DamageType.Lethal);

                Assert.Equal(150, w.Range);
                Assert.Equal(500, w.MaxRange);
            }

            [Fact]
            public void CreateRanged_LeavesCorrectOrder_AsIs()
            {
                var w = Weapon.CreateRanged(
                    key: "test2", name: "Test pistol",
                    damageBase: 4, range: 12, maxRange: 35,
                    rateOfFire: 3, magazine: 6,
                    concealment: "ВК", damageType: DamageType.Lethal);

                Assert.Equal(12, w.Range);
                Assert.Equal(35, w.MaxRange);
            }

            [Fact]
            public void AllRangedWeapons_MatchV20Table_WhereAvailable()
            {
                // Полные данные по стр. 311. Можно сравнить базовые показатели.
                var expected = new (string key, int range, int maxRange, int rateOfFire, int magazine)[]
                {
                    ("легкий_револьвер",        12,  24, 3,  6),
                    ("тяжелый_револьвер",       35,  70, 2,  6),
                    ("легкий_саморез_пистолет", 20,  40, 4, 15),
                    ("тяжелый_саморез_пистолет",25,  50, 3, 13),
                    ("винтовка",               200, 400, 3, 13),
                    ("легкий_пп",               20,  40, 3, 17),
                    ("тяжелый_пп",              50, 100, 3, 30),
                    ("автомат",                150, 300, 5, 30),
                    ("дробовик",                20,  40, 1,  5),
                    ("саморез_дробовик",        20,  40, 3,  6),
                    ("арбалет",                 20,  40, 1,  1),
                };

                foreach (var (key, range, maxRange, rof, mag) in expected)
                {
                    var w = VampireManeuverCatalog.FindWeapon(key);
                    Assert.NotNull(w);
                    Assert.Equal(range, w!.Range);
                    Assert.Equal(maxRange, w.MaxRange);
                    Assert.Equal(rof, w.RateOfFire);
                    Assert.Equal(mag, w.Magazine);
                }
            }
                    }
