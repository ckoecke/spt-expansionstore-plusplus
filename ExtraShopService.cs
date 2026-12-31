using System.Collections.Concurrent;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Game;
using SPTarkov.Server.Core.Models.Eft.Ws;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Servers;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;

namespace ExpansionStorePlusPlus;

/// <summary>Sells Fence reputation, bigger BTR trunks, skill levels and game editions for TarCoins, following the steps of the shop's own purchase.</summary>
[Injectable(InjectionType.Singleton)]
public sealed class ExtraShopService(
    ISptLogger<ExtraShopService> logger,
    SaveServer saveServer,
    TarcoinStoreService store,
    TraderHelper traderHelper,
    NotificationSendHelper notifications,
    TraderConfig traderConfig,
    GlobalTable globals,
    HttpResponseUtil http,
    GameEditions editions
)
{
    private sealed record Unsigned(MongoId SessionId, string OfferId);

    private readonly Dictionary<string, FenceOfferConfig> _offers = [];
    private readonly Dictionary<string, BtrTrunkConfig> _trunks = [];
    private readonly Dictionary<string, SkillConfig> _skills = [];
    private readonly Dictionary<string, EditionConfig> _editions = [];
    private readonly List<LeagueReward> _league = [];
    private readonly ConcurrentDictionary<string, Unsigned> _unsigned = new();
    private readonly Lock _purchaseLock = new();

    /// <summary>SPT cuts Fence's reputation back to this limit after every raid, so more must not be sold.</summary>
    public double MaxStanding => traderConfig.Fence.PlayerRepMax;

    public string Localise(string? key, string language)
    {
        return store.Localise(key, language);
    }

    public void Register(string offerId, FenceOfferConfig offer)
    {
        _offers[offerId] = offer;
    }

    public bool Sells(string? offerId)
    {
        return offerId is not null
            && (_offers.ContainsKey(offerId) || _trunks.ContainsKey(offerId) || _skills.ContainsKey(offerId) || _editions.ContainsKey(offerId));
    }

    public void RegisterSkill(string offerId, SkillConfig skill)
    {
        _skills[offerId] = skill;
    }

    public void RegisterEdition(string offerId, EditionConfig edition)
    {
        _editions[offerId] = edition;
    }

    public void RegisterLeague(IEnumerable<LeagueReward> rewards)
    {
        _league.AddRange(rewards);
    }

    /// <summary>Entries of the league screen the player bought here or unlocked some other way.</summary>
    public List<string> ReceivedLeagueRewards(MongoId sessionId)
    {
        var profile = saveServer.GetProfile(sessionId);

        return _league
            .Where(reward =>
                profile?.PurchasedShopOffers?.Contains(reward.OfferId) == true
                || (reward.CustomizationType is not null && profile?.CustomisationUnlocks?.Exists(unlock => unlock.Id.ToString() == reward.Id) == true)
            )
            .SelectMany(reward => reward.EntryIds)
            .ToList();
    }

    public void RegisterTrunk(string offerId, BtrTrunkConfig trunk)
    {
        _trunks[offerId] = trunk;
    }

    /// <summary>The purchases are kept in the shop's own list in the profile.</summary>
    private List<BtrTrunkConfig> OwnedTrunks(MongoId sessionId)
    {
        var purchased = sessionId.IsEmpty || !saveServer.ProfileExists(sessionId) ? null : saveServer.GetProfile(sessionId).PurchasedShopOffers;

        return purchased is null ? [] : _trunks.Where(trunk => purchased.Contains(trunk.Key)).Select(trunk => trunk.Value).ToList();
    }

    /// <summary>A bigger trunk counts for the smaller ones too, so nobody pays for one that changes nothing.</summary>
    public bool OwnsTrunk(MongoId sessionId, string offerId)
    {
        return _trunks.TryGetValue(offerId, out var trunk) && OwnedTrunks(sessionId).Any(owned => owned.Covers(trunk));
    }

    /// <summary>An edition includes the smaller ones. Read from the profile, so one picked in the launcher counts too.</summary>
    public bool OwnsEdition(MongoId sessionId, string offerId)
    {
        return _editions.TryGetValue(offerId, out var edition) && editions.Current(sessionId) >= edition.Edition;
    }

    /// <summary>
    ///     The game reads the trunk size from the global settings, by Fence reputation. Builds a copy with
    ///     the bought size, so other profiles on the server keep the normal one.
    /// </summary>
    /// <returns>Null when the player has the normal trunk</returns>
    public StreamedJsonBody? GlobalsFor(MongoId sessionId)
    {
        var owned = OwnedTrunks(sessionId);
        if (owned.Count == 0)
        {
            return null;
        }

        var columns = owned.Max(trunk => trunk.Columns);
        var rows = owned.Max(trunk => trunk.Rows);
        var fence = globals.Configuration.FenceSettings;
        var levels = fence.Levels.ToDictionary(
            level => level.Key,
            level =>
            {
                var size = level.Value.DeliveryGridSize;
                return level.Value with { DeliveryGridSize = new Vector3(Math.Max(size.X, columns), Math.Max(size.Y, rows), size.Z) };
            }
        );

        return http.GetStreamedBody(
            globals with
            {
                Configuration = globals.Configuration with { FenceSettings = fence with { Levels = levels } },
            }
        );
    }

    public async Task<ShopPurchaseReceipt> PurchaseAsync(MongoId sessionId, string offerId, int count, CancellationToken cancellationToken)
    {
        var quantity = Math.Max(1, count);

        lock (_purchaseLock)
        {
            var outcome =
                _trunks.TryGetValue(offerId, out var trunk) ? ApplyTrunk(sessionId, offerId, trunk)
                : _skills.TryGetValue(offerId, out var skill) ? ApplySkill(sessionId, skill, quantity)
                : _editions.TryGetValue(offerId, out var edition) ? ApplyEdition(sessionId, offerId, edition)
                : ApplyReputation(sessionId, _offers[offerId], quantity);
            if (outcome != ShopPurchaseOutcome.Success)
            {
                logger.Warning($"[Expansion Store++] Purchase of {offerId} x{quantity} refused: {outcome}");
                return new ShopPurchaseReceipt(outcome);
            }
        }

        await saveServer.SaveProfileAsync(sessionId, cancellationToken);

        // Like the shop itself, tell the game only once it signed the purchase, or after 30 seconds
        var transactionId = new MongoId().ToString();
        _unsigned[transactionId] = new Unsigned(sessionId, offerId);
        _ = SignLaterAsync(sessionId, transactionId);

        return new ShopPurchaseReceipt(ShopPurchaseOutcome.Success, transactionId);
    }

    private ShopPurchaseOutcome ApplyTrunk(MongoId sessionId, string offerId, BtrTrunkConfig trunk)
    {
        var profile = saveServer.GetProfile(sessionId);
        if (profile?.CharacterData?.PmcData is null)
        {
            return ShopPurchaseOutcome.NotDeliverable;
        }

        if (OwnsTrunk(sessionId, offerId))
        {
            return ShopPurchaseOutcome.PurchaseLimitExceeded;
        }

        if (!store.TrySpend(sessionId, trunk.Price))
        {
            return ShopPurchaseOutcome.InsufficientBalance;
        }

        profile.PurchasedShopOffers ??= [];
        profile.PurchasedShopOffers.Add(offerId);

        return ShopPurchaseOutcome.Success;
    }

    private ShopPurchaseOutcome ApplyEdition(MongoId sessionId, string offerId, EditionConfig config)
    {
        if (OwnsEdition(sessionId, offerId))
        {
            return ShopPurchaseOutcome.PurchaseLimitExceeded;
        }

        if (editions.Plan(sessionId, config.Edition) is not { } plan)
        {
            return ShopPurchaseOutcome.NotDeliverable;
        }

        if (!store.TrySpend(sessionId, config.Price))
        {
            return ShopPurchaseOutcome.InsufficientBalance;
        }

        editions.Upgrade(sessionId, config.Edition, plan, $"Purchased: {store.Localise($"offer.{offerId}.name")}");

        return ShopPurchaseOutcome.Success;
    }

    private CommonSkill? FindSkill(MongoId sessionId, SkillTypes type)
    {
        return saveServer.GetProfile(sessionId)?.CharacterData?.PmcData?.Skills?.Common?.FirstOrDefault(skill => skill.Id == type);
    }

    private ShopPurchaseOutcome ApplySkill(MongoId sessionId, SkillConfig config, int quantity)
    {
        const double pointsPerLevel = 100;

        var skill = FindSkill(sessionId, config.Skill);
        if (skill is null)
        {
            return ShopPurchaseOutcome.NotDeliverable;
        }

        // Every copy has to add something below the highest level
        var points = pointsPerLevel * config.Levels;
        if (skill.Progress + points * (quantity - 1) >= CommonSkill.MaxSkillProgress)
        {
            return ShopPurchaseOutcome.PurchaseLimitExceeded;
        }

        var cost = (long)config.Price * quantity;
        if (cost > int.MaxValue || !store.TrySpend(sessionId, (int)cost))
        {
            return ShopPurchaseOutcome.InsufficientBalance;
        }

        skill.Progress = Math.Min(CommonSkill.MaxSkillProgress, skill.Progress + points * quantity);
        skill.LastAccess = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        return ShopPurchaseOutcome.Success;
    }

    private ShopPurchaseOutcome ApplyReputation(MongoId sessionId, FenceOfferConfig offer, int quantity)
    {
        var characters = saveServer.GetProfile(sessionId)?.CharacterData;
        if (
            characters?.PmcData?.TradersInfo?.TryGetValue(Traders.FENCE, out var fence) != true
            || characters.ScavData?.TradersInfo?.ContainsKey(Traders.FENCE) != true
        )
        {
            return ShopPurchaseOutcome.NotDeliverable;
        }

        // Every copy has to add something, and less than one point may be lost to the cap
        var standing = fence!.Standing ?? 0;
        if (standing + offer.Reputation * (quantity - 1) >= MaxStanding || standing + offer.Reputation * quantity >= MaxStanding + 1)
        {
            return ShopPurchaseOutcome.PurchaseLimitExceeded;
        }

        var cost = (long)offer.Price * quantity;
        if (cost > int.MaxValue || !store.TrySpend(sessionId, (int)cost))
        {
            return ShopPurchaseOutcome.InsufficientBalance;
        }

        var target = Math.Round(Math.Min(MaxStanding, standing + offer.Reputation * quantity), 4);
        traderHelper.AddStandingToTrader(sessionId, Traders.FENCE, target - standing);

        return ShopPurchaseOutcome.Success;
    }

    public bool IsUnsigned(string? transactionId)
    {
        return transactionId is not null && _unsigned.ContainsKey(transactionId);
    }

    public async Task<bool> SignAsync(MongoId sessionId, string transactionId)
    {
        if (
            !_unsigned.TryGetValue(transactionId, out var purchase)
            || !Equals(purchase.SessionId, sessionId)
            || !_unsigned.TryRemove(transactionId, out _)
        )
        {
            return false;
        }

        var pmc = saveServer.GetProfile(sessionId).CharacterData!.PmcData!;

        if (_offers.ContainsKey(purchase.OfferId))
        {
            // Sets the reputation in the running game, so no restart is needed
            await SendAsync(
                sessionId,
                new WsProfileChangeEvent
                {
                    EventType = NotificationEventType.TraderStanding,
                    Changes = new Dictionary<string, double?> { { Traders.FENCE.ToString(), pmc.TradersInfo![Traders.FENCE].Standing } },
                }
            );
        }

        if (_skills.TryGetValue(purchase.OfferId, out var config) && FindSkill(sessionId, config.Skill) is { } skill)
        {
            await SendAsync(
                sessionId,
                new WsProfileChangeEvent
                {
                    EventType = NotificationEventType.SkillPoints,
                    Changes = new Dictionary<string, double?> { { config.Skill.ToString(), skill.Progress } },
                }
            );
        }

        await SendAsync(
            sessionId,
            new WsExpansionsOffer { EventType = NotificationEventType.UpdateAccountOfferPurchased, OfferId = purchase.OfferId }
        );
        await SendAsync(
            sessionId,
            new WsExpansionsBalance { EventType = NotificationEventType.UpdateAccountTarcoinBalance, Balance = store.GetBalance(sessionId) }
        );

        if (_editions.TryGetValue(purchase.OfferId, out var upgraded))
        {
            // The game's own message for this: it asks the player to confirm, then connects again with the new profile
            await SendAsync(
                sessionId,
                new WsExpansionsGameEditionUpgrade
                {
                    EventType = NotificationEventType.GameEditionUpgrade,
                    EditionName = GameEditions.GameVersion(upgraded.Edition),
                }
            );
        }

        return true;
    }

    private async Task SignLaterAsync(MongoId sessionId, string transactionId)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30));
            await SignAsync(sessionId, transactionId);
        }
        catch (Exception ex)
        {
            logger.Error($"[Expansion Store++] Could not notify the game about a purchase: {ex.Message}");
        }
    }

    private Task SendAsync(MongoId sessionId, WsNotificationEvent notification)
    {
        notification.EventIdentifier = new MongoId();
        return notifications.SendMessageAsync(sessionId, notification);
    }
}
