namespace Fastasys.ApiService.Modules.OrganizerAreas.Contracts;

public static class OrganizerAreaSeed
{
    // 1 and 2 keep the ids the previous system code depends on; the rest follow in the order the user listed them.
    // English names were not given.
    private static readonly string[] OtherAreas =
    [
        "Arrangørkærlighed",
        "Arrangørmessen",
        "AV & Tech",
        "Bar",
        "Brætspilscafé",
        "Brætspilsdesignansvarlig",
        "Opsætning/nedpilning",
        "Butikker",
        "DirtBuster",
        "Brætspilsdommer",
        "Scenariedommer",
        "Fastafamily",
        "FastaQuests",
        "Fastaval Junior",
        "FTTF (Fastaval-translator-task-force)",
        "Game Rush",
        "TV",
        "Heltestyrken",
        "Holdlægning",
        "Hovedarrangørgruppe",
        "Indkøb & Transport",
        "Infoen",
        "International",
        "IT",
        "Kaffekro",
        "Kiosk",
        "Kommunikation",
        "Køkken",
        "Levnedsmiddel",
        "Madudlevering",
        "Miljø/affaldshåndtering",
        "Morgenmad",
        "Økonomi",
        "Opvask",
        "Otto-produktion",
        "Ottofest",
        "Ottos stue",
        "Receptioner",
        "Regelformidleransvarlig",
        "Scenarieansvarlig",
        "Sildesalat",
        "SoMe",
        "Spillederansvarlig",
        "Spilstart (scenarier + brætspil)",
        "Streaming (under Fastaval)",
        "Streaming (under Ottoshow)",
        "Super Søndag",
        "Synopseakademiet",
        "Tema og Wear",
        "Tryghed & Tryghedsvært",
        "Ungdom og Efterskolerne",
        "Æresgæst",
        "Æresotto",
        "Grafik",
    ];

    public static readonly OrganizerAreaDto[] Rows =
    [
        new(OrganizerAreaIds.ScenarioAuthorId, "Scenarieforfatter", null),
        new(OrganizerAreaIds.BoardGameDesignerId, "Brætspilsdesigner", null),
        .. OtherAreas.Select((name, index) => new OrganizerAreaDto(index + 3, name, null)),
    ];
}
