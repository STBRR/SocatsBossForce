using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EFT;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;

namespace BossForce.Client;

/// <summary>
/// Adds a Black Division squad to a map that has none. Unlike the bosses there is no wave to raise the chance of, so
/// a new one is added to the raid's own list. The map list loaded at login is not changed.
/// </summary>
internal static class BlackDivision
{
    internal const string Role = "pmcBotBlackDiv";

    /// <summary>
    /// Spawn zones per map (see Plugin.MapKey), from the BotZoneName values in SPT's base.json. Left out are zones with
    /// too few spawn points for a squad and, where the map has enough others, the zones its bosses use.
    /// </summary>
    private static readonly Dictionary<string, string[]> Zones = new()
    {
        ["bigmap"] = new[]
        {
            "ZoneFactoryCenter", "ZoneFactorySide", "ZoneOldAZS", "ZoneTankSquare", "ZoneCustoms", "ZoneBrige",
            "ZoneBlockPost", "ZoneWade", "ZoneCrossRoad",
        },
        ["factory4"] = new[] { "BotZone" },
        ["interchange"] = new[]
        {
            "ZoneIDEAPark", "ZoneBearCamp", "ZoneTrucks", "ZonePowerStation", "ZoneRoad", "ZoneOLI", "ZoneIDEA", "ZoneGoshan",
        },
        ["laboratory"] = new[] { "BotZoneFloor1", "BotZoneFloor2" },
        ["lighthouse"] = new[]
        {
            "Zone_Village", "Zone_LongRoad", "Zone_DestroyedHouse", "Zone_Containers", "Zone_OldHouse", "Zone_Bridge",
        },
        ["rezervbase"] = new[] { "ZonePTOR1", "ZoneBunkerStorage", "ZoneSubCommand" },
        ["sandbox"] = new[] { "ZoneSandbox" },
        ["shoreline"] = new[]
        {
            "ZoneSanatorium1", "ZoneSanatorium2", "ZonePowerStation", "ZoneGasStation", "ZoneSmuglers", "ZoneStartVillage",
            "ZoneBunker", "ZoneBusStation", "ZoneRailWays", "ZoneTunnel", "ZoneIsland",
        },
        ["tarkovstreets"] = new[]
        {
            "ZoneSW00", "ZoneSW01", "ZoneStilo", "ZoneConcordia_1", "ZoneConcordiaParking", "ZoneCinema", "ZoneHotel_1",
            "ZoneHotel_2", "ZoneConstruction", "ZoneCard1", "ZoneColumn", "ZoneFactory",
        },
        ["woods"] = new[]
        {
            "ZoneRedHouse", "ZoneRoad", "ZoneClearVill", "ZoneStoneBunker", "ZoneHouse", "ZoneUsecBase", "ZoneBigRocks",
        },
    };

    /// <summary>True while Black Division is forced on the current raid.</summary>
    internal static bool Active;

    internal static bool HasZones(string mapKey) => Zones.ContainsKey(mapKey);

    internal static Il2CppReferenceArray<BossLocationSpawn> AddWave(Il2CppReferenceArray<BossLocationSpawn> waves, string map)
    {
        if (!Zones.TryGetValue(Plugin.MapKey(map), out var names) || waves.Any(wave => wave != null && wave.BossName == Role))
        {
            return waves;
        }

        var zones = string.Join(",", names.OrderBy(_ => Random.Shared.Next()));

        // The same values as the game's own Black Division waves on the dark Labs map.
        var squad = new BossLocationSpawn
        {
            BossName = Role,
            BossChance = 100f,
            BossZone = zones,
            BossPlayer = false,
            BossDifficult = "hard",
            BossEscortType = Role,
            BossEscortDifficult = "hard",
            BossEscortAmount = "2,3",
            Time = -1f,
            Delay = 0f,
            TriggerId = "",
            TriggerName = "",
            IgnoreMaxBots = true,
            ForceSpawn = true, // as Customs' own PMC squads have
            DependKarma = false,
        };

        var extended = new Il2CppReferenceArray<BossLocationSpawn>(waves.Length + 1);
        for (var i = 0; i < waves.Length; i++)
        {
            extended[i] = waves[i];
        }

        extended[waves.Length] = squad;
        Plugin.Log.LogInfo($"{map}: Black Division squad added, zones {zones}");
        return extended;
    }
}

/// <summary>
/// Who fights whom is set per map, and of the maps we add a squad to only Labs has rules for this role. While a squad is forced, every bot group
/// gets the map's rules with the Labs ones for Black Division added. The map's own rules are not changed.
/// </summary>
internal class BlackDivisionHostilityPatch : ModulePatch
{
    private static bool _failed;
    private static IntPtr _source;
    private static Il2CppReferenceArray<AdditionalHostilitySettings> _extended;

    protected override MethodBase GetTargetMethod() => AccessTools.Constructor(typeof(BotGroupHostility), new[]
    {
        typeof(BotsGroup), typeof(BotOwner), typeof(Il2CppReferenceArray<AdditionalHostilitySettings>), typeof(BotsController),
    });

