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
    public const string PluginVersion = "1.6";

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

        Log.LogInfo($"{PluginName} v{PluginVersion} loaded! Press {ToggleKey.Value} to toggle.");
    }
}

public static class DamageHooks
{
    private static SimpleMove _cachedLocalPlayer;

    private static uint GetLocalPlayerNetId()
    {
        if (_cachedLocalPlayer != null && _cachedLocalPlayer.isLocalPlayer)
            return _cachedLocalPlayer.netId;

        var players = UnityEngine.Object.FindObjectsOfType<SimpleMove>();
        if (players != null)
        {
            foreach (var p in players)
            {
                if (p != null && p.isLocalPlayer)
                {
                    _cachedLocalPlayer = p;
                    return p.netId;
                }
            }
        }
        return 0;
    }

    [HarmonyPatch(typeof(JadeMonster), "UserCode_RpcShowHit__Int32__Boolean__UInt32")]
    [HarmonyPostfix]
    public static void OnMonsterHit(JadeMonster __instance, int damage, bool critical, uint sourceId)
    {
        if (!CombatTracker.IsActive || __instance == null || damage <= 0) return;

        uint localId = GetLocalPlayerNetId();
        if (localId == 0 || !JadeRollingDamageWindow.IsOwnHit(localId, sourceId)) return;

        string rawName = __instance.gameObject != null ? __instance.gameObject.name : "Alvo";
        string cleanName = rawName.Replace("(Clone)", "").Trim();
        CombatTracker.RecordTargetHit(__instance.netId, cleanName, damage, critical);
    }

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

