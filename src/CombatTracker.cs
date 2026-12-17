using System;
using System.Collections.Generic;

namespace JadeCombatMetrics;

public class FightSnapshot
{
    public string Label { get; set; } = "Atual";
    public long TotalDamage { get; set; }
    public double AverageDps { get; set; }
    public double PeakDps { get; set; }
    public int HitCount { get; set; }
    public int CritCount { get; set; }
    public int MinDamage { get; set; }
    public int MaxDamage { get; set; }
    public double AvgNormalHit { get; set; }
    public double AvgCritHit { get; set; }
    public double HitsPerSecond { get; set; }
    public double CritRatePercent { get; set; }
    public double ElapsedSeconds { get; set; }

    public long DamageTaken { get; set; }
    public double Dtps { get; set; }
    public long HealingReceived { get; set; }
    public double Hps { get; set; }
    public int BlockedCount { get; set; }
    public int MissCount { get; set; }
    public double MissRatePercent { get; set; }
}

public static class CombatTracker
{
    private const double RollingWindowSeconds = 3.0;
    private const int MaxHistory = 10;

    public static bool IsActive { get; set; }

    public static long TotalDamage { get; private set; }
    public static int HitCount { get; private set; }
    public static int CritCount { get; private set; }
    public static long NormalDamageSum { get; private set; }
    public static long CritDamageSum { get; private set; }
    public static int MinDamage { get; private set; }
    public static int MaxDamage { get; private set; }
    public static int LastHitDamage { get; private set; }
    public static double PeakDps { get; private set; }

    public static long DamageTaken { get; private set; }
    public static long HealingReceived { get; private set; }
    public static int BlockedCount { get; private set; }
    public static int MissCount { get; private set; }

    public static FightSnapshot Reference { get; private set; }
    public static bool HasRef => Reference != null;

    public static readonly List<FightSnapshot> History = new();
    private static readonly Queue<(DateTime Time, int Amount)> RollingHits = new();
    private static long _rollingSum;
    private static int _fightCounter;

    private static DateTime? _firstEventUtc;
    private static DateTime? _lastEventUtc;

    public static double ElapsedSeconds =>
        _firstEventUtc.HasValue && _lastEventUtc.HasValue
            ? Math.Max(1.0, (_lastEventUtc.Value - _firstEventUtc.Value).TotalSeconds)
            : 0.0;

    public static double AverageDps =>
        ElapsedSeconds > 0 ? TotalDamage / ElapsedSeconds : 0.0;

    public static double CurrentDps
    {
        get
        {
            PruneRolling(DateTime.UtcNow);
            return _rollingSum / RollingWindowSeconds;
        }
    }

    public static double HitsPerSecond =>
        ElapsedSeconds > 0 ? HitCount / ElapsedSeconds : 0.0;

    public static double CritRatePercent =>
        HitCount > 0 ? (double)CritCount / HitCount * 100.0 : 0.0;

    public static double AvgNormalHit
    {
        get
        {
            int normals = HitCount - CritCount;
            return normals > 0 ? (double)NormalDamageSum / normals : 0.0;
        }
    }

    public static double AvgCritHit =>
        CritCount > 0 ? (double)CritDamageSum / CritCount : 0.0;

    public static double Dtps =>
        ElapsedSeconds > 0 ? DamageTaken / ElapsedSeconds : 0.0;

    public static double Hps =>
        ElapsedSeconds > 0 ? HealingReceived / ElapsedSeconds : 0.0;

    public static double MissRatePercent
    {
        get
        {
            int attempts = HitCount + MissCount;
            return attempts > 0 ? (double)MissCount / attempts * 100.0 : 0.0;
        }
    }

    private static void TouchTime(DateTime now)
    {
        _firstEventUtc ??= now;
        _lastEventUtc = now;
    }

    private static void PruneRolling(DateTime now)
    {
        while (RollingHits.Count > 0 && (now - RollingHits.Peek().Time).TotalSeconds > RollingWindowSeconds)
        {
            _rollingSum -= RollingHits.Dequeue().Amount;
        }
        if (_rollingSum < 0) _rollingSum = 0;
    }

