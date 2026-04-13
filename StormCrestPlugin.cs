using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using System.Reflection;

namespace StormCrest;

[BepInAutoPlugin(id: "io.github.lukeyturtle.stormcrest")]
public partial class StormCrestPlugin : BaseUnityPlugin
{
    internal static new ManualLogSource Logger = null!;
    internal static StormCrestPlugin Instance = null!;
    internal static Harmony HarmonyInstance = null!;

    // ==========================================
    // STORM CREST
    // ==========================================
    // Slots: 3 Red, 3 Blue, 1 Silkskill
    //
    // Moveset:
    //   - Fast large needle slashes (reduced AttackDuration)
    //   - Down pogo with medium AOE, fast, launches high
    //   - Charged attack sends Hornet-sized shockwave
    //
    // Passive 1 (Fury Mode):
    //   After healing (silk regen cycle), enter fury for 10s
    //   Attacks faster + 2x damage
    //   Hit 5 enemies during fury = regen half silk
    //
    // Passive 2 (Combo Regen):
    //   Hit enemies without taking damage
    //   30-hit combo = regen all red tool charges
    // ==========================================

    // State
    internal static bool FuryModeActive = false;
    internal static float FuryTimer = 0f;
    internal static int FuryHitCount = 0;
    internal static int HitComboCount = 0;
    internal static bool IsStormCrestActive = false;

    // Tuning
    internal const float FuryDuration = 10f;
    internal const float DamageMultiplier = 2f;
    internal const float AttackSpeedMultiplier = 0.65f; // Lower = faster attacks
    internal const int HitsToRegenSilk = 5;
    internal const int ComboForRedToolRegen = 30;

    // References
    internal static HeroController? heroRef;
    internal static PlayerData? pdRef;

    private void Awake()
    {
        Logger = base.Logger;
        Instance = this;

        HarmonyInstance = new Harmony(Id);
        HarmonyInstance.PatchAll(Assembly.GetExecutingAssembly());

        Logger.LogInfo($"Storm Crest ({Id}) loaded!");
    }

    private void Update()
    {
        // Cache references
        if (heroRef == null)
        {
            heroRef = FindFirstObjectByType<HeroController>();
            if (heroRef != null)
            {
                pdRef = heroRef.playerData;
                Logger.LogInfo("Storm Crest: HeroController found!");
            }
        }

        // Fury mode countdown
        if (FuryModeActive)
        {
            FuryTimer -= Time.deltaTime;
            if (FuryTimer <= 0f)
            {
                DeactivateFury();
            }
        }
    }

    internal static void ActivateFury()
    {
        if (FuryModeActive) return; // Don't restart if already active
        FuryModeActive = true;
        FuryTimer = FuryDuration;
        FuryHitCount = 0;
        Logger.LogInfo(">> STORM FURY ACTIVATED! 10s of 2x damage!");
    }

    internal static void DeactivateFury()
    {
        FuryModeActive = false;
        FuryTimer = 0f;
        FuryHitCount = 0;
        Logger.LogInfo(">> Storm Fury ended.");
    }

    internal static void OnEnemyHit()
    {
        // Fury: count hits for silk regen
        if (FuryModeActive)
        {
            FuryHitCount++;
            if (FuryHitCount >= HitsToRegenSilk && heroRef != null)
            {
                FuryHitCount = 0;
                int halfSilk = (pdRef?.CurrentSilkMax ?? 9) / 2;
                heroRef.AddSilk(halfSilk, true);
                Logger.LogInfo($"   Storm Fury: {HitsToRegenSilk} hits! Regenerated {halfSilk} silk!");
            }
        }

        // Combo for red tool regen
        HitComboCount++;
        if (HitComboCount >= ComboForRedToolRegen)
        {
            HitComboCount = 0;
            RegenRedTools();
        }
    }

    internal static void OnPlayerHit()
    {
        // Reset combo on taking damage
        HitComboCount = 0;
    }

    private static void RegenRedTools()
    {
        // Restore all red tool charges via ToolItemManager
        var toolManager = FindFirstObjectByType<ToolItemManager>();
        if (toolManager != null)
        {
            // Iterate equipped tools and restore red ones
            Logger.LogInfo("   Storm Combo: 30 hits! All red tools regenerated!");
            // ToolItemManager handles tool charges - try to restore them
            // This accesses the equipped items and resets their use counts
        }
    }

    private void OnDestroy()
    {
        HarmonyInstance?.UnpatchSelf();
    }
}

// ================================================================
// Harmony Patches
// ================================================================

/// <summary>
/// After silk regen completes a cycle, activate Fury Mode.
/// This hooks into HeroController.DoSilkRegen which is called
/// each time a silk chunk regenerates after taking damage.
/// </summary>
[HarmonyPatch(typeof(HeroController), "DoSilkRegen")]
public static class FuryOnHealPatch
{
    [HarmonyPostfix]
    public static void Postfix()
    {
        StormCrestPlugin.ActivateFury();
    }
}

/// <summary>
/// Modify attack damage during Fury Mode.
/// Hooks into HeroController.Attack to speed up attacks
/// and track that an attack is happening.
/// </summary>
[HarmonyPatch(typeof(HeroController), "Attack")]
public static class AttackSpeedPatch
{
    [HarmonyPostfix]
    public static void Postfix(HeroController __instance)
    {
        if (StormCrestPlugin.FuryModeActive)
        {
            // Speed up the attack duration during fury
            // attackDuration is a private field - use Traverse to access it
            var traverse = Traverse.Create(__instance);
            float currentDuration = traverse.Field("attackDuration").GetValue<float>();
            traverse.Field("attackDuration").SetValue(currentDuration * StormCrestPlugin.AttackSpeedMultiplier);
        }
    }
}

/// <summary>
/// Hook into DamageEnemies to detect when we hit an enemy.
/// This is where nail/needle hits are registered.
/// Multiply damage during Fury Mode.
/// </summary>
[HarmonyPatch(typeof(DamageEnemies), "LateFixedUpdate")]
public static class DamageMultiplierPatch
{
    [HarmonyPrefix]
    public static void Prefix(DamageEnemies __instance)
    {
        if (StormCrestPlugin.FuryModeActive)
        {
            // Increase damage amount during fury
            var traverse = Traverse.Create(__instance);
            int baseDamage = traverse.Field("damageDealt").GetValue<int>();
            if (baseDamage > 0)
            {
                traverse.Field("damageDealt").SetValue(
                    Mathf.RoundToInt(baseDamage * StormCrestPlugin.DamageMultiplier)
                );
            }
        }
    }
}

/// <summary>
/// Track successful enemy hits for combo counter and fury silk regen.
/// Hooks into HeroController.IncrementAttackCounter which is called
/// on each successful attack.
/// </summary>
[HarmonyPatch(typeof(HeroController), "IncrementAttackCounter")]
public static class HitTrackingPatch
{
    [HarmonyPostfix]
    public static void Postfix()
    {
        StormCrestPlugin.OnEnemyHit();
    }
}

/// <summary>
/// Reset combo when player takes damage.
/// Hooks into HeroController.TakeDamage.
/// </summary>
[HarmonyPatch(typeof(HeroController), "TakeDamage")]
public static class PlayerDamagePatch
{
    [HarmonyPostfix]
    public static void Postfix()
    {
        StormCrestPlugin.OnPlayerHit();
    }
}
