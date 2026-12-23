using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Utils;

namespace ExpansionStorePlusPlus;

/// <summary>Tells the client plugin which league rewards the player already has.</summary>
[Injectable]
public sealed class LeagueRouter(JsonUtil jsonUtil, HttpResponseUtil httpResponseUtil, ExtraShopService shop)
    : StaticRouter(
        jsonUtil,
        [
            new RouteAction<EmptyRequestData>(
                "/expansionstoreplusplus/league",
                (url, info, sessionId, output, cancellationToken) =>
                    new ValueTask<string>(httpResponseUtil.NoBody(shop.ReceivedLeagueRewards(sessionId)))
            ),
        ]
    );