    public static void RecordHit(int amount, bool isCritical)
    {
        if (amount <= 0) return;

        var now = DateTime.UtcNow;
        TouchTime(now);

        TotalDamage += amount;
        HitCount++;
        if (isCritical)
        {
            CritCount++;
            CritDamageSum += amount;
        }
        else
        {
            NormalDamageSum += amount;
        }

        LastHitDamage = amount;
        if (MinDamage == 0 || amount < MinDamage) MinDamage = amount;
        if (amount > MaxDamage) MaxDamage = amount;

        RollingHits.Enqueue((now, amount));
        _rollingSum += amount;
        PruneRolling(now);
        double curDps = _rollingSum / RollingWindowSeconds;
        if (curDps > PeakDps) PeakDps = curDps;
    }

    public static void RecordDamageTaken(int amount)
    {
        if (amount <= 0) return;
        TouchTime(DateTime.UtcNow);
        DamageTaken += amount;
    }

    public static void RecordHeal(int amount)
    {
        if (amount <= 0) return;
        TouchTime(DateTime.UtcNow);
        HealingReceived += amount;
    }

    public static void RecordBlocked()
    {
        TouchTime(DateTime.UtcNow);
        BlockedCount++;
    }

    public static void RecordMiss()
    {
        TouchTime(DateTime.UtcNow);
        MissCount++;
    }

    public static FightSnapshot CaptureSnapshot(string label) => new()
    {
        Label = label,
        TotalDamage = TotalDamage,
        AverageDps = AverageDps,
        PeakDps = PeakDps,
        HitCount = HitCount,
        CritCount = CritCount,
        MinDamage = MinDamage,
        MaxDamage = MaxDamage,
        AvgNormalHit = AvgNormalHit,
        AvgCritHit = AvgCritHit,
        HitsPerSecond = HitsPerSecond,
        CritRatePercent = CritRatePercent,
        ElapsedSeconds = ElapsedSeconds,
        DamageTaken = DamageTaken,
        Dtps = Dtps,
        HealingReceived = HealingReceived,
        Hps = Hps,
        BlockedCount = BlockedCount,
        MissCount = MissCount,
        MissRatePercent = MissRatePercent
    };

    public static void Reset(bool archiveToHistory = true)
    {
        if (archiveToHistory && (TotalDamage > 0 || DamageTaken > 0))
        {
            _fightCounter++;
            History.Insert(0, CaptureSnapshot($"Luta #{_fightCounter}"));
            if (History.Count > MaxHistory)
                History.RemoveAt(History.Count - 1);
        }

        TotalDamage = 0;
        HitCount = 0;
        CritCount = 0;
        NormalDamageSum = 0;
        CritDamageSum = 0;
        MinDamage = 0;
        MaxDamage = 0;
        LastHitDamage = 0;
        PeakDps = 0;
        DamageTaken = 0;
        HealingReceived = 0;
        BlockedCount = 0;
        MissCount = 0;
        RollingHits.Clear();
        _rollingSum = 0;
        _firstEventUtc = null;
        _lastEventUtc = null;
    }

    public static void PinReferenceAndReset(FightSnapshot source = null)
    {
        Reference = source ?? CaptureSnapshot("Referência");
        Reset(archiveToHistory: source == null);
    }

    public static void ClearReference()
    {
        Reference = null;
    }

    public static string BuildClipboardSummary(FightSnapshot snap)
    {
        return $"[JadeCombatMetrics] DPS: {snap.AverageDps:N0} (Pico: {snap.PeakDps:N0}) | Total: {snap.TotalDamage:N0} | Max Hit: {snap.MaxDamage:N0} | Crit: {snap.CritRatePercent:N1}% | Hits/s: {snap.HitsPerSecond:N2} | Tempo: {snap.ElapsedSeconds:N0}s";
    }
}