    internal static void Reset()
    {
        _failed = false;
        _source = IntPtr.Zero;
        _extended = null;
    }

    [PatchPrefix]
    private static void Prefix(ref Il2CppReferenceArray<AdditionalHostilitySettings> __2)
    {
        if (!BlackDivision.Active || _failed)
        {
            return;
        }

        try
        {
            // Low level Ground Zero has no rules at all.
            var source = __2?.Pointer ?? IntPtr.Zero;
            if (_extended == null || _source != source)
            {
                _extended = Extend(__2);
                _source = source;
                Plugin.Log.LogInfo("Black Division hostility rules added for this raid.");
            }

            __2 = _extended;
        }
        catch (Exception ex)
        {
            _failed = true; // once is enough, their own defaults still make them hostile to PMCs
            Plugin.Log.LogError("Adding the Black Division hostility rules failed: " + ex);
        }
    }

    private static Il2CppReferenceArray<AdditionalHostilitySettings> Extend(Il2CppReferenceArray<AdditionalHostilitySettings> rules)
    {
        if (rules != null && rules.Any(rule => rule != null && rule.BotRole == WildSpawnType.pmcBotBlackDiv))
        {
            return rules;
        }

        var result = new List<AdditionalHostilitySettings>();
        foreach (var rule in rules ?? new Il2CppReferenceArray<AdditionalHostilitySettings>(0))
        {
            if (rule == null)
            {
                continue;
            }

            switch (rule.BotRole)
            {
                case WildSpawnType.pmcBEAR or WildSpawnType.pmcUSEC:
                    var pmc = Copy(rule);
                    pmc.AlwaysEnemies = With(rule.AlwaysEnemies);
                    result.Add(pmc);
                    break;
                case WildSpawnType.assault or WildSpawnType.assaultGroup:
                    var scav = Copy(rule);
                    scav.Neutral = With(rule.Neutral);
                    result.Add(scav);
                    break;
                default:
                    result.Add(rule);
                    break;
            }
        }

        result.Add(new AdditionalHostilitySettings
        {
            BotRole = WildSpawnType.pmcBotBlackDiv,
            AlwaysEnemies = new[] { WildSpawnType.pmcBEAR, WildSpawnType.pmcUSEC },
            AlwaysFriends = new[]
            {
                WildSpawnType.bossBullyBlackDiv, WildSpawnType.followerBullyBlackDiv, WildSpawnType.pmcBotBlackDiv,
                WildSpawnType.bossWedge, WildSpawnType.peacefullZryachiyEvent, WildSpawnType.ravangeZryachiyEvent,
                WildSpawnType.gifter, WildSpawnType.bossZryachiy, WildSpawnType.followerZryachiy,
            },
            Warn = new[]
            {
                WildSpawnType.bossKilla, WildSpawnType.marksman, WildSpawnType.bossBoar, WildSpawnType.bossBully,
                WildSpawnType.bossGluhar, WildSpawnType.bossKnight, WildSpawnType.bossKojaniy, WildSpawnType.bossKolontay,
                WildSpawnType.bossPartisan, WildSpawnType.bossSanitar, WildSpawnType.bossTagilla,
                WildSpawnType.followerGluharSecurity, WildSpawnType.exUsec, WildSpawnType.followerBigPipe,
                WildSpawnType.followerBirdEye, WildSpawnType.followerBully, WildSpawnType.followerBoar,
                WildSpawnType.assault, WildSpawnType.assaultGroup,
            },
            Neutral = new[] { WildSpawnType.sectantPriest, WildSpawnType.sectantWarrior, WildSpawnType.sentry },
            SavagePlayerBehaviour = EWarnBehaviour.AlwaysEnemies,
        });
        return result.ToArray();
    }

    private static Il2CppStructArray<WildSpawnType> With(Il2CppStructArray<WildSpawnType> roles)
    {
        var list = roles == null ? new List<WildSpawnType>() : roles.ToList();
        list.Add(WildSpawnType.pmcBotBlackDiv);
        return list.ToArray();
    }

    private static AdditionalHostilitySettings Copy(AdditionalHostilitySettings rule) => new()
    {
        BotRole = rule.BotRole,
        AlwaysEnemies = rule.AlwaysEnemies,
        ChancedEnemies = rule.ChancedEnemies,
        Warn = rule.Warn,
        Neutral = rule.Neutral,
        AlwaysFriends = rule.AlwaysFriends,
        SavagePlayerBehaviour = rule.SavagePlayerBehaviour,
        SavageEnemyChance = rule.SavageEnemyChance,
        BearPlayerBehaviour = rule.BearPlayerBehaviour,
        BearEnemyChance = rule.BearEnemyChance,
        UsecPlayerBehaviour = rule.UsecPlayerBehaviour,
        UsecEnemyChance = rule.UsecEnemyChance,
    };
}
