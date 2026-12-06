using System.Globalization;
using System.Linq;
using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 年表の行を、表示している言語の文にする（docs/domain/history.md）。年表の欄（<see cref="HistoryView"/>）と、
/// 神話の頼み（<see cref="MythView"/>）で同じ文を使う。
/// </summary>
public static class ChronicleText
{
    public static string LineOf(HistoryEntry entry)
    {
        var culture = CultureInfo.CurrentCulture;
        string Who() => ResidentText.NameOf(entry.Name!, entry.Epithet);
        string Family() => ResidentText.FamilyOf(FamilyName.Of(entry.Name!));
        return entry.Type switch
        {
            HistoryEventType.DogmaFormed when entry.God > GodIds.Player => string.Format(
                culture, Tr("HISTORY_DOGMA_FORMED_OTHER"), entry.Year, TeachingOf(entry.SymbolId, entry.DogmaType, entry.Reading)),
            HistoryEventType.DogmaFormed => string.Format(
                culture, Tr(entry.Oracle is null ? "HISTORY_DOGMA_FORMED" : "HISTORY_DOGMA_FORMED_ORACLE"), entry.Year,
                TeachingOf(entry.SymbolId, entry.DogmaType, entry.Reading), entry.Oracle?.Heading),
            HistoryEventType.DogmaForgotten => string.Format(
                culture, Tr("HISTORY_DOGMA_FORGOTTEN"), entry.Year,
                OwnedBy(entry.God, string.Format(culture, Tr("DOGMA_ENTRY"), Tr($"SYMBOL_{entry.SymbolId}"), Tr($"DOGMA_TYPE_{entry.DogmaType.ToString()!.ToUpperInvariant()}")))),
            HistoryEventType.ScriptDecayed => string.Format(culture, Tr("HISTORY_SCRIPT_DECAYED"), entry.Year),
            HistoryEventType.SteleMisread => string.Format(
                culture, Tr("HISTORY_STELE_MISREAD"), entry.Year, entry.FromYear,
                TeachingOf(entry.SymbolId, entry.DogmaType, entry.Reading),
                string.Format(culture, Tr("DOGMA_ENTRY"), Tr($"SYMBOL_{entry.WrittenSymbolId}"), Tr($"DOGMA_TYPE_{entry.WrittenDogmaType.ToString()!.ToUpperInvariant()}"))),
            HistoryEventType.Exiled => string.Format(
                culture, Tr("HISTORY_EXILED"), entry.Year, entry.Count, TeachingOf(entry.SymbolId, entry.DogmaType, null), entry.Region, entry.ToRegion),
            HistoryEventType.MarkBuilt => string.Format(
                culture, Tr($"HISTORY_MARK_{entry.Reading.ToString()!.ToUpperInvariant()}"), entry.Year, entry.Region, Tr($"SYMBOL_{entry.SymbolId}")),
            HistoryEventType.ResidentBrokeDown => string.Format(
                culture, Tr(entry.Breakdown == BreakdownKind.Rampage ? "HISTORY_RAMPAGE" : "HISTORY_CATATONIA"), entry.Year, Who()),
            HistoryEventType.NotableDied => string.Format(culture, Tr("HISTORY_NOTABLE_DIED"), entry.Year, Who()),
            HistoryEventType.InventionLearned => string.Format(culture, Tr("HISTORY_INVENTION_LEARNED"), entry.Year, entry.Region, Tr($"INVENTION_{entry.InventionId}")),
            HistoryEventType.RelicExcavated => string.Format(culture, Tr("HISTORY_RELIC_EXCAVATED"), entry.Year, entry.Region, Tr($"INVENTION_{entry.InventionId}")),
            HistoryEventType.RelicMisread => string.Format(
                culture, Tr("HISTORY_RELIC_MISREAD"), entry.Year, entry.Region, TeachingOf(entry.SymbolId, entry.DogmaType, null)),
            HistoryEventType.DogmaProclaimed => string.Format(
                culture, Tr("HISTORY_DOGMA_PROCLAIMED"), entry.Year, entry.Region, TeachingOf(entry.SymbolId, entry.DogmaType, null)),
            HistoryEventType.SupplyScarce or HistoryEventType.SupplyNormal or HistoryEventType.SupplyRich => string.Format(
                culture, Tr($"HISTORY_{SupplyKey(entry.Type)}_{entry.SymbolId}"), entry.Year, entry.Region, SupplyCause(entry)),
            HistoryEventType.InventionLost => string.Format(culture, Tr("HISTORY_INVENTION_LOST"), entry.Year, Tr($"INVENTION_{entry.InventionId}")),
            HistoryEventType.WorldDestroyed => string.Format(culture, Tr("HISTORY_WORLD_DESTROYED"), entry.Year),
            HistoryEventType.FamilyBorn => string.Format(culture, Tr("HISTORY_FAMILY_BORN"), entry.Year, Family(), Who()),
            HistoryEventType.FamilyPaired => string.Format(
                culture, Tr("HISTORY_FAMILY_PAIRED"), entry.Year, Who(), ResidentText.NameOf(entry.PartnerName!, null)),
            HistoryEventType.FamilyDied => string.Format(culture, Tr("HISTORY_FAMILY_DIED"), entry.Year, Who()),
            HistoryEventType.FamilyExiled => string.Format(
                culture, Tr("HISTORY_FAMILY_EXILED"), entry.Year, Who(), TeachingOf(entry.SymbolId, entry.DogmaType, null), entry.Region, entry.ToRegion),
            HistoryEventType.FamilyEnded => string.Format(culture, Tr("HISTORY_FAMILY_ENDED"), entry.Year, Family(), Who()),
            HistoryEventType.ChapterEnded when entry.Myth is null => string.Format(
                culture, Tr("HISTORY_CHAPTER"), entry.FromYear, entry.Year, entry.ChaosFrom, entry.ChaosTo),
            HistoryEventType.ChapterEnded => string.Format(
                culture, Tr("HISTORY_CHAPTER_MYTH"), entry.FromYear, entry.Year, entry.Myth.Heading),
            _ => string.Format(culture, Tr("HISTORY_WORLD_RECREATED"), entry.Year),
        };
    }

