namespace ExpansionStorePlusPlus;

/// <summary>What the cards say about an edition. Stash size and raid experience are read from the game.</summary>
internal sealed record EditionTexts(
    string Name,
    string NameGerman,
    string Subtitle,
    string SubtitleGerman,
    string Benefits,
    string BenefitsGerman
)
{
    public static readonly IReadOnlyDictionary<GameEdition, EditionTexts> All = new Dictionary<GameEdition, EditionTexts>
    {
        [GameEdition.LeftBehind] = new(
            "Left Behind Edition",
            "Left Behind Edition",
            "extra gear and dollars",
            "zusätzliche Ausrüstung und Dollar",
            "● The starting gear of Left Behind.",
            "● Die Startausrüstung von Left Behind."
        ),
        [GameEdition.PrepareForEscape] = new(
            "Prepare for Escape Edition",
            "Prepare for Escape Edition",
            "secure container Beta, trader reputation",
            "Sicherheitscontainer Beta, Händlerruf",
            "● Secure container Beta (3x2);\n● +0.2 reputation with all traders;\n● The starting gear of Prepare for Escape.",
            "● Sicherheitscontainer Beta (3x2);\n● +0,2 Ruf bei allen Händlern;\n● Die Startausrüstung von Prepare for Escape."
        ),
        [GameEdition.EdgeOfDarkness] = new(
            "Edge of Darkness Edition",
            "Edge of Darkness Edition",
            "secure container Gamma, trader reputation",
            "Sicherheitscontainer Gamma, Händlerruf",
            "● Secure container Gamma (3x3);\n● +0.2 reputation with all traders;\n● +3 levels of Charisma;\n● 20% higher purchase limits at traders;\n● Edge of Darkness dogtag, quest and craft;\n● The starting gear of Edge of Darkness.",
            "● Sicherheitscontainer Gamma (3x3);\n● +0,2 Ruf bei allen Händlern;\n● +3 Stufen Charisma;\n● 20 % höhere Kauflimits bei Händlern;\n● Erkennungsmarke, Quest und Herstellung von Edge of Darkness;\n● Die Startausrüstung von Edge of Darkness."
        ),
        [GameEdition.Unheard] = new(
            "The Unheard Edition",
            "The Unheard Edition",
            "bigger pockets, Gamma, Cultist Circle",
            "größere Taschen, Gamma, Kultistenkreis",
            "● Bigger pockets;\n● Secure container Gamma (3x3);\n● Cultist Circle in the hideout;\n● +0.2 reputation with all traders, +0.5 with Fence;\n● +3 levels of several skills;\n● 20% higher purchase limits at traders;\n● Exclusive dogtags, clothing and menu background;\n● The starting gear of Unheard, with the Mark of The Unheard and cases.",
            "● Größere Taschen;\n● Sicherheitscontainer Gamma (3x3);\n● Kultistenkreis im Versteck;\n● +0,2 Ruf bei allen Händlern, +0,5 bei Fence;\n● +3 Stufen mehrerer Fähigkeiten;\n● 20 % höhere Kauflimits bei Händlern;\n● Exklusive Erkennungsmarken, Kleidung und Menühintergrund;\n● Die Startausrüstung von Unheard, mit dem Mark of The Unheard und Koffern."
        ),
    };
}
