using SPTarkov.Server.Core.Models.Enums;

namespace ExpansionStorePlusPlus;

/// <summary>Names as the game shows them, and what each skill does.</summary>
internal sealed record SkillTexts(string Name, string NameGerman, string Subtitle, string SubtitleGerman)
{
    public static readonly IReadOnlyDictionary<SkillTypes, SkillTexts> All = new Dictionary<SkillTypes, SkillTexts>
    {
        [SkillTypes.CovertMovement] = new("Covert Movement", "Schleichen", "Quieter steps", "Leisere Schritte"),
        [SkillTypes.Strength] = new("Strength", "Stärke", "Carry more, hit harder", "Mehr tragen, härter zuschlagen"),
        [SkillTypes.Endurance] = new("Endurance", "Ausdauer", "Run longer", "Länger laufen"),
        [SkillTypes.Charisma] = new("Charisma", "Charisma", "Better service prices", "Günstigere Dienste"),
        [SkillTypes.MagDrills] = new("Mag Drills", "Magazinhandhabung", "Load magazines faster", "Magazine schneller laden"),
    };
}
