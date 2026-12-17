using System;
using System.Collections.Generic;
using System.Linq;

namespace JadeCombatMetrics;

public class TargetMetrics
{
    public uint NetId { get; set; }
    public string Name { get; set; } = "Alvo";
    public long TotalDamage { get; set; }
    public int HitCount { get; set; }
    public int CritCount { get; set; }
    public long NormalDamageSum { get; set; }
    public long CritDamageSum { get; set; }
    public int MinDamage { get; set; }
    public int MaxDamage { get; set; }
    public double PeakDps { get; set; }

    private DateTime? _firstHitUtc;
    private DateTime? _lastHitUtc;
    private readonly Queue<(DateTime Time, int Amount)> _rolling = new();
    private long _rollingSum;

    public double ElapsedSeconds =>
        _firstHitUtc.HasValue && _lastHitUtc.HasValue
            ? Math.Max(1.0, (_lastHitUtc.Value - _firstHitUtc.Value).TotalSeconds)
            : 0.0;

    public double AverageDps => ElapsedSeconds > 0 ? TotalDamage / ElapsedSeconds : 0.0;
    public double HitsPerSecond => ElapsedSeconds > 0 ? HitCount / ElapsedSeconds : 0.0;
    public double CritRatePercent => HitCount > 0 ? (double)CritCount / HitCount * 100.0 : 0.0;
    public double AvgNormalHit => (HitCount - CritCount) > 0 ? (double)NormalDamageSum / (HitCount - CritCount) : 0.0;
    public double AvgCritHit => CritCount > 0 ? (double)CritDamageSum / CritCount : 0.0;

    public double GetCurrentDps(DateTime now)
    {
        Prune(now);
        return _rollingSum / 3.0;
    }

    private void Prune(DateTime now)
    {
        while (_rolling.Count > 0 && (now - _rolling.Peek().Time).TotalSeconds > 3.0)
            _rollingSum -= _rolling.Dequeue().Amount;
        if (_rollingSum < 0) _rollingSum = 0;
    }

    public void Record(int amount, bool isCrit, DateTime now)
    {
        _firstHitUtc ??= now;
        _lastHitUtc = now;

        TotalDamage += amount;
        HitCount++;
        if (isCrit) { CritCount++; CritDamageSum += amount; }
        else { NormalDamageSum += amount; }

        if (MinDamage == 0 || amount < MinDamage) MinDamage = amount;
        if (amount > MaxDamage) MaxDamage = amount;

        _rolling.Enqueue((now, amount));
        _rollingSum += amount;
        Prune(now);
        double cur = _rollingSum / 3.0;
        if (cur > PeakDps) PeakDps = cur;
    }

    public void ClearInternal()
    {
        TotalDamage = 0;
        HitCount = 0;
        CritCount = 0;
        NormalDamageSum = 0;
        CritDamageSum = 0;
        MinDamage = 0;
        MaxDamage = 0;
        PeakDps = 0;
        _firstHitUtc = null;
        _lastHitUtc = null;
        _rolling.Clear();
        _rollingSum = 0;
    }

    public TargetSnapshot ToSnapshot() => new()
    {
        NetId = NetId,
        Name = Name,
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
        ElapsedSeconds = ElapsedSeconds
    };
}

public class TargetSnapshot
{
    public uint NetId { get; set; }
    public string Name { get; set; } = "Todos (AoE)";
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
}

public class FightSnapshot
{
    public string Label { get; set; } = "Atual";
    public TargetSnapshot Overall { get; set; } = new();
    public List<TargetSnapshot> Targets { get; set; } = new();

    public long DamageTaken { get; set; }
    public double Dtps { get; set; }
    public long HealingReceived { get; set; }
    public double Hps { get; set; }
    public int BlockedCount { get; set; }
    public int MissCount { get; set; }
    public double MissRatePercent { get; set; }
    public double ElapsedSeconds { get; set; }
}

public static class CombatTracker
{
    private const int MaxHistory = 10;

    public static bool IsActive { get; set; }

    private static readonly TargetMetrics OverallMetrics = new() { Name = "Todos (AoE)" };
    private static readonly Dictionary<uint, TargetMetrics> PerTarget = new();

    public static long DamageTaken { get; private set; }
    public static long HealingReceived { get; private set; }
    public static int BlockedCount { get; private set; }
    public static int MissCount { get; private set; }

    public static FightSnapshot Reference { get; private set; }
    public static bool HasRef => Reference != null;