        switch (style)
        {
            case FloatingDamageText.DamageStyle.Heal:
                CombatTracker.RecordHeal(amount);
                break;
            case FloatingDamageText.DamageStyle.Player:
                CombatTracker.RecordDamageTaken(amount);
                break;
            case FloatingDamageText.DamageStyle.Blocked:
                CombatTracker.RecordBlocked();
                break;
            case FloatingDamageText.DamageStyle.Miss:
                CombatTracker.RecordMiss();
                break;
        }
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
    private static Rect _windowRectStatic = new(20, 190, 325, 412);
    private bool _visible = false;
    private bool _showHelp = false;
    private int _tab = 0; // 0 = Dano, 1 = Defesa
    private int _historyIndex = -1; // -1 = Ao Vivo
    private int _targetIndex = -1;  // -1 = Todos (AoE), 0..N-1 = Targets[index]
    private float _copiedUntil = 0f;
    private Rect _windowRect = new(20, 190, 325, 412);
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
                _historyIndex = -1;
                _targetIndex = -1;
                CombatTracker.Reset(archiveToHistory: true);
            }
            e.Use();
        }

        _windowRect.width = CombatTracker.HasRef && !_showHelp ? 435 : 325;
        _windowRect.height = _tab == 0 || _showHelp ? 416 : 322;
        _visibleStatic = _visible;
        _windowRectStatic = _windowRect;
        if (!_visible) return;

        EnsureStyles();
        _windowRect = GUI.Window(84921, _windowRect, (GUI.WindowFunction)DrawWindow, $"Combat Metrics ({Plugin.ToggleKey.Value})");
    }

    private FightSnapshot GetDisplayedSnapshot()
    {
        if (_historyIndex >= 0 && _historyIndex < CombatTracker.History.Count)
            return CombatTracker.History[_historyIndex];
        _historyIndex = -1;
        return CombatTracker.CaptureSnapshot("Ao Vivo");
    }

    private void DrawWindow(int id)
    {
        if (GUI.Button(new Rect(_windowRect.width - 50, 2, 22, 18), "?"))
            _showHelp = !_showHelp;

        if (GUI.Button(new Rect(_windowRect.width - 26, 2, 22, 18), "X"))
        {
            _visible = false;
            _showHelp = false;
            _historyIndex = -1;
            _targetIndex = -1;
            CombatTracker.IsActive = false;
            CombatTracker.Reset(archiveToHistory: true);
        }

        if (_showHelp)
        {
            string help =
                "• Só conta SEUS hits (via sourceId do servidor).\n" +
                "• Seletor de Alvo (< >): alterne entre Todos (AoE) ou cada inimigo individualmente!\n" +
                "• DPS Atual / Pico (3s): ritmo dos últimos 3s e maior pico.\n" +
                "• Abas Dano / Defesa: ofensivo e sobrevivência (DTPS/HPS).\n" +
                "• Histórico (< >): navega pelas últimas 10 lutas salvas.\n" +
                "• Fixar Ref.: congela os dados na coluna Referência.\n" +
                "• Copiar Resumo: copia o resultado do alvo selecionado.";
            GUI.Label(new Rect(12, 28, _windowRect.width - 24, _windowRect.height - 82), help);
            if (GUI.Button(new Rect(12, _windowRect.height - 50, _windowRect.width - 24, 24), "Voltar"))
                _showHelp = false;
            GUI.Label(new Rect(_windowRect.width - 82, _windowRect.height - 24, 74, 20), "by: Yiegall");
            GUI.DragWindow(new Rect(0, 0, _windowRect.width - 54, 24));
            return;
        }

        var snap = GetDisplayedSnapshot();
        var refSnap = CombatTracker.Reference;
        bool isLive = _historyIndex == -1;
        bool hasRef = refSnap != null;

        // Top tabs: Dano | Defesa
        float halfW = (_windowRect.width - 28) * 0.5f;
        if (GUI.Button(new Rect(12, 26, halfW, 22), _tab == 0 ? "[ Dano ]" : "Dano"))
            _tab = 0;
        if (GUI.Button(new Rect(16 + halfW, 26, halfW, 22), _tab == 1 ? "[ Defesa ]" : "Defesa"))
            _tab = 1;

        // History navigator
        if (GUI.Button(new Rect(12, 52, 28, 20), "<"))
        {
            if (_historyIndex + 1 < CombatTracker.History.Count) { _historyIndex++; _targetIndex = -1; }
        }
        string histLabel = isLive
            ? $"Ao Vivo ({CombatTracker.History.Count} salvas)"
            : $"{snap.Label} ({_historyIndex + 1}/{CombatTracker.History.Count})";
        GUI.Label(new Rect(46, 52, _windowRect.width - 92, 20), histLabel);
        if (GUI.Button(new Rect(_windowRect.width - 40, 52, 28, 20), ">"))
        {
            if (_historyIndex > -1) { _historyIndex--; _targetIndex = -1; }
        }

        float y = 76;
        const float h = 21;

        TargetSnapshot activeTarget = snap.Overall;
        if (_tab == 0)
        {
            // Target selector: Todos (AoE) vs Individual target
            if (_targetIndex >= snap.Targets.Count) _targetIndex = -1;
            if (GUI.Button(new Rect(12, y, 28, 20), "<"))
            {
                if (_targetIndex > -1) _targetIndex--;
                else if (snap.Targets.Count > 0) _targetIndex = snap.Targets.Count - 1;
            }
            if (_targetIndex >= 0 && _targetIndex < snap.Targets.Count)
                activeTarget = snap.Targets[_targetIndex];

            string targetLabel = _targetIndex == -1
                ? $"Alvo: Todos ({snap.Targets.Count})"
                : $"Alvo {_targetIndex + 1}/{snap.Targets.Count}: {activeTarget.Name}";
            GUI.Label(new Rect(46, y, _windowRect.width - 92, 20), targetLabel);
            if (GUI.Button(new Rect(_windowRect.width - 40, y, 28, 20), ">"))
            {
                if (_targetIndex + 1 < snap.Targets.Count) _targetIndex++;
                else _targetIndex = -1;
            }
            y += 24;
        }

        if (hasRef)
        {
            GUI.Label(new Rect(150, y, 130, h), isLive ? "Atual" : snap.Label);
            GUI.Label(new Rect(285, y, 135, h), "Referência");
            y += 20;
        }

        if (_tab == 0)
        {
            var refT = hasRef ? refSnap.Overall : null;
            double liveCurDps = isLive
                ? CombatTracker.GetLiveCurrentDps(_targetIndex >= 0 ? activeTarget.NetId : (uint?)null)
                : 0.0;

            DrawRow(ref y, h, "DPS Médio:", $"{activeTarget.AverageDps:N1}", hasRef ? $"{refT.AverageDps:N1}" : null);
            DrawRow(ref y, h, "DPS Atual (3s):", isLive ? $"{liveCurDps:N1}" : "-", hasRef ? "-" : null);
            DrawRow(ref y, h, "DPS Máximo (3s):", $"{activeTarget.PeakDps:N1}", hasRef ? $"{refT.PeakDps:N1}" : null);
            DrawRow(ref y, h, "Dano Total:", $"{activeTarget.TotalDamage:N0}", hasRef ? $"{refT.TotalDamage:N0}" : null);
            DrawRow(ref y, h, "Maior Hit:", $"{activeTarget.MaxDamage:N0}", hasRef ? $"{refT.MaxDamage:N0}" : null);
            DrawRow(ref y, h, "Hit Mín / Méd:", $"{activeTarget.MinDamage:N0} / {activeTarget.AvgNormalHit:N0}", hasRef ? $"{refT.MinDamage:N0} / {refT.AvgNormalHit:N0}" : null);
            DrawRow(ref y, h, "Média Crítico:", $"{activeTarget.AvgCritHit:N0}", hasRef ? $"{refT.AvgCritHit:N0}" : null);
            DrawRow(ref y, h, "Vel. Ataque:", $"{activeTarget.HitsPerSecond:N2} hits/s", hasRef ? $"{refT.HitsPerSecond:N2} hits/s" : null);
            DrawRow(ref y, h, "Crítico Real:", $"{activeTarget.CritRatePercent:N1}%", hasRef ? $"{refT.CritRatePercent:N1}%" : null);
            DrawRow(ref y, h, "Tempo:", $"{activeTarget.ElapsedSeconds:N0}s", hasRef ? $"{refT.ElapsedSeconds:N0}s" : null);
        }
        else
        {
            DrawRow(ref y, h, "Dano Recebido:", $"{snap.DamageTaken:N0}", hasRef ? $"{refSnap.DamageTaken:N0}" : null);
            DrawRow(ref y, h, "Dano Rec./s:", $"{snap.Dtps:N1}", hasRef ? $"{refSnap.Dtps:N1}" : null);
            DrawRow(ref y, h, "Cura Recebida:", $"{snap.HealingReceived:N0}", hasRef ? $"{refSnap.HealingReceived:N0}" : null);
            DrawRow(ref y, h, "Cura/s (HPS):", $"{snap.Hps:N1}", hasRef ? $"{refSnap.Hps:N1}" : null);
            DrawRow(ref y, h, "Bloqueios:", $"{snap.BlockedCount:N0}", hasRef ? $"{refSnap.BlockedCount:N0}" : null);
            DrawRow(ref y, h, "Erros (Miss):", $"{snap.MissCount:N0} ({snap.MissRatePercent:N1}%)", hasRef ? $"{refSnap.MissCount:N0} ({refSnap.MissRatePercent:N1}%)" : null);
            DrawRow(ref y, h, "Tempo:", $"{snap.ElapsedSeconds:N0}s", hasRef ? $"{refSnap.ElapsedSeconds:N0}s" : null);
        }

        float btnY = _windowRect.height - 78;
        if (GUI.Button(new Rect(12, btnY, halfW, 24), "Resetar"))
        {
            _historyIndex = -1;
            _targetIndex = -1;
            CombatTracker.Reset(archiveToHistory: true);
        }
        string copyText = Time.unscaledTime < _copiedUntil ? "Copiado!" : "Copiar Resumo";
        if (GUI.Button(new Rect(16 + halfW, btnY, halfW, 24), copyText))
        {
            GUIUtility.systemCopyBuffer = CombatTracker.BuildClipboardSummary(activeTarget, snap.Label);
            _copiedUntil = Time.unscaledTime + 1.5f;
        }

        if (GUI.Button(new Rect(12, btnY + 28, halfW, 24), "Fixar Ref."))
        {
            CombatTracker.PinReferenceAndReset(isLive ? null : snap);
            _historyIndex = -1;
            _targetIndex = -1;
        }
        if (GUI.Button(new Rect(16 + halfW, btnY + 28, halfW, 24), "Limpar Ref."))
        {
            CombatTracker.ClearReference();
        }

        GUI.Label(new Rect(_windowRect.width - 82, _windowRect.height - 24, 74, 20), "by: Yiegall");
        GUI.DragWindow(new Rect(0, 0, _windowRect.width - 54, 24));
    }

    private static void DrawRow(ref float y, float h, string label, string currentVal, string refVal)
    {
        GUI.Label(new Rect(12, y, 134, h), label);
        GUI.Label(new Rect(150, y, 130, h), currentVal);
        if (refVal != null)
        {
            GUI.Label(new Rect(285, y, 135, h), refVal);
        }
        y += h;
    }
}
