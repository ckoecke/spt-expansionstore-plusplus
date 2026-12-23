using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace ExpansionStorePlusPlus;

/// <summary>What the league hands out, from the game's own list. SPT has the list but no league to earn it in.</summary>
public sealed record LeagueReward(string Id, int Rank, string? CustomizationType, List<string> EntryIds)
{
    private static readonly string[] Numerals = ["0", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X"];

    /// <summary>Made from the reward, so purchases stay with it when the config is reordered.</summary>
    public string OfferId => $"fe2ce0{Id[6..]}";

    public string RankName => Rank < Numerals.Length ? Numerals[Rank] : Rank.ToString();

    public static Dictionary<string, LeagueReward> Read(TemplateTable templates)
    {
        var rewards = new Dictionary<string, LeagueReward>();

        for (var i = 0; i < templates.LeagueRanks.Count; i++)
        {
            foreach (var entry in templates.LeagueRanks[i].Rewards)
            {
                var reward = entry.Reward;
                var item = reward.Items?.FirstOrDefault()?.Template;
                var id = item?.ToString() ?? reward.Target;
                if (id is null)
                {
                    continue;
                }

                var type = item is null ? TypeOf(templates, id) : null;
                if (item is null && type is null)
                {
                    continue;
                }

                rewards.TryAdd(id, new LeagueReward(id, i + 1, type, []));
                rewards[id].EntryIds.Add(entry.Id.ToString());
            }
        }

        return rewards;
    }

    private static string? TypeOf(TemplateTable templates, string id)
    {
        return templates.Customization.TryGetValue(new MongoId(id), out var look)
            ? look?.Parent.ToString() switch
            {
                CustomisationTypeId.UPPER or CustomisationTypeId.LOWER => CustomisationType.SUITE,
                CustomisationTypeId.DOG_TAGS => CustomisationType.DOG_TAG,
                CustomisationTypeId.WALL => CustomisationType.WALL,
                CustomisationTypeId.FLOOR => CustomisationType.FLOOR,
                CustomisationTypeId.CEILING => CustomisationType.CEILING,
                CustomisationTypeId.LIGHT => CustomisationType.LIGHT,
                CustomisationTypeId.SHOOTING_RANGE_MARK => CustomisationType.SHOOTING_RANGE_MARK,
                _ => null,
            }
            : null;
    }
}