    private static string SupplyKey(HistoryEventType type) => type switch
    {
        HistoryEventType.SupplyScarce => "SUPPLY_SCARCE",
        HistoryEventType.SupplyRich => "SUPPLY_RICH",
        _ => "SUPPLY_NORMAL",
    };

    // 物の具合が動いたわけ（plan/feat-oracle-ripple.md の決定事項 C）。教えのせいなら教え、無ければ森林量か木の乏しさ
    private static string SupplyCause(HistoryEntry entry)
    {
        if (entry.Type == HistoryEventType.SupplyNormal)
        {
            return "";
        }
        if (entry.DogmaType is not null)
        {
            return string.Format(CultureInfo.CurrentCulture, Tr("HISTORY_SUPPLY_CAUSE"), TeachingOf(entry.SymbolId, entry.DogmaType, entry.Reading));
        }
        return entry.SymbolId == RippleSimulator.Fire ? Tr("HISTORY_SUPPLY_CAUSE_NO_WOOD")
            : Tr(entry.Type == HistoryEventType.SupplyScarce ? "HISTORY_SUPPLY_CAUSE_FOREST_THIN" : "HISTORY_SUPPLY_CAUSE_FOREST_THICK");
    }

    /// <summary>プレイヤーの神のものでない教えには、だれの教えかを添える。</summary>
    public static string OwnedBy(int god, string teaching) => god == GodIds.Player
        ? teaching
        : string.Format(CultureInfo.CurrentCulture, Tr(god == GodIds.None ? "DOGMA_OWNER_PEOPLE" : "DOGMA_OWNER_OTHER"), teaching);

    /// <summary>教えの名前。読みがあれば添える（docs/domain/script-decipher.md の 9。例: 木の破壊（切り開く））。</summary>
    public static string TeachingOf(string? symbolId, DogmaType? type, OracleReading? reading)
    {
        var culture = CultureInfo.CurrentCulture;
        var teaching = string.Format(culture, Tr("DOGMA_ENTRY"), Tr($"SYMBOL_{symbolId}"), Tr($"DOGMA_TYPE_{type.ToString()!.ToUpperInvariant()}"));
        return reading is { } read
            ? string.Format(culture, Tr("DOGMA_ENTRY_READING"), teaching, Tr($"READING_{read.ToString().ToUpperInvariant()}"))
            : teaching;
    }

    public static string Tr(string key) => TranslationServer.Translate(key).ToString();
}
