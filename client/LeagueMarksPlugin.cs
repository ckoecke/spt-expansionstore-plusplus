using System;
using System.Collections.Generic;
using System.Text.Json;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using EFT.UI;
using HarmonyLib;
using SPTushonka.Common.Http;

namespace ExpansionStorePlusPlus.Client;

/// <summary>
/// Shows league rewards bought in the shop as received in the league screen. The game itself only marks whole
/// ranks, up to the highest one the player reached, and SPT has no ranks to reach.
/// </summary>
[BepInPlugin("com.goldini50.expansionstoreplusplus", "Goldini50-ExpansionStorePlusPlus", "1.0.0")]
public sealed class LeagueMarksPlugin : BasePlugin
{
    private static readonly HashSet<string> Received = [];
    private static ManualLogSource _log = null!;

    public override void Load()
    {
        _log = Log;

        try
        {
            var harmony = new Harmony("com.goldini50.expansionstoreplusplus");
            harmony.Patch(
                AccessTools.DeclaredMethod(typeof(SeasonsRanksTab), nameof(SeasonsRanksTab.Show)),
                prefix: new HarmonyMethod(typeof(LeagueMarksPlugin), nameof(BeforeShow))
            );
            harmony.Patch(
                AccessTools.DeclaredMethod(typeof(SeasonsRanksTab), nameof(SeasonsRanksTab.RankSelectedHandler)),
                prefix: new HarmonyMethod(typeof(LeagueMarksPlugin), nameof(BeforeRankSelected)),
                postfix: new HarmonyMethod(typeof(LeagueMarksPlugin), nameof(AfterRankSelected))
            );
        }
        catch (Exception ex)
        {
            Log.LogError($"League rewards will not be marked: {ex.Message}");
        }
    }

    // Asked again every time the screen opens, so a purchase shows without a restart
    private static void BeforeShow()
    {
        try
        {
            var ids = JsonSerializer.Deserialize<string[]>(RequestHandler.GetJson("/expansionstoreplusplus/league")) ?? [];
            Received.Clear();
            Received.UnionWith(ids);
        }
        catch (Exception ex)
        {
            _log.LogWarning($"Could not ask the server for bought league rewards: {ex.Message}");
        }
    }

    private static void BeforeRankSelected(SeasonsRanksTab __instance, int rank)
    {
        try
        {
            foreach (var reward in RewardsOf(__instance, rank))
            {
                if (Received.Contains(reward.Id.ToString()))
                {
                    reward._Claimed_k__BackingField = true;
                    reward._Locked_k__BackingField = false;
                }
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning($"Could not mark the league rewards: {ex.Message}");
        }
    }

    // The line below the rewards speaks for the whole rank
    private static void AfterRankSelected(SeasonsRanksTab __instance, int rank)
    {
        try
        {
            var rewards = RewardsOf(__instance, rank);
            if (rewards.Count > 0 && rewards.TrueForAll(reward => reward.Claimed))
            {
                __instance._rewardsClaimedObject.SetActive(true);
                __instance._rewardsNotClaimedObject.SetActive(false);
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning($"Could not mark the league rank: {ex.Message}");
        }
    }

    /// <summary>Rewards of a rank as the screen holds them. Ranks count from 1.</summary>
    private static List<SeasonRankReward> RewardsOf(SeasonsRanksTab tab, int rank)
    {
        var rewards = new List<SeasonRankReward>();
        var ranks = tab._rewardsData;
        if (ranks is null || rank < 1 || rank > ranks.Count)
        {
            return rewards;
        }

        var row = ranks[rank - 1];
        for (var i = 0; i < row.Count; i++)
        {
            rewards.Add(row[i]);
        }

        return rewards;
    }
}
