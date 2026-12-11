using System;

namespace JadeCombatMetrics;

public static class CombatTracker
{
    public static bool IsActive { get; set; }
    public static long TotalDamage { get; private set; }
    public static int HitCount { get; private set; }
    public static int CritCount { get; private set; }
    public static int MaxDamage { get; private set; }
    public static int LastHitDamage { get; private set; }

    public static bool HasRef { get; private set; }
    public static double RefDps { get; private set; }
    public static long RefTotalDamage { get; private set; }
    public static int RefMaxDamage { get; private set; }
    public static double RefHitsPerSecond { get; private set; }
    public static double RefCritRate { get; private set; }
    public static double RefElapsedSeconds { get; private set; }

    private static DateTime? _firstHitUtc;
    private static DateTime? _lastHitUtc;

    public static double ElapsedSeconds =>
        _firstHitUtc.HasValue && _lastHitUtc.HasValue
            ? Math.Max(1.0, (_lastHitUtc.Value - _firstHitUtc.Value).TotalSeconds)
            : 0.0;

    public static double AverageDps =>
        ElapsedSeconds > 0 ? TotalDamage / ElapsedSeconds : 0.0;

    public static double HitsPerSecond =>
        ElapsedSeconds > 0 ? HitCount / ElapsedSeconds : 0.0;

    public static double CritRatePercent =>
        HitCount > 0 ? (double)CritCount / HitCount * 100.0 : 0.0;

    public static void RecordHit(int amount, bool isCritical)
    {
        if (amount <= 0) return;

        var now = DateTime.UtcNow;
        _firstHitUtc ??= now;
        _lastHitUtc = now;

        TotalDamage += amount;
        HitCount++;
        if (isCritical) CritCount++;

        LastHitDamage = amount;
        if (amount > MaxDamage) MaxDamage = amount;
    }

    public static void Reset()
    {
        TotalDamage = 0;
        HitCount = 0;
        CritCount = 0;
        MaxDamage = 0;
        LastHitDamage = 0;
        _firstHitUtc = null;
        _lastHitUtc = null;
    }

    public static void PinReferenceAndReset()
    {
        RefDps = AverageDps;
        RefTotalDamage = TotalDamage;
        RefMaxDamage = MaxDamage;
        RefHitsPerSecond = HitsPerSecond;
        RefCritRate = CritRatePercent;
        RefElapsedSeconds = ElapsedSeconds;
        HasRef = true;
        Reset();
    }

    public static void ClearReference()
    {
        HasRef = false;
        RefDps = 0;
        RefTotalDamage = 0;
        RefMaxDamage = 0;
        RefHitsPerSecond = 0;
        RefCritRate = 0;
        RefElapsedSeconds = 0;
    }
}
