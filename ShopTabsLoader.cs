using System.Globalization;
using System.Reflection;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Game;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Services.Locales;

namespace ExpansionStorePlusPlus;

/// <summary>Adds the tabs, their cards and pictures to the built-in shop, in memory only.</summary>
[Injectable(TypePriority = OnLoadOrder.PostLoad)]
public sealed class ShopTabsLoader(
    ISptLogger<ShopTabsLoader> logger,
    ShopTable shopTable,
    ImageRouter imageRouter,
    TemplateTable templates,
    LocaleService locales,
    LocaleTable localeTable,
    ExtraShopService shop,
    GameEditions editions
) : IOnLoad
{
    private const string TabId = "fe2ce0000000000000000001";
    private const string PageId = "fe2ce0000000000000000002";
    private const string SkillsTabId = "fe2ce0000000000000000003";
    private const string SkillsPageId = "fe2ce0000000000000000004";
    private const string LeagueTabId = "fe2ce0000000000000000005";
    private const string EditionsTabId = "fe2ce0000000000000000007";
    private const string EditionsPageId = "fe2ce0000000000000000008";

    // The game gives the bas-relief of the last rank the name of the one before it
    private const string ConductorBasRelief = "6a91b64352bb89bd3602742f";

    // Between Hideout (4) and Voice (6), the tabs in the order they are added
    private const int TabOrder = 5;

    private static readonly string ModFolder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!;

    // The game's browser caches pictures hard, so a new version needs new addresses
    private static readonly string ImageBase =
        $"/files/shop/expansionstoreplusplus-{Assembly.GetExecutingAssembly().GetName().Version!.ToString(3).Replace('.', '-')}-";

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var config = ModConfig.Load(Path.Combine(ModFolder, "config.json"));

            // Patch first: without the patches the shop would show cards it can't deliver
            ShopPatches.Enable(shop);
            AddImages();
            AddFenceTab(config);
            if (config.Skills.Count > 0)
            {
                AddSkillsTab(config.Skills);
            }

            var league = config.League.Count > 0 ? AddLeagueTab(config.League) : 0;

            var sold = config.Editions.Where(entry => editions.Exists(entry.Edition)).OrderBy(entry => entry.Edition).ToList();
            if (sold.Count > 0)
            {
                AddEditionsTab(sold);
            }

            AddGameNames();

            logger.Info($"[Expansion Store++] Added the Fence tab with {config.Offers.Count} reputation offer(s), {config.BtrTrunks.Count} BTR trunk(s), {config.Skills.Count} skill(s), {league} league reward(s) and {sold.Count} game edition(s)");
        }
        catch (Exception ex)
        {
            logger.Error($"[Expansion Store++] The tabs were not added: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    /// <summary>The game's own purchase message looks up offers in its global texts, not in those of the shop.</summary>
    private void AddGameNames()
    {
        var offers = shopTable.Content.Offers.Where(offer => offer.Id.ToString().StartsWith("fe2ce0", StringComparison.Ordinal)).ToList();

        foreach (var (language, locale) in localeTable.Global)
        {
            locale.AddTransformer(texts =>
            {
                foreach (var offer in offers)
                {
                    texts![$"bundle.{offer.Id}.name"] = shop.Localise(offer.NameKey, language);
                    texts[$"bundle.{offer.Id}.description"] = shop.Localise(offer.DescriptionKey, language);
                }

                return texts;
            });
        }
    }

    private void AddImages()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(ModFolder, "images")))
        {
            imageRouter.AddRoute(ImageBase + Path.GetFileNameWithoutExtension(file), file);
        }
    }

    private static string Image(string name)
    {
        return $"{ImageBase}{name}{(HasImage(name, ".webp") ? ".webp" : ".png")}";
    }

    private static bool HasImage(string name, string extension)
    {
        return File.Exists(Path.Combine(ModFolder, "images", name + extension));
    }

    /// <summary>Take the wide or square picture when there is none in this shape.</summary>
    private static string Picture(string art, string shape)
    {
        string[] names = [$"{art}-{shape}", $"{art}-wide", $"{art}-square"];

        return Image(names.FirstOrDefault(name => HasImage(name, ".png") || HasImage(name, ".webp")) ?? names[0]);
    }

    private void AddFenceTab(ModConfig config)
    {
        var page = new ShopPage { Id = new MongoId(PageId) };
        var total = config.Offers.Count + config.BtrTrunks.Count;

        for (var i = 0; i < config.Offers.Count; i++)
        {
            // The trunks follow the first card
            AddReputation(page, config.Offers[i], i, Tile(i > 0 ? i + config.BtrTrunks.Count : i, total));
        }

        for (var i = 0; i < config.BtrTrunks.Count; i++)
        {
            AddTrunk(page, config.BtrTrunks[i], i, Tile(i + 1, total));
        }

        AddTab(page, TabId, "Fence", "Fence", "icon");
    }

    private void AddSkillsTab(List<SkillConfig> skills)
    {
        var page = new ShopPage { Id = new MongoId(SkillsPageId) };

        for (var i = 0; i < skills.Count; i++)
        {
            AddSkill(page, skills[i], i, SkillTile(i, skills.Count));
        }

        AddTab(page, SkillsTabId, "Skills", "Fähigkeiten", "skills-icon");
    }

    private void AddEditionsTab(List<EditionConfig> sold)
    {
        var page = new ShopPage { Id = new MongoId(EditionsPageId) };

        for (var i = 0; i < sold.Count; i++)
        {
            // Four cards of the same size, or the usual places when there are fewer
            AddEdition(page, sold[i], sold.Count == 4 ? ("1:2", i % 2 * 2, i / 2) : Tile(i, sold.Count));
        }

        AddTab(page, EditionsTabId, "Game Edition", "Spieledition", "edition-icon");
    }

    private void AddEdition(ShopPage page, EditionConfig config, (string Aspect, int X, int Y) tile)
    {
        var id = $"fe2ce000000000000000004{(int)config.Edition}";
        var text = EditionTexts.All[config.Edition];
        var rows = editions.StashRows(config.Edition);
        var experience = editions.ExperienceBonus(config.Edition);

        SetText($"offer.{id}.name", text.Name, text.NameGerman);
        SetText($"offer.{id}.subtitle", $"10x{rows} stash, {text.Subtitle}", $"Lager 10x{rows}, {text.SubtitleGerman}");
        SetText(
            $"offer.{id}.description",
            $"● Stash size 10x{rows};\n● +{experience}% raid experience;\n{text.Benefits}\n\nYou get everything your current edition doesn't have yet. Weapons, gear and money arrive by mail.\n\n● Bought once. Includes the smaller editions;\n● Your progress stays. The game reconnects after the purchase.",
            $"● Lagergröße 10x{rows};\n● +{experience} % Raid-Erfahrung;\n{text.BenefitsGerman}\n\nDu bekommst alles, was deine aktuelle Edition noch nicht hat. Waffen, Ausrüstung und Geld kommen per Nachricht.\n\n● Einmaliger Kauf. Enthält die kleineren Editionen;\n● Dein Fortschritt bleibt. Das Spiel verbindet sich nach dem Kauf neu."
        );
        AddOffer(page, id, new ShopOfferItem { Type = ShopOfferItemType.GameEdition }, config.Price, false, $"edition-{config.Edition.ToString().ToLowerInvariant()}", tile);
        shop.RegisterEdition(id, config);
    }

    private int AddLeagueTab(List<LeagueConfig> config)
    {
        var known = LeagueReward.Read(templates);
        shop.RegisterLeague(known.Values);
        foreach (var entry in config.Where(entry => !known.ContainsKey(entry.Id)))
        {
            logger.Warning($"[Expansion Store++] Skipped {entry.Name} ({entry.Id}), it is not a league reward in this SPT version");
        }

        var rewards = config.Where(entry => known.ContainsKey(entry.Id)).ToList();
        if (rewards.Count == 0)
        {
            return 0;
        }

        // One section per rank below a tab without a page of its own, like Apparel
        AddTab(null, LeagueTabId, "League", "Liga", "league-icon");
        foreach (var rank in rewards.GroupBy(entry => known[entry.Id].Rank).OrderBy(rank => rank.Key))
        {
            var page = new ShopPage { Id = new MongoId($"fe2ce00000000000000006{rank.Key:00}") };
            var entries = rank.ToList();
            for (var i = 0; i < entries.Count; i++)
            {
                AddLeagueReward(page, known[entries[i].Id], entries[i].Price, Tile(i, entries.Count));
            }

            AddRankSection(page, rank.Key);
        }

        return rewards.Count;
    }

    private void AddRankSection(ShopPage page, int rank)
    {
        var id = $"fe2ce00000000000000005{rank:00}";
        var icon = $"league-rank-{rank}";
        AddTab(page, id, $"Rank {rank}", $"Rang {rank}", HasImage(icon, ".png") ? icon : "league-icon", LeagueTabId, rank);

        // The game's own names, which it writes in capitals
        foreach (var (language, texts) in shopTable.Content.Locale)
        {
            if (locales.GetLocaleDb(language).TryGetValue($"Seasons/Ranks/Rank/{rank}", out var name) && name.Length > 1)
            {
                var numeral = name.LastIndexOf(' ') is var at and > 0 ? at : name.Length;
                texts[$"menu.{id}.name"] = name[..1] + name[1..numeral].ToLowerInvariant() + name[numeral..];
            }
        }

        // The German text has a typo there
        if (rank == 1 && shopTable.Content.Locale.TryGetValue("ge", out var german))
        {
            german[$"menu.{id}.name"] = "Rekrut I";
        }
    }

    private void AddLeagueReward(ShopPage page, LeagueReward reward, int price, (string Aspect, int X, int Y) tile)
    {
        var id = reward.OfferId;
        var isItem = reward.CustomizationType is null;

        foreach (var (language, texts) in shopTable.Content.Locale)
        {
            var game = locales.GetLocaleDb(language);
            texts[$"offer.{id}.name"] = Find("name").Trim();
            texts[$"offer.{id}.description"] = Find("description").Trim();

            string Find(string what)
            {
                return game.GetValueOrDefault($"{reward.Id} {char.ToUpperInvariant(what[0])}{what[1..]}")
                    ?? game.GetValueOrDefault($"{reward.Id} {what}")
                    ?? string.Empty;
            }
        }

        if (reward.Id == ConductorBasRelief)
        {
            shopTable.Content.Locale["en"][$"offer.{id}.name"] = "Conductor Bas-Relief";
        }

        SetText($"offer.{id}.subtitle", $"League reward, rank {reward.RankName}", $"Liga-Belohnung, Rang {reward.RankName}");
        AddOffer(
            page,
            id,
            isItem
                ? new ShopOfferItem { Template = new MongoId(reward.Id) }
                : new ShopOfferItem
                {
                    Type = ShopOfferItemType.Customization,
                    CustomizationId = new MongoId(reward.Id),
                    CustomizationType = reward.CustomizationType,
                    PersistAfterWipe = true,
                },
            price,
            false,
            $"league-{reward.Id}",
            tile
        );
    }

    private void AddTab(ShopPage? page, string id, string english, string german, string icon, string? parentId = null, int order = TabOrder)
    {
        var nameKey = $"menu.{id}.name";

        SetText(nameKey, english, german);
        if (page is not null)
        {
            shopTable.Content.Pages.Add(page);
        }

        shopTable.Content.Menu.Add(
            new ShopMenuItem
            {
                Id = new MongoId(id),
                PageId = page?.Id,
                ParentId = parentId,
                NameKey = nameKey,
                Order = order,
                IconUrl = Image(icon),
                SelectedIconUrl = Image($"{icon}-selected"),
            }
        );
    }

    private void AddSkill(ShopPage page, SkillConfig config, int index, (string Aspect, int X, int Y) tile)
    {
        var id = $"fe2ce000000000000000003{index}";
        var text = SkillTexts.All[config.Skill];
        var (levels, stufen) = config.Levels == 1 ? ("1 level", "1 Stufe") : ($"{config.Levels} levels", $"{config.Levels} Stufen");

        SetText($"offer.{id}.name", $"{text.Name} +{config.Levels}", $"{text.NameGerman} +{config.Levels}");
        SetText($"offer.{id}.subtitle", text.Subtitle, text.SubtitleGerman);
        SetText(
            $"offer.{id}.description",
            $"Private training, no questions asked.\n\n● Raises {text.Name} by {levels};\n● Applied right after the purchase, for your PMC;\n● Can be bought as often as you like, up to level 51.",
            $"Privattraining, ohne Fragen.\n\n● Erhöht {text.NameGerman} um {stufen};\n● Gilt sofort nach dem Kauf, für deinen PMC;\n● Beliebig oft kaufbar, bis Stufe 51."
        );
        AddOffer(page, id, new ShopOfferItem { Type = "SKILL" }, config.Price, true, $"skill-{config.Skill.ToString().ToLowerInvariant()}", tile);
        shop.RegisterSkill(id, config);
    }

    /// <summary>One big card with four small ones next to it, or the usual places when there are fewer.</summary>
    private static (string Aspect, int X, int Y) SkillTile(int index, int total)
    {
        return total == ModConfig.MaxCards && index > 0 ? ("1:1", 2 + (index - 1) % 2, (index - 1) / 2) : Tile(index, total);
    }

    private void AddReputation(ShopPage page, FenceOfferConfig config, int index, (string Aspect, int X, int Y) tile)
    {
        var id = $"fe2ce000000000000000001{index}";
        var amount = config.Reputation.ToString("0.##", CultureInfo.InvariantCulture);

        SetText($"offer.{id}.name", $"Fence Reputation +{amount}", $"Fence-Ruf +{amount}");
        SetText($"offer.{id}.subtitle", "Buy your way back into Fence's good graces", "Kauf dir das Wohlwollen von Fence zurück");
        SetText(
            $"offer.{id}.description",
            $"A quiet payment to the right people.\n\n● Raises your Fence reputation by {amount};\n● Applied right after the purchase, for your PMC and your Scav;\n● Can be bought as often as you like, up to a reputation of {shop.MaxStanding:0}.",
            $"Eine diskrete Zahlung an die richtigen Leute.\n\n● Erhöht deinen Ruf bei Fence um {amount};\n● Gilt sofort nach dem Kauf, für deinen PMC und deinen Scav;\n● Beliebig oft kaufbar, bis zu einem Ruf von {shop.MaxStanding:0}."
        );
        AddOffer(page, id, new ShopOfferItem { Type = "TRADER_STANDING" }, config.Price, true, "fence", tile);
        shop.Register(id, config);
    }

    private void AddTrunk(ShopPage page, BtrTrunkConfig config, int index, (string Aspect, int X, int Y) tile)
    {
        var id = $"fe2ce000000000000000002{index + 1}";
        var size = $"{config.Columns}x{config.Rows}";
        var (english, german) = index switch
        {
            0 => ("Large", "Großes"),
            1 => ("Larger", "Größeres"),
            _ => ("Largest", "Größtes"),
        };

        SetText($"offer.{id}.name", $"{english} BTR Trunk Upgrade ({size})", $"{german} BTR-Kofferraum-Upgrade ({size})");
        SetText($"offer.{id}.subtitle", $"{config.Columns * config.Rows} slots for item delivery", $"{config.Columns * config.Rows} Plätze für die Item-Lieferung");
        SetText(
            $"offer.{id}.description",
            $"The BTR driver clears out some space for you.\n\n● Sets the BTR trunk to {config.Columns} columns and {config.Rows} rows, whatever your Fence reputation is;\n● Permanent, bought once. Includes the smaller upgrades;\n● Active after your next raid or after restarting the game.",
            $"Der BTR-Fahrer räumt etwas Platz für dich frei.\n\n● Der BTR-Kofferraum hat {config.Columns} Spalten und {config.Rows} Reihen, egal wie hoch dein Fence-Ruf ist;\n● Dauerhaft, einmaliger Kauf. Enthält die kleineren Upgrades;\n● Aktiv nach dem nächsten Raid oder nach einem Neustart des Spiels."
        );
        AddOffer(page, id, new ShopOfferItem { Type = "BTR_TRUNK" }, config.Price, false, "btr", tile);
        shop.RegisterTrunk(id, config);
    }

    private void AddOffer(ShopPage page, string offerId, ShopOfferItem item, int price, bool countable, string art, (string Aspect, int X, int Y) tile)
    {
        var id = new MongoId(offerId);
        var card = Picture(art, tile.Aspect switch { "2:2" or "1:1" => "square", "1:4" => "banner", _ => "wide" });
        var prefix = $"offer.{offerId}";

        shopTable.Content.Offers.Add(
            new ShopOffer
            {
                Id = id,
                NameKey = $"{prefix}.name",
                SubtitleKey = $"{prefix}.subtitle",
                DescriptionKey = $"{prefix}.description",
                Countable = countable,
                DemonstrationItems = [new ShopDemonstrationItem { Url = Picture(art, "product"), ThumbUrl = card }],
                Items = [item],
            }
        );
        shopTable.Content.Prices.Add(
            new ShopPrice
            {
                Id = id,
                Amount = price,
                AmountWithDiscount = price,
            }
        );
        page.Blocks.Add(
            new ShopBlock
            {
                OfferId = id,
                NameKey = $"{prefix}.name",
                SubtitleKey = $"{prefix}.subtitle",
                Images = [card],
                PurchasePopupImage = Picture(art, "wide"),
                AspectRatio = tile.Aspect,
                Position = new ShopGridPosition { X = tile.X, Y = tile.Y },
                Countable = countable,
                Type = "OFFER",
            }
        );
    }

    /// <summary>Place a card on the four column grid. Aspect ratios are rows first.</summary>
    private static (string Aspect, int X, int Y) Tile(int index, int total)
    {
        return (index, total) switch
        {
            (_, 1) => ("2:4", 0, 0),
            (_, 2) => ("2:2", index * 2, 0),
            (0, _) => ("2:2", 0, 0),
            (1, _) => ("1:2", 2, 0),
            (2, _) => ("1:2", 2, 1),
            (3, 4) => ("1:4", 0, 2),
            (3, _) => ("1:2", 0, 2),
            _ => ("1:2", 2, 2),
        };
    }

    // Languages without a text of their own fall back to English in the shop
    private void SetText(string key, string english, string german)
    {
        shopTable.Content.Locale["en"][key] = english;
        if (shopTable.Content.Locale.TryGetValue("ge", out var locale))
        {
            locale[key] = german;
        }
    }
}