    public static readonly List<FightSnapshot> History = new();
    private static int _fightCounter;
    private static DateTime? _firstEventUtc;
    private static DateTime? _lastEventUtc;

    public static double ElapsedSeconds =>
        _firstEventUtc.HasValue && _lastEventUtc.HasValue
            ? Math.Max(1.0, (_lastEventUtc.Value - _firstEventUtc.Value).TotalSeconds)
            : 0.0;

    public static double Dtps => ElapsedSeconds > 0 ? DamageTaken / ElapsedSeconds : 0.0;
    public static double Hps => ElapsedSeconds > 0 ? HealingReceived / ElapsedSeconds : 0.0;
    public static double MissRatePercent
    {
        get
        {
            int attempts = OverallMetrics.HitCount + MissCount;
            return attempts > 0 ? (double)MissCount / attempts * 100.0 : 0.0;
        }
    }

    private static void TouchTime(DateTime now)
    {
        _firstEventUtc ??= now;
        _lastEventUtc = now;
    }

    public static double GetLiveCurrentDps(uint? targetNetId = null)
    {
        var now = DateTime.UtcNow;
        if (targetNetId.HasValue && PerTarget.TryGetValue(targetNetId.Value, out var tm))
            return tm.GetCurrentDps(now);
        return OverallMetrics.GetCurrentDps(now);
    }

    public static void RecordTargetHit(uint targetNetId, string targetName, int amount, bool isCritical)
    {
        if (amount <= 0) return;
        var now = DateTime.UtcNow;
        TouchTime(now);

        OverallMetrics.Record(amount, isCritical, now);

        if (!PerTarget.TryGetValue(targetNetId, out var tm))
        {
            tm = new TargetMetrics
            {
                NetId = targetNetId,
                Name = string.IsNullOrWhiteSpace(targetName) ? $"Alvo #{targetNetId}" : targetName
            };
            PerTarget[targetNetId] = tm;
        }
        tm.Record(amount, isCritical, now);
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

    public static FightSnapshot CaptureSnapshot(string label)
    {
        var targets = PerTarget.Values
            .OrderByDescending(t => t.TotalDamage)
            .Select(t => t.ToSnapshot())
            .ToList();

        return new FightSnapshot
        {
            Label = label,
            Overall = OverallMetrics.ToSnapshot(),
            Targets = targets,
            DamageTaken = DamageTaken,
            Dtps = Dtps,
            HealingReceived = HealingReceived,
            Hps = Hps,
            BlockedCount = BlockedCount,
            MissCount = MissCount,
            MissRatePercent = MissRatePercent,
            ElapsedSeconds = ElapsedSeconds
        };
    }

    public static void Reset(bool archiveToHistory = true)
    {
        if (archiveToHistory && (OverallMetrics.TotalDamage > 0 || DamageTaken > 0))
        {
            _fightCounter++;
            History.Insert(0, CaptureSnapshot($"Luta #{_fightCounter}"));
            if (History.Count > MaxHistory)
                History.RemoveAt(History.Count - 1);
        }

        var fresh = new TargetMetrics { Name = "Todos (AoE)" };
        OverallMetrics.TotalDamage = 0;
        OverallMetrics.HitCount = 0;
        OverallMetrics.CritCount = 0;
        OverallMetrics.NormalDamageSum = 0;
        OverallMetrics.CritDamageSum = 0;
        OverallMetrics.MinDamage = 0;
        OverallMetrics.MaxDamage = 0;
        OverallMetrics.PeakDps = 0;
        PerTarget.Clear();
        ResetOverallPrivate();

        DamageTaken = 0;
        HealingReceived = 0;
        BlockedCount = 0;
        MissCount = 0;
        _firstEventUtc = null;
        _lastEventUtc = null;
    }

    private static void ResetOverallPrivate()
    {
        // Recreate via reflection-free Reset method
        OverallMetrics.ClearInternal();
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

    public static string BuildClipboardSummary(TargetSnapshot target, string fightLabel)
    {
        return $"[JadeCombatMetrics | {target.Name}] DPS: {target.AverageDps:N0} (Pico: {target.PeakDps:N0}) | Total: {target.TotalDamage:N0} | Max Hit: {target.MaxDamage:N0} | Crit: {target.CritRatePercent:N1}% | Hits/s: {target.HitsPerSecond:N2} | Tempo: {target.ElapsedSeconds:N0}s";
    }
}
