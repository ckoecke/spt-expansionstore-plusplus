using HarmonyLib;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Game;
using SPTarkov.Server.Core.Models.Spt.Servers;
using SPTarkov.Server.Core.Services.Commerce;

namespace ExpansionStorePlusPlus;

/// <summary>
///     The built-in shop has no way to add a new kind of reward, so these patches hand this mod's offers
///     to <see cref="ExtraShopService" />. Every other offer runs the shop's own code.
/// </summary>
internal static class ShopPatches
{
    private static ExtraShopService _shop = default!;

    public static void Enable(ExtraShopService shop)
    {
        _shop = shop;
        var harmony = new Harmony("com.goldini50.expansionstoreplusplus");
        Patch(harmony, nameof(TarcoinStoreService.IsDeliverable), nameof(IsDeliverable));
        Patch(harmony, nameof(TarcoinStoreService.TryPurchaseAsync), nameof(TryPurchase));
        Patch(harmony, nameof(TarcoinStoreService.SignPurchaseAsync), nameof(SignPurchase));
        Patch(harmony, nameof(TarcoinStoreService.HasPurchased), nameof(HasPurchased));

        var globals =
            AccessTools.DeclaredMethod(typeof(DataCallbacks), nameof(DataCallbacks.GetGlobals))
            ?? throw new MissingMethodException("this SPT version has no GetGlobals");
        harmony.Patch(globals, prefix: new HarmonyMethod(typeof(ShopPatches), nameof(GetGlobals)));
    }

    private static void Patch(Harmony harmony, string method, string prefix)
    {
        var target =
            AccessTools.DeclaredMethod(typeof(TarcoinStoreService), method)
            ?? throw new MissingMethodException($"this SPT version has no {method} in its shop");
        harmony.Patch(target, prefix: new HarmonyMethod(typeof(ShopPatches), prefix));
    }

    private static bool IsDeliverable(ShopOffer offer, ref bool __result)
    {
        if (!_shop.Sells(offer.Id.ToString()))
        {
            return true;
        }

        __result = true;
        return false;
    }

    private static bool HasPurchased(MongoId sessionId, ShopOffer offer, ref bool __result)
    {
        if (!_shop.Sells(offer.Id.ToString()))
        {
            return true;
        }

        __result = _shop.OwnsTrunk(sessionId, offer.Id.ToString()) || _shop.OwnsEdition(sessionId, offer.Id.ToString());
        return false;
    }

    // Players who bought the bigger trunk get their own copy of the settings that hold its size
    private static bool GetGlobals(MongoId sessionID, ref ValueTask<StreamedJsonBody> __result)
    {
        if (_shop.GlobalsFor(sessionID) is not { } globals)
        {
            return true;
        }

        __result = new ValueTask<StreamedJsonBody>(globals);
        return false;
    }

    private static bool TryPurchase(
        MongoId sessionId,
        string offerId,
        int count,
        CancellationToken cancellationToken,
        ref Task<ShopPurchaseReceipt> __result
    )
    {
        if (!_shop.Sells(offerId))
        {
            return true;
        }

        __result = _shop.PurchaseAsync(sessionId, offerId, count, cancellationToken);
        return false;
    }

    private static bool SignPurchase(MongoId sessionId, string? transactionId, ref Task<bool> __result)
    {
        if (!_shop.IsUnsigned(transactionId))
        {
            return true;
        }

        __result = _shop.SignAsync(sessionId, transactionId!);
        return false;
    }
}
