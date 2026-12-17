using System;
using BepInEx;
using BepInEx.Configuration;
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
    public const string PluginVersion = "1.4";

    public static ConfigEntry<KeyCode> ToggleKey { get; private set; }

    public override void Load()
    {
        ToggleKey = Config.Bind("Atalhos", "AbrirFechar", KeyCode.F8, "Tecla para abrir/fechar o Combat Metrics.");
        ClassInjector.RegisterTypeInIl2Cpp<MetricsOverlay>();

        var go = new GameObject("JadeCombatMetrics_Overlay");
        UnityEngine.Object.DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideAndDontSave;
        go.AddComponent<MetricsOverlay>();

        var harmony = new Harmony(PluginGuid);
        harmony.PatchAll(typeof(DamageHooks));
        harmony.PatchAll(typeof(UiBlockHook));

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
        if (!CombatTracker.IsActive || unrelatedCombat) return;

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

public static class UiBlockHook
{
    [HarmonyPatch(typeof(SimpleMove), nameof(SimpleMove.PointerOverGameplayUI))]
    [HarmonyPostfix]
    public static void OnPointerOverGameplayUI(Vector2 pointer, ref bool __result)
    {
        if (__result || !MetricsOverlay.IsMouseOverWindow(pointer)) return;
        __result = true;
    }
}

public class MetricsOverlay : MonoBehaviour
{
    public MetricsOverlay(IntPtr ptr) : base(ptr) { }

    private static bool _visibleStatic = false;
    private static Rect _windowRectStatic = new(20, 260, 340, 298);
    private bool _visible = false;
    private bool _showHelp = false;
    private Rect _windowRect = new(20, 260, 340, 298);
    private bool _styled;

    public static bool IsMouseOverWindow(Vector2 screenPointer)
    {
        if (!_visibleStatic) return false;
        var guiPos = new Vector2(screenPointer.x, Screen.height - screenPointer.y);
        return _windowRectStatic.Contains(guiPos);
    }

    private static Texture2D MakeTex(Color col)
    {
        var tex = new Texture2D(1, 1);
        tex.SetPixel(0, 0, col);
        tex.Apply();
        tex.hideFlags = HideFlags.HideAndDontSave;
        return tex;
    }

    private void EnsureStyles()
    {
        if (_styled) return;
        _styled = true;

        var winBg = MakeTex(new Color(0.08f, 0.08f, 0.10f, 0.92f));
        GUI.skin.window.normal.background = winBg;
        GUI.skin.window.onNormal.background = winBg;
        GUI.skin.window.normal.textColor = new Color(0.88f, 0.76f, 0.48f, 1f);

        GUI.skin.button.normal.background = MakeTex(new Color(0.16f, 0.16f, 0.20f, 0.95f));
        GUI.skin.button.hover.background = MakeTex(new Color(0.24f, 0.22f, 0.18f, 1f));
        GUI.skin.button.active.background = MakeTex(new Color(0.30f, 0.26f, 0.16f, 1f));
        GUI.skin.button.normal.textColor = new Color(0.92f, 0.88f, 0.78f, 1f);
        GUI.skin.button.hover.textColor = new Color(1f, 0.90f, 0.60f, 1f);

        GUI.skin.label.normal.textColor = new Color(0.90f, 0.89f, 0.86f, 1f);
    }

    private void OnGUI()
    {
        var e = Event.current;
        if (e != null && e.type == EventType.KeyDown && e.keyCode == Plugin.ToggleKey.Value)
        {
            _visible = !_visible;
            CombatTracker.IsActive = _visible;
            if (!_visible)
            {
                _showHelp = false;
                CombatTracker.Reset();
            }
            e.Use();
        }

        _windowRect.width = CombatTracker.HasRef ? 410 : 300;
        _visibleStatic = _visible;
        _windowRectStatic = _windowRect;
        if (!_visible) return;

        EnsureStyles();
        _windowRect = GUI.Window(84921, _windowRect, (GUI.WindowFunction)DrawWindow, "Combat Metrics (F8)");
    }

    private void DrawWindow(int id)
    {
        if (GUI.Button(new Rect(_windowRect.width - 50, 2, 22, 18), "?"))
        {
            _showHelp = !_showHelp;
        }
        if (GUI.Button(new Rect(_windowRect.width - 26, 2, 22, 18), "X"))
        {
            _visible = false;
            _showHelp = false;
            CombatTracker.IsActive = false;
            CombatTracker.Reset();
        }

        if (_showHelp)
        {
            string help =
                "• DPS / Total / Maior Hit: calculados só com a janela aberta.\n" +
                "• Vel. Ataque / Crítico: medidos pelos hits reais.\n" +
                "• Resetar Métricas: zera a medição atual.\n" +
                "• Fixar Ref.: congela o atual na coluna Referência e zera o atual p/ comparar builds.\n" +
                "• Limpar Ref.: remove a coluna de Referência.\n" +
                "• Fechar (X ou atalho): pausa e limpa a coleta.";
            GUI.Label(new Rect(12, 28, _windowRect.width - 24, _windowRect.height - 80), help);
            if (GUI.Button(new Rect(12, _windowRect.height - 50, _windowRect.width - 24, 24), "Voltar"))
            {
                _showHelp = false;
            }
            GUI.Label(new Rect(_windowRect.width - 82, _windowRect.height - 24, 74, 20), "by: Yiegall");
            GUI.DragWindow(new Rect(0, 0, _windowRect.width - 54, 24));
            return;
        }

        float y = 26;
        const float h = 22;

        if (CombatTracker.HasRef)
        {
            GUI.Label(new Rect(145, y, 120, h), "Atual");
            GUI.Label(new Rect(270, y, 120, h), "Referência");
            y += 20;
        }

        DrawRow(ref y, h, "DPS Médio:", $"{CombatTracker.AverageDps:N1}", CombatTracker.HasRef ? $"{CombatTracker.RefDps:N1}" : null);
        DrawRow(ref y, h, "Dano Total:", $"{CombatTracker.TotalDamage:N0}", CombatTracker.HasRef ? $"{CombatTracker.RefTotalDamage:N0}" : null);
        DrawRow(ref y, h, "Maior Hit:", $"{CombatTracker.MaxDamage:N0}", CombatTracker.HasRef ? $"{CombatTracker.RefMaxDamage:N0}" : null);
        DrawRow(ref y, h, "Vel. Ataque Real:", $"{CombatTracker.HitsPerSecond:N2} hits/s", CombatTracker.HasRef ? $"{CombatTracker.RefHitsPerSecond:N2} hits/s" : null);
        DrawRow(ref y, h, "Taxa Crítico Real:", $"{CombatTracker.CritRatePercent:N1}%", CombatTracker.HasRef ? $"{CombatTracker.RefCritRate:N1}%" : null);
        DrawRow(ref y, h, "Último Hit:", $"{CombatTracker.LastHitDamage:N0}", CombatTracker.HasRef ? "-" : null);
        DrawRow(ref y, h, "Tempo:", $"{CombatTracker.ElapsedSeconds:N0}s", CombatTracker.HasRef ? $"{CombatTracker.RefElapsedSeconds:N0}s" : null);

        if (GUI.Button(new Rect(12, y + 6, _windowRect.width - 24, 24), "Resetar Métricas"))
        {
            CombatTracker.Reset();
        }
        if (GUI.Button(new Rect(12, y + 34, (_windowRect.width - 28) * 0.5f, 24), "Fixar Ref."))
        {
            CombatTracker.PinReferenceAndReset();
        }
        if (GUI.Button(new Rect(16 + (_windowRect.width - 28) * 0.5f, y + 34, (_windowRect.width - 28) * 0.5f, 24), "Limpar Ref."))
        {
            CombatTracker.ClearReference();
        }

        GUI.Label(new Rect(_windowRect.width - 82, _windowRect.height - 24, 74, 20), "by: Yiegall");

        GUI.DragWindow(new Rect(0, 0, _windowRect.width - 54, 24));
    }

    private static void DrawRow(ref float y, float h, string label, string currentVal, string refVal)
    {
        GUI.Label(new Rect(12, y, 130, h), label);
        GUI.Label(new Rect(145, y, 120, h), currentVal);
        if (refVal != null)
        {
            GUI.Label(new Rect(270, y, 125, h), refVal);
        }
        y += h;
    }
}
