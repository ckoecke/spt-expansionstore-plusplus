using System.Text.Json;
using System.Text.Json.Serialization;
using SPTarkov.Server.Core.Models.Enums;

namespace ExpansionStorePlusPlus;

public sealed record FenceOfferConfig
{
    public double Reputation { get; init; }
    public int Price { get; init; }
}

public sealed record BtrTrunkConfig
{
    public int Columns { get; init; }
    public int Rows { get; init; }
    public int Price { get; init; }

    public bool Covers(BtrTrunkConfig other)
    {
        return Columns >= other.Columns && Rows >= other.Rows;
    }
}

public sealed record SkillConfig
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public SkillTypes Skill { get; init; }

    public int Levels { get; init; } = 1;
    public int Price { get; init; }
}

public sealed record LeagueConfig
{
    /// <summary>Only there to make the config readable.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Id of the item or look in the game's league rewards.</summary>
    public string Id { get; init; } = string.Empty;

    public int Price { get; init; }
}

public sealed record EditionConfig
{
    /// <summary>LeftBehind, PrepareForEscape, EdgeOfDarkness or Unheard.</summary>
    public GameEdition Edition { get; init; }

    public int Price { get; init; }
}

public sealed record ModConfig
{
    public const int MaxCards = 5;
    public const int MaxTrunks = 3;
    public const int MaxColumns = 10;
    public const int MaxRows = 14;

    public List<FenceOfferConfig> Offers { get; init; } = [];

    /// <summary>Bigger BTR trunks, smallest first, each bought once.</summary>
    public List<BtrTrunkConfig> BtrTrunks { get; init; } = [];

    /// <summary>Skill levels, on a tab of their own. No tab when empty.</summary>
    public List<SkillConfig> Skills { get; init; } = [];

    /// <summary>League rewards, on a tab of their own. No tab when empty.</summary>
    public List<LeagueConfig> League { get; init; } = [];

    /// <summary>Game editions, on a tab of their own. No tab when empty.</summary>
    public List<EditionConfig> Editions { get; init; } = [];

    /// <summary>Read the config, throwing with a readable reason when a value can't be sold.</summary>
    public static ModConfig Load(string path)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        var config = JsonSerializer.Deserialize<ModConfig>(File.ReadAllText(path), options);

        if (config?.Offers is not { Count: > 0 })
        {
            throw new InvalidDataException($"\"offers\" needs at least one entry");
        }

        if (config.Offers.Any(offer => offer is null || !(offer.Reputation > 0) || offer.Price <= 0))
        {
            throw new InvalidDataException("every offer needs a \"reputation\" and a \"price\" above 0");
        }

        if (config.BtrTrunks is not { Count: <= MaxTrunks } || config.Offers.Count + config.BtrTrunks.Count > MaxCards)
        {
            throw new InvalidDataException($"there is room for {MaxTrunks} \"btrTrunks\" and {MaxCards} cards in total");
        }

        if (
            config.BtrTrunks.Any(trunk =>
                trunk is null || trunk.Columns is < 1 or > MaxColumns || trunk.Rows is < 1 or > MaxRows || trunk.Price <= 0
            )
        )
        {
            throw new InvalidDataException(
                $"every BTR trunk needs 1 to {MaxColumns} \"columns\", 1 to {MaxRows} \"rows\" and a \"price\" above 0"
            );
        }

        if (config.Skills is null || config.Skills.Count > MaxCards || config.Skills.Any(skill => skill is null || skill.Levels < 1 || skill.Price <= 0))
        {
            throw new InvalidDataException($"up to {MaxCards} \"skills\", each with \"levels\" and a \"price\" above 0");
        }

        if (config.Skills.Any(skill => !SkillTexts.All.ContainsKey(skill.Skill)))
        {
            throw new InvalidDataException($"\"skill\" has to be one of {string.Join(", ", SkillTexts.All.Keys)}");
        }

        if (config.League is null || config.League.Any(reward => reward is null || string.IsNullOrEmpty(reward.Id) || reward.Price <= 0))
        {
            throw new InvalidDataException("every \"league\" entry needs an \"id\" and a \"price\" above 0");
        }

        if (config.League.DistinctBy(reward => reward.Id).Count() != config.League.Count)
        {
            throw new InvalidDataException("a \"league\" reward is listed twice");
        }

        if (config.Editions is null || config.Editions.Any(edition => edition is null || edition.Edition == GameEdition.Standard || edition.Price <= 0))
        {
            throw new InvalidDataException("every \"editions\" entry needs an \"edition\" above Standard and a \"price\" above 0");
        }

        if (config.Editions.DistinctBy(edition => edition.Edition).Count() != config.Editions.Count)
        {
            throw new InvalidDataException("an edition is listed twice in \"editions\"");
        }

        return config;
    }
}
