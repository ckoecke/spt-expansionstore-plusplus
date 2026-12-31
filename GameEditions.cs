using System.Text.Json.Serialization;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils.Cloners;

namespace ExpansionStorePlusPlus;

/// <summary>The game editions, each including the ones before it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GameEdition
{
    Standard,
    LeftBehind,
    PrepareForEscape,
    EdgeOfDarkness,
    Unheard,
}

/// <summary>
///     Turns a profile into a bigger game edition. Everything comes from SPT's own starting profiles: the player
///     gets the difference between the profile of the current edition and the one of the new edition.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class GameEditions(
    ISptLogger<GameEditions> logger,
    SaveServer saveServer,
    TemplateTable templates,
    HideoutTable hideout,
    GlobalTable globals,
    ProfileHelper profileHelper,
    TraderHelper traderHelper,
    ItemHelper itemHelper,
    MailSendService mail,
    TraderConfig traderConfig,
    ICloner cloner
)
{
    private const string PocketsSlot = "Pockets";
    private const string SecureContainerSlot = "SecuredContainer";
    private const long MailLifetimeSeconds = 31536000;

    /// <summary>Name of the starting profile and the id the game knows the edition by.</summary>
    private static readonly Dictionary<GameEdition, (string Profile, string GameVersion)> Names = new()
    {
        [GameEdition.Standard] = ("Standard", "standard"),
        [GameEdition.LeftBehind] = ("Left Behind", "left_behind"),
        [GameEdition.PrepareForEscape] = ("Prepare To Escape", "prepare_for_escape"),
        [GameEdition.EdgeOfDarkness] = ("Edge Of Darkness", "edge_of_darkness"),
        [GameEdition.Unheard] = ("Unheard", "unheard_edition"),
    };

    /// <summary>The id is also the key of the edition's name in the game's texts.</summary>
    public static string GameVersion(GameEdition edition)
    {
        return Names[edition].GameVersion;
    }

    public bool Exists(GameEdition edition)
    {
        return templates.Profiles.ContainsKey(Names[edition].Profile);
    }

    /// <summary>The edition of the player's PMC, null before there is one.</summary>
    public GameEdition? Current(MongoId sessionId)
    {
        if (sessionId.IsEmpty || !saveServer.ProfileExists(sessionId))
        {
            return null;
        }

        return saveServer.GetProfile(sessionId).CharacterData?.PmcData?.Info?.GameVersion switch
        {
            null => null,
            "left_behind" => GameEdition.LeftBehind,
            "prepare_for_escape" => GameEdition.PrepareForEscape,
            "edge_of_darkness" => GameEdition.EdgeOfDarkness,
            "unheard_edition" or "eod_tue_edition" or "unheard_steam_edition" => GameEdition.Unheard,
            _ => GameEdition.Standard,
        };
    }

    public int ExperienceBonus(GameEdition edition)
    {
        var bonus = globals.Configuration.Exp.ExperienceByGameEditionMultiplier.FirstOrDefault(entry => entry.GameEdition == GameVersion(edition));

        return (int)Math.Round(bonus?.SelfExpMultiplier ?? 0);
    }

    public int StashRows(GameEdition edition)
    {
        var inventory = templates.Profiles[Names[edition].Profile].Usec?.Character?.Inventory;
        var stash = inventory?.Items?.FirstOrDefault(item => item.Id == inventory.Stash);

        return stash is null ? 0 : Grids(stash.Template).Sum(grid => grid.Rows);
    }

    /// <summary>The starting profiles of the current and the new edition, null when this profile can't be upgraded.</summary>
    public (TemplateSide From, TemplateSide To)? Plan(MongoId sessionId, GameEdition edition)
    {
        var profile = saveServer.GetProfile(sessionId);
        var pmc = profile?.CharacterData?.PmcData;
        if (
            pmc?.Info?.Side is null
            || pmc.Inventory?.Items is null
            || pmc.Inventory.Items.All(item => item.Id != pmc.Inventory.Stash)
            || pmc.Bonuses is null
            || pmc.Hideout?.Areas is null
            || pmc.Skills?.Common is null
            || pmc.TradersInfo is null
            || profile!.ProfileInfo is null
            || Current(sessionId) is not { } current
            || !Exists(current)
            || !Exists(edition)
        )
        {
            return null;
        }

        var from = profileHelper.GetProfileTemplateForSide(Names[current].Profile, pmc.Info.Side);
        var to = profileHelper.GetProfileTemplateForSide(Names[edition].Profile, pmc.Info.Side);

        return from?.Character?.Inventory?.Items is null || to?.Character?.Inventory?.Items is null ? null : (from, to);
    }

    /// <summary>Apply an upgrade found by <see cref="Plan" />. The game has to load the profile again afterwards.</summary>
    public void Upgrade(MongoId sessionId, GameEdition edition, (TemplateSide From, TemplateSide To) plan, string mailText)
    {
        var profile = saveServer.GetProfile(sessionId);
        var pmc = profile.CharacterData!.PmcData!;
        var from = plan.From.Character!;
        var to = plan.To.Character!;
        var mailed = NewItems(from, to);

        SetEdition(profile, pmc, edition, from, to);
        UpgradeStash(pmc, to);
        BuildAreas(pmc, to);
        AddBonuses(pmc, to);
        UpgradePockets(pmc, to);
        if (UpgradeSecureContainer(pmc, to) is { } container)
        {
            mailed.Insert(0, container);
        }

        RaiseSkills(pmc, from, to);
        RaiseStandings(sessionId, pmc, plan.From.Trader, plan.To.Trader);
        AddLooks(profile, plan.To);
        foreach (var (template, examined) in to.Encyclopedia ?? [])
        {
            pmc.Encyclopedia?.TryAdd(template, examined);
        }

        if (mailed.Count > 0)
        {
            mail.SendSystemMessageToPlayer(sessionId, mailText, mailed, MailLifetimeSeconds);
        }

        logger.Info($"[Expansion Store++] Upgraded {pmc.Info!.Nickname} to {Names[edition].Profile}");
    }

    private static void SetEdition(SptProfile profile, PmcData pmc, GameEdition edition, PmcData from, PmcData to)
    {
        // SPT starts a wiped profile, and the traders it adds later, from the edition set here
        profile.ProfileInfo!.Edition = Names[edition].Profile;

        foreach (var info in new[] { pmc.Info, profile.CharacterData!.ScavData?.Info })
        {
            if (info is null)
            {
                continue;
            }

            info.GameVersion = GameVersion(edition);
            info.MemberCategory = (info.MemberCategory ?? MemberCategory.Default) | (to.Info?.MemberCategory ?? MemberCategory.Default);
            info.SelectedMemberCategory = to.Info?.SelectedMemberCategory ?? info.SelectedMemberCategory;
        }

        // Keep a dogtag the player picked
        if (pmc.Customization is not null && pmc.Customization.DogTag == from.Customization?.DogTag)
        {
            pmc.Customization.DogTag = to.Customization?.DogTag;
        }
    }

    private void UpgradeStash(PmcData pmc, PmcData to)
    {
        var stash = pmc.Inventory!.Items!.First(item => item.Id == pmc.Inventory.Stash);
        var bigger = to.Inventory!.Items!.FirstOrDefault(item => item.Id == to.Inventory.Stash);
        if (bigger is not null && Cells(bigger.Template) > Cells(stash.Template))
        {
            stash.Template = bigger.Template;
        }
    }

    /// <summary>Raises the stash, and builds the Cultist Circle that comes with Unheard.</summary>
    private void BuildAreas(PmcData pmc, PmcData to)
    {
        foreach (var target in to.Hideout?.Areas ?? [])
        {
            var area = pmc.Hideout!.Areas!.FirstOrDefault(entry => entry.Type == target.Type);
            if (area is null || !(target.Level > (area.Level ?? 0)))
            {
                continue;
            }

            area.Level = target.Level;
            area.Constructing = false;
            area.CompleteTime = 0;

            // An area with a container keeps it as an item of the profile, like after building it in the hideout
            var known = hideout.Areas.FirstOrDefault(entry => entry.Type == target.Type);
            if (known?.Stages?.TryGetValue(target.Level.ToString()!, out var stage) != true || stage!.Container.IsEmpty)
            {
                continue;
            }

            pmc.Inventory!.HideoutAreaStashes ??= [];
            pmc.Inventory.HideoutAreaStashes.TryAdd(((int)target.Type).ToString(), known.Id);
            if (pmc.Inventory.Items!.FirstOrDefault(item => item.Id == known.Id) is { } container)
            {
                container.Template = stage.Container;
            }
            else
            {
                pmc.Inventory.Items!.Add(new Item { Id = known.Id, Template = stage.Container });
            }
        }
    }

    private void AddBonuses(PmcData pmc, PmcData to)
    {
        foreach (var bonus in to.Bonuses ?? [])
        {
            var owned = pmc.Bonuses!.Any(entry => entry.Id == bonus.Id || (bonus.TemplateId is not null && entry.TemplateId == bonus.TemplateId));
            if (!owned)
            {
                pmc.Bonuses!.Add(cloner.Clone(bonus)!);
            }
        }
    }

    /// <summary>There is one more set of pockets for every mannequin, so replace them all.</summary>
    private void UpgradePockets(PmcData pmc, PmcData to)
    {
        var bigger = to.Inventory!.Items!.FirstOrDefault(item => item.SlotId == PocketsSlot);
        foreach (var pockets in pmc.Inventory!.Items!.Where(item => item.SlotId == PocketsSlot))
        {
            if (bigger is not null && Cells(bigger.Template) > Cells(pockets.Template))
            {
                pockets.Template = bigger.Template;
            }
        }
    }

    /// <summary>
    ///     Replace the worn secure container, with everything in it. One the content might not fit into
    ///     comes by mail, and nobody loses a container that is at least as big.
    /// </summary>
    /// <returns>The container to send, null when there is none</returns>
    private Item? UpgradeSecureContainer(PmcData pmc, PmcData to)
    {
        var bigger = to.Inventory!.Items!.FirstOrDefault(item => item.SlotId == SecureContainerSlot);
        if (bigger is null)
        {
            return null;
        }

        var worn = pmc.Inventory!.Items!.FirstOrDefault(item => item.SlotId == SecureContainerSlot && item.ParentId == pmc.Inventory.Equipment?.ToString());
        if (worn is not null && Cells(worn.Template) >= Cells(bigger.Template))
        {
            return null;
        }

        var before = worn is null ? [] : Grids(worn.Template);
        var after = Grids(bigger.Template);
        if (worn is not null && before.Count == 1 && after.Count == 1 && before[0].Columns <= after[0].Columns && before[0].Rows <= after[0].Rows)
        {
            worn.Template = bigger.Template;
            return null;
        }

        return new Item { Id = new MongoId(), Template = bigger.Template };
    }

    private static void RaiseSkills(PmcData pmc, PmcData from, PmcData to)
    {
        foreach (var target in to.Skills?.Common ?? [])
        {
            var gained = target.Progress - (from.Skills?.Common?.FirstOrDefault(entry => entry.Id == target.Id)?.Progress ?? 0);
            var skill = pmc.Skills!.Common.FirstOrDefault(entry => entry.Id == target.Id);
            if (gained > 0 && skill is not null)
            {
                skill.Progress = Math.Min(CommonSkill.MaxSkillProgress, skill.Progress + gained);
                skill.LastAccess = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            }
        }
    }

    private void RaiseStandings(MongoId sessionId, PmcData pmc, ProfileTraderTemplate? from, ProfileTraderTemplate? to)
    {
        var scavFence = saveServer.GetProfile(sessionId).CharacterData!.ScavData?.TradersInfo?.ContainsKey(Traders.FENCE) == true;
        foreach (var (traderId, trader) in pmc.TradersInfo!.ToList())
        {
            var gained = StartingStanding(to, traderId) - StartingStanding(from, traderId);
            if (!(gained > 0) || (traderId == Traders.FENCE && !scavFence))
            {
                continue;
            }

            var standing = trader.Standing ?? 0;
            var target = Math.Round(standing + gained, 4);
            if (traderId == Traders.FENCE)
            {
                target = Math.Max(standing, Math.Min(traderConfig.Fence.PlayerRepMax, target));
            }

            trader.Standing ??= 0;
            traderHelper.AddStandingToTrader(sessionId, traderId, target - standing);
        }
    }

    private static double StartingStanding(ProfileTraderTemplate? template, MongoId traderId)
    {
        return template?.InitialStanding?.GetValueOrDefault(traderId.ToString()) ?? template?.InitialStanding?.GetValueOrDefault("default") ?? 0;
    }

    /// <summary>Dogtags, clothing and the menu background.</summary>
    private static void AddLooks(SptProfile profile, TemplateSide to)
    {
        profile.CustomisationUnlocks ??= [];
        var before = profile.CustomisationUnlocks.Count;
        profile.AddCustomisationUnlocksToProfile();

        // SPT only calls this for new profiles and doesn't look for what is already there
        var known = profile.CustomisationUnlocks.Take(before).Select(unlock => unlock.Id).ToHashSet();
        var added = profile.CustomisationUnlocks.Skip(before).Where(unlock => known.Add(unlock.Id)).ToList();
        profile.CustomisationUnlocks.RemoveRange(before, profile.CustomisationUnlocks.Count - before);
        profile.CustomisationUnlocks.AddRange(added);
        profile.AddSuitsToProfile(to.Suits ?? []);
    }

    /// <summary>The starting equipment of the new edition without what the current one already had.</summary>
    private List<Item> NewItems(PmcData from, PmcData to)
    {
        var old = StartingItems(from).GroupBy(tree => tree[0].Template).ToDictionary(group => group.Key, group => group.ToList());
        var result = new List<Item>();

        foreach (var group in StartingItems(to).GroupBy(tree => tree[0].Template))
        {
            var had = old.GetValueOrDefault(group.Key) ?? [];
            if (itemHelper.IsItemTplStackable(group.Key) == true)
            {
                // Money and ammunition count by amount, however they are stacked
                var amount = group.Sum(tree => Amount(tree[0])) - had.Sum(tree => Amount(tree[0]));
                if (amount > 0)
                {
                    result.AddRange(
                        itemHelper.SplitStack(
                            new Item
                            {
                                Id = new MongoId(),
                                Template = group.Key,
                                Upd = new Upd { StackObjectsCount = amount },
                            }
                        )
                    );
                }

                continue;
            }

            // Leave out the ones built alike first, so a different version of the same weapon is what arrives
            var left = group.ToList();
            var unmatched = 0;
            foreach (var parts in had.Select(Parts))
            {
                var same = left.FindIndex(tree => Parts(tree) == parts);
                if (same >= 0)
                {
                    left.RemoveAt(same);
                }
                else
                {
                    unmatched++;
                }
            }

            foreach (var tree in left.Skip(unmatched))
            {
                var items = cloner.Clone(tree)!;
                items[0].ParentId = null;
                items[0].SlotId = null;
                items[0].Location = null;
                result.AddRange(items);
            }
        }

        return result;
    }

    /// <summary>What lies in the stash and what the PMC wears, each with its parts and content.</summary>
    private static List<List<Item>> StartingItems(PmcData pmc)
    {
        var inventory = pmc.Inventory!;
        string?[] parents = [inventory.Stash?.ToString(), inventory.Equipment?.ToString()];

        return inventory
            .Items!.Where(item =>
                item.ParentId is not null && parents.Contains(item.ParentId) && item.SlotId is not (PocketsSlot or SecureContainerSlot or "Dogtag")
            )
            .Select(item => inventory.Items!.GetItemWithChildren(item.Id))
            .ToList();
    }

    private static double Amount(Item item)
    {
        return item.Upd?.StackObjectsCount ?? 1;
    }

    private static string Parts(List<Item> tree)
    {
        return string.Join(',', tree.Select(item => item.Template.ToString()).Order(StringComparer.Ordinal));
    }

    private int Cells(MongoId template)
    {
        return Grids(template).Sum(grid => grid.Columns * grid.Rows);
    }

    private List<(int Columns, int Rows)> Grids(MongoId template)
    {
        return templates.Items.TryGetValue(template, out var item)
            ? (item.Properties?.Grids ?? []).Select(grid => (grid.Properties?.CellsH ?? 0, grid.Properties?.CellsV ?? 0)).ToList()
            : [];
    }
}
