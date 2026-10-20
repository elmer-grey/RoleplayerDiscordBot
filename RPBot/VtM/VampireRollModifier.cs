namespace RPBot.VtM;

/// <summary>
/// Один модификатор броска (<c>/vampire_roll</c>), добавленный к пулу или
/// сложности автоматически (механика) или через боевую опцию.
/// </summary>
/// <remarks>
/// Ручной «бонус» из slash-команды остаётся отдельным полем
/// (<see cref="RollContext.BuildResult.BonusDice"/>) и в <see cref="VampireRollModifier"/>
/// не дублируется, чтобы не задваивать один и тот же источник в embed.
/// </remarks>
/// <param name="Source">Откуда взялся модификатор: дисциплина, ДиН, броня, боевой модификатор.</param>
/// <param name="PoolDelta">Изменение пула в d10 (может быть 0).</param>
/// <param name="DifficultyDelta">Изменение сложности (может быть 0).</param>
/// <param name="Auto">true — применён автоматически (книжное правило / броня / манёвр).</param>
/// <param name="Note">Книжное обоснование одной строкой (для embed).</param>
public sealed record VampireRollModifier(
    string Source,
    int PoolDelta,
    int DifficultyDelta,
    bool Auto,
    string Note);