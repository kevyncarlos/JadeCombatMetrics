using System;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace JadeCombatMetrics;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public class Plugin : BasePlugin
{
    public const string PluginGuid = "com.tiohub.jadecombatmetrics";
    public const string PluginName = "JadeCombatMetrics";
    public const string PluginVersion = "1.1";

    public override void Load()
    {
        ClassInjector.RegisterTypeInIl2Cpp<MetricsOverlay>();

        var go = new GameObject("JadeCombatMetrics_Overlay");
        UnityEngine.Object.DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideAndDontSave;
        go.AddComponent<MetricsOverlay>();

        var harmony = new Harmony(PluginGuid);
        harmony.PatchAll(typeof(DamageHooks));

        Log.LogInfo($"{PluginName} v{PluginVersion} loaded! Press F8 to toggle.");
    }
}

public static class DamageHooks
{
    [HarmonyPatch(typeof(DamageNumberSpawner), nameof(DamageNumberSpawner.Spawn),
        typeof(int), typeof(Vector3), typeof(FloatingDamageText.DamageStyle), typeof(bool), typeof(bool))]
    [HarmonyPostfix]
    public static void OnDamageSpawn(
        int amount,
        Vector3 worldPos,
        FloatingDamageText.DamageStyle style,
        bool critical,
        bool unrelatedCombat)
    {
        if (unrelatedCombat) return;

        if (style == FloatingDamageText.DamageStyle.Heal ||
            style == FloatingDamageText.DamageStyle.XP ||
            style == FloatingDamageText.DamageStyle.Miss ||
            style == FloatingDamageText.DamageStyle.Blocked ||
            style == FloatingDamageText.DamageStyle.Player)
        {
            return;
        }

        bool isCrit = style == FloatingDamageText.DamageStyle.Crit;
        CombatTracker.RecordHit(amount, isCrit);
    }
}

public class MetricsOverlay : MonoBehaviour
{
    public MetricsOverlay(IntPtr ptr) : base(ptr) { }

    private bool _visible = false;
    private Rect _windowRect = new(20, 260, 300, 262);

    private void OnGUI()
    {
        var e = Event.current;
        if (e != null && e.type == EventType.KeyDown && e.keyCode == KeyCode.F8)
        {
            _visible = !_visible;
            e.Use();
        }

        if (!_visible) return;

        _windowRect = GUI.Window(84921, _windowRect, (GUI.WindowFunction)DrawWindow, "Combat Metrics (F8)");
    }

    private void DrawWindow(int id)
    {
        if (GUI.Button(new Rect(_windowRect.width - 26, 2, 22, 18), "X"))
        {
            _visible = false;
        }

        float y = 28;
        const float h = 22;

        DrawRow(ref y, h, "DPS Médio:", $"{CombatTracker.AverageDps:N1}");
        DrawRow(ref y, h, "Dano Total:", $"{CombatTracker.TotalDamage:N0}");
        DrawRow(ref y, h, "Maior Hit:", $"{CombatTracker.MaxDamage:N0}");
        DrawRow(ref y, h, "Vel. Ataque Real:", $"{CombatTracker.HitsPerSecond:N2} hits/s");
        DrawRow(ref y, h, "Taxa Crítico Real:", $"{CombatTracker.CritRatePercent:N1}% ({CombatTracker.CritCount}/{CombatTracker.HitCount})");
        DrawRow(ref y, h, "Último Hit:", $"{CombatTracker.LastHitDamage:N0}");
        DrawRow(ref y, h, "Tempo:", $"{CombatTracker.ElapsedSeconds:N0}s");

        if (GUI.Button(new Rect(12, y + 8, _windowRect.width - 24, 26), "Resetar Parse"))
        {
            CombatTracker.Reset();
        }

        GUI.Label(new Rect(_windowRect.width - 82, _windowRect.height - 20, 74, 18), "by: Yiegall");

        GUI.DragWindow(new Rect(0, 0, _windowRect.width - 30, 24));
    }

    private static void DrawRow(ref float y, float h, string label, string value)
    {
        GUI.Label(new Rect(12, y, 135, h), label);
        GUI.Label(new Rect(150, y, 140, h), value);
        y += h;
    }
}
