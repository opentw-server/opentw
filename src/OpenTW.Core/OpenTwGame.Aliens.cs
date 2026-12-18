using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    private const int AlienShipAccessSampleCount = 1_000;
    private static readonly TimeSpan AlienActorPollingInterval = TimeSpan.FromSeconds(3);
    private readonly object _alienActorLock = new();
    private readonly Dictionary<(string RaceName, int CategoryNumber, string ShipName), long>
        _alienShipAccessThresholds = [];

    private static readonly IReadOnlyList<string> BuiltInAlienRaceOrder =
    [
        "Androsynth", "Arilou", "Ascian Wanderer", "Chenjesu", "Ferrengi",
        "Ilwrath", "Kohr-ah", "Mmrnhrm", "Mycon", "Shofixti", "Spathi",
        "Syreen", "Umgah", "Ur-Quon", "VUX", "Yehat", "SubterFuge"
    ];

    private static readonly IReadOnlyDictionary<string, AlienBehaviorProfile> AlienBehaviorProfiles =
        new Dictionary<string, AlienBehaviorProfile>(StringComparer.OrdinalIgnoreCase)
        {
            ["Ascian Wanderer"] = new(3, 6, 0, 1, 50, 110, 80, 100, 80, 2, 100,
                Protective: true, Organized: false, FormsFleets: false, Anomalous: true,
                Aggressive: true, Shy: false, FederationShy: false, Trades: true, Robs: true,
                HasHomeSector: false, StaysHome: false, HasHomeworld: false,
                Unforgiving: true, Regenerates: false,
                MinimumPortPairCapacityPercent: 60,
                TradesPortPairs: true),
            ["Ferrengi"] = new(5, 11, 0, 1, 100, 200, 60, 100, 80, 3, 100,
                Protective: true, Organized: false, FormsFleets: true, Anomalous: true,
                Aggressive: true, Shy: false, FederationShy: true, Trades: true, Robs: true,
                HasHomeSector: false, StaysHome: true, HasHomeworld: true,
                Unforgiving: true, Regenerates: false,
                TradesPortPairs: true),
            ["SubterFuge"] = new(4, 5, 0, 1, 50, 100, 90, 100, 80, 2, 100,
                Protective: true, Organized: false, FormsFleets: false, Anomalous: true,
                Aggressive: false, Shy: false, FederationShy: true, Trades: true, Robs: true,
                HasHomeSector: true, StaysHome: false, HasHomeworld: false,
                Unforgiving: false, Regenerates: true, FighterUpgradeUnits: 500,
                TradesPortPairs: true),

            ["Chenjesu"] = ExtendedProfile(formsFleets: false, anomalous: false, shy: true, federationShy: false, fleetSize: 2, maximumPopulationDay: 50, hasHomeworld: false),
            ["Mmrnhrm"] = ExtendedProfile(formsFleets: true, anomalous: true, robs: false),
            ["Yehat"] = ExtendedProfile(formsFleets: true, anomalous: true),
            ["Shofixti"] = ExtendedProfile(formsFleets: false, anomalous: false, shy: true, federationShy: false, fleetSize: 2, maximumPopulationDay: 50, hasHomeworld: false),
            ["Arilou"] = ExtendedProfile(formsFleets: false, anomalous: false, shy: true, federationShy: false, fleetSize: 2, maximumPopulationDay: 50, hasHomeworld: false),
            ["Syreen"] = ExtendedProfile(formsFleets: true, anomalous: true),
            ["Ur-Quon"] = ExtendedProfile(formsFleets: true, anomalous: true, federationShy: false, robs: false, fleetSize: 5),
            ["Mycon"] = ExtendedProfile(formsFleets: true, anomalous: true),
            ["Spathi"] = ExtendedProfile(formsFleets: false, anomalous: false, shy: true, fleetSize: 2, maximumPopulationDay: 50, hasHomeworld: false),
            ["Umgah"] = ExtendedProfile(formsFleets: true, anomalous: true),
            ["VUX"] = ExtendedProfile(formsFleets: true, anomalous: true),
            ["Androsynth"] = ExtendedProfile(formsFleets: true, anomalous: true, federationShy: false, fleetSize: 5),
            ["Ilwrath"] = ExtendedProfile(formsFleets: true, anomalous: true, federationShy: false),
            ["Kohr-ah"] = ExtendedProfile(formsFleets: true, anomalous: true, federationShy: false, robs: false, fleetSize: 5)
        };

    private static AlienBehaviorProfile ExtendedProfile(
        bool formsFleets,
        bool anomalous,
        bool shy = false,
        bool federationShy = true,
        bool robs = true,
        int fleetSize = 3,
        int maximumPopulationDay = 120,
        bool hasHomeworld = true) =>
        new(1, 10, 0, maximumPopulationDay, 4, 100, 50, 100, 80, fleetSize, 100,
            Protective: true, Organized: true, FormsFleets: formsFleets,
            Anomalous: anomalous, Aggressive: true, Shy: shy,
            FederationShy: federationShy, Trades: true, Robs: robs,
            HasHomeSector: true, StaysHome: true, HasHomeworld: hasHomeworld,
            Unforgiving: true, Regenerates: true,
            TradesPortPairs: true);

    private static readonly IReadOnlyList<AlienTraderSeed> AlienTraderSeeds =
    [
        new(
            Guid.Parse("a5c1a001-0000-4000-8000-000000000001"),
            "Same Kiimuch",
            "Ascian Wanderer",
            "Pirate",
            "Ireuc Puthethuw",
            "Ascian Boat of Humility",
            5,
            210_000,
            -120_000,
            85_000,
            4_500_000),
        new(Guid.Parse("a5c1a001-0000-4000-8000-000000000002"), "Nase Xeathef",
            "Ascian Wanderer", "Smuggler 1st Class", "Uchuer Xidashach",
            "Ascian Boat of Humility", 5, 180_000, -900, 60_000, 3_800_000),
        new(Guid.Parse("a5c1a001-0000-4000-8000-000000000003"), "Xasha Jeanob",
            "Ascian Wanderer", "Terrorist", "Aseoch Gimibal",
            "Ascian Boat of Humility", 5, 195_000, -5_000, 72_000, 4_100_000),
        new(
            Guid.Parse("fe770001-0000-4000-8000-000000000002"),
            "Darpor",
            "Ferrengi",
            "Merchant Baron",
            "Sapphire Garrote",
            "Battle Cruiser",
            6,
            40_000,
            -35_000,
            42_000,
            2_000_000),
        new(Guid.Parse("fe770001-0000-4000-8000-000000000003"), "Roseb",
            "Ferrengi", "Tycoon", "Silver Cudgel", "Battle Cruiser",
            6, 35_000, -31_000, 36_000, 1_750_000),
        new(Guid.Parse("fe770001-0000-4000-8000-000000000004"), "Ros",
            "Ferrengi", "Merchant Baron", "Sapphire Axe", "Battle Cruiser",
            6, 38_000, -32_000, 39_000, 1_850_000),
        new(Guid.Parse("fe770001-0000-4000-8000-000000000005"), "Rosaik",
            "Ferrengi", "Financier", "Ebony Mace", "Battle Cruiser",
            6, 34_000, -30_000, 35_000, 1_650_000),
        new(Guid.Parse("fe770001-0000-4000-8000-000000000006"), "Darik",
            "Ferrengi", "Tycoon", "Bronze War Hammer", "Battle Cruiser",
            6, 39_000, -34_000, 40_000, 1_900_000),
        new(
            Guid.Parse("5ab7e001-0000-4000-8000-000000000003"),
            "Duqo Huixel",
            "SubterFuge",
            "Smuggler Savant",
            "Edauz Quhulit",
            "Subterfuge Enterra",
            10,
            140_000,
            -80_000,
            65_000,
            3_000_000),
        new(Guid.Parse("5ab7e001-0000-4000-8000-000000000004"), "Pegi Siinab",
            "SubterFuge", "Menace 1st Class", "Asheiv Luwokum",
            "Subterfuge Enterra", 10, 125_000, -75_000, 58_000, 2_700_000),
        new(Guid.Parse("5ab7e001-0000-4000-8000-000000000005"), "Cucho Coivoq",
            "SubterFuge", "Robber", "Akuesh Hajejac",
            "Subterfuge Enterra", 10, 115_000, -70_000, 52_000, 2_500_000),
        new(Guid.Parse("5ab7e001-0000-4000-8000-000000000006"), "Hami Choekiq",
            "SubterFuge", "Pirate", "Ithoat Nefashuch",
            "Subterfuge Enterra", 10, 130_000, -78_000, 60_000, 2_800_000),
        new(
            Guid.Parse("5c110002-0000-4000-8000-000000000102"),
            "Cuze Thoishid",
            "Shofixti",
            "Nuisance 2nd Class",
            "Eqiol Rishegoh",
            "Shofixti Scout",
            11,
            176,
            -100,
            4,
            15_000),
        new(
            Guid.Parse("5c110003-0000-4000-8000-000000000103"),
            "Chile Duugug",
            "Chenjesu",
            "Nuisance 1st Class",
            "Echiow Vukocaz",
            "Chenjesu Broodhome",
            3,
            4_000,
            -200,
            8,
            75_000),
        new(
            Guid.Parse("5c110004-0000-4000-8000-000000000104"),
            "Huli Kionush",
            "Ilwrath",
            "Smuggler Savant",
            "Ithaak Bikochaz",
            "Ilwrath Avenger",
            4,
            7_189,
            -2_000,
            1_024,
            125_000),
        new(
            Guid.Parse("5c110005-0000-4000-8000-000000000105"),
            "Xoda Caopen",
            "Androsynth",
            "Smuggler 2nd Class",
            "Iqeup Caopen",
            "Androsynth Guardian",
            3,
            15_000,
            -700,
            256,
            200_000),
        new(
            Guid.Parse("5c110006-0000-4000-8000-000000000106"),
            "Qeta Muuqad",
            "Mycon",
            "Smuggler 1st Class",
            "Amaaz Mifonish",
            "Mycon Podship",
            12,
            150,
            -1_000,
            512,
            60_000),
        new(
            Guid.Parse("5c110007-0000-4000-8000-000000000107"),
            "Wosa Shoucash",
            "Arilou",
            "Nuisance 3rd Class",
            "Echiath Shithofav",
            "Arilou Skiff",
            7,
            279,
            -50,
            2,
            50_000),
        new(
            Guid.Parse("5c110008-0000-4000-8000-000000000108"),
            "Pishe Toushath",
            "Umgah",
            "Smuggler 2nd Class",
            "Iqaip Thecokez",
            "Umgah Drone",
            12,
            300,
            -700,
            256,
            35_000),
        new(
            Guid.Parse("5c110009-0000-4000-8000-000000000109"),
            "Diwi Feezuc",
            "Kohr-ah",
            "Smuggler 1st Class",
            "Eqiup Murathoc",
            "Kohr-ah Marauder",
            8,
            20_000,
            -1_000,
            512,
            300_000),
        new(
            Guid.Parse("5c110010-0000-4000-8000-000000000110"),
            "Gechu Shuarot",
            "Spathi",
            "Nuisance 1st Class",
            "Uloic Futamim",
            "Spathi Eluder",
            11,
            1_000,
            -200,
            8,
            80_000),
        new(
            Guid.Parse("5c110011-0000-4000-8000-000000000111"),
            "Nesho Shuoshiw",
            "VUX",
            "Smuggler 1st Class",
            "Achuup Natujuz",
            "VUX Intruder",
            4,
            4_461,
            -1_000,
            512,
            65_000),
        new(
            Guid.Parse("5c110012-0000-4000-8000-000000000112"),
            "Hebu Raocuh",
            "Syreen",
            "Smuggler Savant",
            "Upuex Neshanuv",
            "Syreen Penetrator",
            7,
            3_750,
            -2_000,
            1_024,
            75_000),
        new(
            Guid.Parse("5c110013-0000-4000-8000-000000000113"),
            "Luza Haushich",
            "Mmrnhrm",
            "Smuggler 1st Class",
            "Ochaag Kethekach",
            "Mmrnhrm Transformer",
            3,
            559,
            -1_000,
            512,
            45_000),
        new(
            Guid.Parse("5c110014-0000-4000-8000-000000000114"),
            "Dawo Thaawuq",
            "Yehat",
            "Smuggler 2nd Class",
            "Ovaeg Jochishux",
            "Yehat Terminator",
            4,
            1_875,
            -700,
            256,
            50_000),
        new(
            Guid.Parse("5c110016-0000-4000-8000-000000000116"),
            "Gufo Viopej",
            "Ur-Quon",
            "Menace 2nd Class",
            "Uriof Tehegeh",
            "Ur-quon Dreadnought",
            8,
            20_000,
            -400,
            32,
            500_000)
    ];

    private static readonly IReadOnlyList<AlienReinforcementIdentity> AlienReinforcementIdentities =
    [
        new("Ascian Wanderer", "Gafi Saixoth", "Terrorist", "Ujuux Geshavet"),
        new("Ascian Wanderer", "Pupi Cuogesh", "Smuggler 1st Class", "Olioth Shunofith"),
        new("Ascian Wanderer", "Sure Luoketh", "Smuggler 2nd Class", "Ogoev Shawiwek"),
        new("Ferrengi", "Fenog", "Mogul", "Platinum Arrow"),
        new("Ferrengi", "Quat", "Financier", "Marble Shard"),
        new("Ferrengi", "Lareb", "Tycoon", "Silver Barb"),
        new("Ferrengi", "Garsog", "Tycoon", "Platinum Hammer"),
        new("Ferrengi", "Quatolet", "Financier", "Ivory Arrow"),
        new("Ferrengi", "Rosaad", "Merchant Prince", "White-gold Garrote"),
        new("SubterFuge", "Rezi Gaixih", "Smuggler Savant", "Oshuon Vushopep"),
        new("Chenjesu", "Zznaz", "Smuggler 2nd Class", "Eciid Chechofav"),
        new("Chenjesu", "Bzrak", "Menace 3rd Class", "Ubeik Cochamut"),
        new("Chenjesu", "Zzzzz", "Smuggler 2nd Class", "Ixiup Qithupif"),
        new("Chenjesu", "Tzrrow", "Menace 1st Class", "Asiag Shuwichac"),
        new("Chenjesu", "Zzmzmm", "Menace 2nd Class", "Ihauw Cepimoq"),
        new("Chenjesu", "Vziziz", "Smuggler 1st Class", "Uxeich Dagokud"),
        new("Chenjesu", "Bzrak", "Smuggler 2nd Class", "Osheew Hawaduch"),
        new("Chenjesu", "Zzmzmm", "Smuggler 3rd Class", "Efaal Hothapoch"),
        new("Mmrnhrm", "Rrma-Hrn", "Nuisance 3rd Class", "Exuat Fololush"),
        new("Mmrnhrm", "Jhe-Qir", "Smuggler 3rd Class", "Owiech Jaqotul"),
        new("Mmrnhrm", "Nrna-Mha", "Smuggler 1st Class", "Aceej Tokechuth"),
        new("Mmrnhrm", "Um-Hrh", "Smuggler 3rd Class", "Ebiam Makugud"),
        new("Yehat", "Heep-eep", "Smuggler 3rd Class", "Epoev Thuluxush"),
        new("Yehat", "Meep-eep", "Menace 2nd Class", "Ulauz Xavathuq"),
        new("Yehat", "Feep-eep", "Menace 3rd Class", "Uhouq Chuxatuz"),
        new("Yehat", "Beep-eep", "Smuggler 1st Class", "Ejiuz Porumaw"),
        new("Shofixti", "Tanaka", "Annoyance", "Izoid Rusidok"),
        new("Shofixti", "Sushi", "Menace 1st Class", "Enieb Chizevoch"),
        new("Shofixti", "Daikon", "Smuggler 3rd Class", "Amiech Nevucur"),
        new("Shofixti", "Sushi", "Menace 3rd Class", "Ujeik Wazibif"),
        new("Shofixti", "Sushi", "Smuggler 3rd Class", "Ituesh Zipuvuz"),
        new("Shofixti", "Hiyata", "Smuggler 1st Class", "Ituuv Fukecoh"),
        new("Shofixti", "Kudzu", "1st Sergeant", "Edaush Sukochex"),
        new("Shofixti", "Sushi", "Smuggler 1st Class", "Ekueth Wakinum"),
        new("Shofixti", "Kudzu", "Menace 1st Class", "Ochuoz Memahoz"),
        new("Arilou", "Wolwali", "Smuggler 3rd Class", "Oshoeth Ciwexab"),
        new("Arilou", "Wolwali", "Nuisance 1st Class", "Oshoaf Mopavuv"),
        new("Arilou", "Tiptushi", "Nuisance 3rd Class", "Ukiut Chogunuch"),
        new("Arilou", "Tifiwilo", "Menace 1st Class", "Udeem Niqaqar"),
        new("Arilou", "Tifiwilo", "Nuisance 3rd Class", "Uqiod Kuchevor"),
        new("Arilou", "Tiptushi", "Menace 1st Class", "Owuab Qethitec"),
        new("Arilou", "Beezabu", "Smuggler 1st Class", "Ufiith Nukoshix"),
        new("Arilou", "Beezabu", "Nuisance 1st Class", "Akeap Thipebis"),
        new("Arilou", "Ropilup", "Menace 3rd Class", "Ashiah Laxathiv"),
        new("Syreen", "Penny", "Smuggler 3rd Class", "Anooj Soshojed"),
        new("Syreen", "Be'lit", "Menace 2nd Class", "Arouch Cukohir"),
        new("Syreen", "Penny", "Menace 3rd Class", "Uthoash Hocevan"),
        new("Syreen", "Dejah", "Menace 1st Class", "Uwiih Shatirik"),
        new("Ur-Quon", "Lord 88", "Smuggler 2nd Class", "Elaesh Tuqedis"),
        new("Ur-Quon", "Lord 237", "Menace 3rd Class", "Exaeth Dimenuth"),
        new("Ur-Quon", "Lord 18", "Menace 3rd Class", "Isual Ramotuv"),
        new("Ur-Quon", "Lord 412", "Menace 1st Class", "Ehaam Pakadus"),
        new("Mycon", "Glush", "Smuggler 3rd Class", "Ituak Pafatew"),
        new("Mycon", "Floos", "Smuggler 3rd Class", "Adiaz Luchitoj"),
        new("Mycon", "Chupp", "Smuggler 3rd Class", "Eboish Nuthimud"),
        new("Mycon", "Uffo", "Smuggler 1st Class", "Oraith Richesheq"),
        new("Spathi", "Pwappy", "Civilian", "Uthaon Mekasam"),
        new("Spathi", "Pwappy", "Smuggler 3rd Class", "Ugoop Lobatul"),
        new("Spathi", "Narqle", "Smuggler 2nd Class", "Eqoag Vochical"),
        new("Spathi", "Thintho", "Gunnery Sergeant", "Ibuosh Thaguran"),
        new("Spathi", "Thintho", "Corporal", "Ushoib Niduwech"),
        new("Spathi", "Pwappy", "Menace 1st Class", "Azaol Zaqeshij"),
        new("Spathi", "Jinkeze", "Menace 2nd Class", "Ibuuc Methomog"),
        new("Spathi", "Narqle", "1st Sergeant", "Emoen Chocozom"),
        new("Spathi", "Phwiff", "Smuggler 3rd Class", "Eqaish Bamimej"),
        new("Umgah", "Pruk'U", "Smuggler 2nd Class", "Eruac Tecunuw"),
        new("Umgah", "Chez'Ef", "Smuggler 2nd Class", "Ochuid Wepozam"),
        new("Umgah", "Gibj'O", "Smuggler 2nd Class", "Ukoiv Levafih"),
        new("Umgah", "O'Guk'E", "Nuisance 2nd Class", "Agoib Xodochit"),
        new("VUX", "Zuk", "Annoyance", "Ishaash Qutothiq"),
        new("VUX", "Yuk", "Smuggler 2nd Class", "Apuih Quzanosh"),
        new("VUX", "Zup", "Menace 3rd Class", "Oreas Qeshimaq"),
        new("VUX", "Zrn", "Menace 2nd Class", "Oxieh Muthixesh"),
        new("Androsynth", "Bhs-79", "Menace 2nd Class", "Useuj Dakemet"),
        new("Androsynth", "Bim-XT", "Smuggler 3rd Class", "Uvaok Sobushech"),
        new("Androsynth", "Crc-16", "Smuggler 3rd Class", "Eveob Shetethof"),
        new("Androsynth", "Bim-XT", "Smuggler 3rd Class", "Itoaj Chawiroj"),
        new("Ilwrath", "Rogash", "Smuggler 2nd Class", "Uteash Falachath"),
        new("Ilwrath", "Rogash", "Menace 1st Class", "Uliiq Cozeshan"),
        new("Ilwrath", "Targa", "Smuggler 3rd Class", "Ejuac Derikis"),
        new("Ilwrath", "Targa", "Nuisance 2nd Class", "Atien Carofap"),
        new("Kohr-ah", "Death 23", "Smuggler 1st Class", "Otiosh Shodotuch"),
        new("Kohr-ah", "Death 23", "Menace 3rd Class", "Ahuip Xevudach"),
        new("Kohr-ah", "Death 23", "Smuggler 2nd Class", "Efuih Thothavix"),
        new("Kohr-ah", "Death 31", "Menace 3rd Class", "Adeun Xuhixew")
    ];

    // Homeworld data from active Gold alien definitions. A non-empty definition
    // is materialized during Big Bang even when the
    // race's runtime behavior does not require it to remain at home.
    private static readonly IReadOnlyList<AlienHomeworldSeed> AlienHomeworldSeeds =
    [
        new("Ascian Wanderer", "Ascian Wanderer Homeworld", PlanetClass.VaporousGasGiant, 6, 10, true, true),
        new("Ferrengi", "Ferrengal", PlanetClass.VaporousGasGiant, 6, 10, true, true),
        new("SubterFuge", "Subterfuge HomeWorld", PlanetClass.VaporousGasGiant, 6, 8, true, true),
        new("Chenjesu", "Procyon", PlanetClass.Oceanic, 3, 10),
        new("Mmrnhrm", "Mmrnhrm Homeworld", PlanetClass.Earth, 3, 10),
        new("Yehat", "Serpentis", PlanetClass.Mountain, 3, 10),
        new("Shofixti", "Gorno", PlanetClass.Mountain, 3, 10),
        new("Arilou", "Falayalaralfali", PlanetClass.Oceanic, 3, 10),
        new("Syreen", "Syra", PlanetClass.Mountain, 3, 10),
        new("Ur-Quon", "Ur-Quon Homeworld", PlanetClass.Earth, 3, 10),
        new("Mycon", "Scorpii", PlanetClass.Oceanic, 3, 10),
        new("Spathi", "Spathiwa", PlanetClass.Earth, 3, 10),
        new("Umgah", "Orionis", PlanetClass.Volcanic, 3, 10),
        new("VUX", "Luyten", PlanetClass.Oceanic, 3, 10),
        new("Androsynth", "Vulpeculae", PlanetClass.Earth, 3, 10),
        new("Ilwrath", "Tauri", PlanetClass.Desert, 3, 10),
        new("Kohr-ah", "Kohr-ah Homeworld", PlanetClass.Earth, 3, 10)
    ];

    private static readonly Lazy<IReadOnlyList<AlienRaceDefinition>> BuiltInAlienRaceDefinitions =
        new(BuildBuiltInAlienRaceDefinitions);

    private static readonly AlienNameGeneratorDefinition DefaultAlienNameGenerator = new(
        Start: ["Ca", "Di", "Fe", "Gu", "Ha", "Ki", "Lu", "Na", "Pi", "Qo", "Ra", "Su", "Tha", "Vi", "Wo", "Xe"],
        Middle: ["a", "e", "i", "o", "u"],
        End: ["b", "ch", "do", "fag", "gel", "ix", "jad", "kum", "let", "m", "nash", "por", "qad", "r", "sh", "vek"]);

    private static readonly AlienNameGeneratorDefinition FerrengiNameGenerator = new(
        Names: 1,
        MiddlePercent: 25,
        EndPercent: 90,
        Start: ["Bok", "Dar", "Quat", "Nik", "Neez", "Ser", "Fen", "Gars", "Lar", "Mon", "Ros", "Zar"],
        Middle: ["a", "e", "i", "o", "u"],
        End: ["eb", "ad", "og", "ik", "an", "et", "us", "ton", "tor", "son", "let", "por"]);

    private static readonly AlienNameGeneratorDefinition FerrengiShipNameGenerator = new(
        BuildName: false,
        First: ["Emerald", "Sapphire", "Ruby", "Diamond", "Gold", "White-gold", "Silver", "Platinum", "Bronze", "Ivory", "Marble", "Ebony", "Jade"],
        Last: ["Needle", "Dagger", "Hammer", "War Hammer", "Axe", "Arrow", "Mace", "Claw", "Shard", "Talon", "Barb", "Sickle", "Scythe", "Lance", "Garrote", "Cudgel"]);

    public IReadOnlyList<PlayerState> AlienTraders
    {
        get
        {
            lock (_executionGate)
            {
                return _players.Values
                    .Where(player => player.IsAlien)
                    .OrderBy(player => player.AlienRaceName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(player => player.Name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
        }
    }

    public static AlienBehaviorProfile GetAlienBehaviorProfile(string raceName)
    {
        return AlienBehaviorProfiles.TryGetValue(raceName, out var profile)
            ? profile
            : throw new ArgumentOutOfRangeException(nameof(raceName), raceName, "Unknown alien race.");
    }

    private IReadOnlyList<AlienRaceDefinition> GetAlienRaceDefinitions() =>
        _alienRaceDefinitions;

    private AlienRaceDefinition ResolveAlienRaceDefinition(string raceName) =>
        GetAlienRaceDefinitions().FirstOrDefault(definition =>
            definition.SingularName.Equals(raceName, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentOutOfRangeException(nameof(raceName), raceName, "Unknown alien race.");

    private AlienBehaviorProfile ResolveAlienBehaviorProfile(string raceName) =>
        ResolveAlienRaceDefinition(raceName).Behavior;

    private string GetAlienRankTitle(PlayerState alien)
    {
        var definition = GetAlienRaceDefinitions().FirstOrDefault(candidate =>
            candidate.SingularName.Equals(
                alien.AlienRaceName,
                StringComparison.OrdinalIgnoreCase));
        return definition is null
            ? alien.AlienRankTitle
            : AlienRankCatalog.ResolveTitle(definition, alien.Alignment, alien.Experience);
    }

    private void RefreshAlienRankTitle(PlayerState alien)
    {
        alien.AlienRankTitle = GetAlienRankTitle(alien);
    }

    private TimeSpan ResolveAlienReactionDelay(PlayerState alien) =>
        TimeSpan.FromMilliseconds(
            ResolveAlienRaceDefinition(alien.AlienRaceName).ActionLatencyMilliseconds);

    private void ScheduleNextAlienAction(PlayerState alien, DateTimeOffset now)
    {
        alien.NextAlienMoveAtUtc = now + AlienActorPollingInterval;
    }

    private void ScheduleAlienReaction(
        PlayerState alien,
        Guid targetPlayerId,
        DateTimeOffset now,
        bool provoked)
    {
        if (HasValidPendingAlienReaction(alien, now) &&
            (alien.PendingAlienReactionIsProvoked || !provoked))
        {
            return;
        }

        alien.PendingAlienReactionTargetPlayerId = targetPlayerId;
        alien.PendingAlienReactionTargetShipOwnerId = null;
        alien.PendingAlienReactionTargetShipId = null;
        alien.PendingAlienReactionDueAtUtc = now + ResolveAlienReactionDelay(alien);
        alien.PendingAlienReactionIsProvoked = provoked;
    }

    private bool HasValidPendingAlienReaction(PlayerState alien, DateTimeOffset now)
    {
        if (alien.PendingAlienReactionDueAtUtc <= now)
        {
            return false;
        }

        if (alien.PendingAlienReactionTargetPlayerId is { } playerId &&
            _players.TryGetValue(playerId, out var playerTarget) &&
            !playerTarget.IsEliminated &&
            playerTarget.CurrentSectorId == alien.CurrentSectorId)
        {
            return true;
        }

        return false;
    }

    private static IReadOnlyList<AlienHomeworldSeed> GetAlienHomeworldSeeds(
        UniverseGenerationSettings settings)
    {
        if (settings.AlienRaces is null)
        {
            return AlienHomeworldSeeds;
        }

        return settings.AlienRaces
            .Where(definition => definition.Homeworld is not null)
            .Select(definition => new AlienHomeworldSeed(
                definition.SingularName,
                definition.Homeworld!.Name,
                definition.Homeworld.PlanetClass,
                definition.Homeworld.StartingCitadelLevel,
                definition.Homeworld.MinimumOuterSector,
                definition.Homeworld.StartsWithPlanetaryShields,
                definition.Homeworld.StartsWithInterdictor,
                definition.Homeworld.PlanetCategoryNumber,
                definition.RaceId))
            .ToArray();
    }

    private static IReadOnlyList<AlienRaceDefinition> BuildBuiltInAlienRaceDefinitions()
    {
        return BuiltInAlienRaceOrder
            .Select(raceName =>
            {
                var behavior = AlienBehaviorProfiles[raceName];
                var homeworld = AlienHomeworldSeeds.FirstOrDefault(seed =>
                    seed.RaceName.Equals(raceName, StringComparison.OrdinalIgnoreCase));
                var fallbackShip = AlienTraderSeeds.First(seed =>
                    seed.RaceName.Equals(raceName, StringComparison.OrdinalIgnoreCase)).ShipType;
                return new AlienRaceDefinition(
                    raceName.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant(),
                    raceName,
                    raceName == "Ascian Wanderer" ? "Ascian Wanderers" : raceName,
                    behavior,
                    BuiltInAlienFormula(raceName, AlienFormulaMode.AgeScaled, "fighter"),
                    BuiltInAlienFormula(raceName, AlienFormulaMode.AgeScaled, "shield"),
                    BuiltInAlienFormula(raceName, AlienFormulaMode.Holds, "holds"),
                    BuiltInAlienFormula(raceName, AlienFormulaMode.Experience, "experience"),
                    BuiltInAlienFormula(raceName, AlienFormulaMode.Corbomite, "corbomite"),
                    BuiltInAlienFormula(raceName, AlienFormulaMode.FixedRange, "alignment"),
                    BuiltInAlienFormula(raceName, AlienFormulaMode.Credits, "credits"),
                    new AlienShipSelectionDefinition(
                        GeneralShips: false,
                        AlienShips: true,
                        SpecificShips: false,
                        ShipRaceId: raceName,
                        FallbackShipType: fallbackShip),
                    homeworld is null
                        ? null
                        : new AlienHomeworldDefinition(
                            homeworld.HomeworldName,
                            homeworld.PlanetClass,
                            homeworld.StartingCitadelLevel,
                            homeworld.MinimumOuterSector,
                            homeworld.StartsWithPlanetaryShields,
                            homeworld.StartsWithInterdictor,
                            homeworld.PlanetCategoryNumber),
                    NameGenerator: raceName == "Ferrengi" ? FerrengiNameGenerator : null,
                    ShipNameGenerator: raceName == "Ferrengi" ? FerrengiShipNameGenerator : null,
                    EvilRankFile: raceName == "Ferrengi" ? "FERRENGI" : "",
                    EvilRankTitles: raceName == "Ferrengi" &&
                        AlienRankCatalog.TryResolveBuiltInFile(
                            "FERRENGI",
                            evil: true,
                            out var ferrengiRanks)
                                ? ferrengiRanks
                                : null);
            })
            .ToArray();
    }

    private static AlienFormulaDefinition BuiltInAlienFormula(
        string raceName,
        AlienFormulaMode defaultMode,
        string component)
    {
        return (raceName, component) switch
        {
            ("Ascian Wanderer", "fighter") => new(AlienFormulaMode.AgeScaled, 1_500, 200, 100),
            ("Ferrengi", "fighter") => new(AlienFormulaMode.AgeScaled, 4_000, 100, 30),
            ("SubterFuge", "fighter") => new(AlienFormulaMode.AgeScaled, 1_100, 50, 90),
            ("Ascian Wanderer", "shield") => new(AlienFormulaMode.AgeScaled, 100, 100, 0),
            ("Ferrengi", "shield") => new(AlienFormulaMode.AgeScaled, 500, 0, 0),
            ("SubterFuge", "shield") => new(AlienFormulaMode.AgeScaled, 100, 0, 0),
            ("Ascian Wanderer", "holds") => new(AlienFormulaMode.Holds, 1, 10, 30),
            ("Ferrengi", "holds") => new(AlienFormulaMode.Holds, 1, 0, 5),
            ("SubterFuge", "holds") => new(AlienFormulaMode.Holds, 10, 5, 5),
            ("Ascian Wanderer", "experience") => new(AlienFormulaMode.Experience, 100, 200, 1),
            ("Ferrengi", "experience") => new(AlienFormulaMode.Experience, 300, 100, 1),
            ("SubterFuge", "experience") => new(AlienFormulaMode.Experience, 90, 90, 90),
            ("Ascian Wanderer", "corbomite") => new(AlienFormulaMode.Corbomite, 50, 0, 1_500),
            ("Ferrengi", "corbomite") => new(AlienFormulaMode.Corbomite, 1, 250, 50),
            ("SubterFuge", "corbomite") => new(AlienFormulaMode.Corbomite, 6, 1_000, 0),
            ("Ascian Wanderer", "alignment") => new(AlienFormulaMode.FixedRange, -1_000, 1, 0),
            ("Ferrengi", "alignment") => new(AlienFormulaMode.AgeScaled, -200, 1, 0),
            ("SubterFuge", "alignment") => new(AlienFormulaMode.FixedRange, 400, -350, 0),
            ("Ascian Wanderer", "credits") => new(AlienFormulaMode.Credits, 550, 1_000, 1_000),
            ("Ferrengi", "credits") => new(AlienFormulaMode.Credits, 800, 1_500, 1),
            ("SubterFuge", "credits") => new(AlienFormulaMode.Credits, 600, 500, 1_000),
            (_, "fighter") => new(defaultMode, 20, 0, 30),
            (_, "shield") => new(defaultMode, 10, 0, 0),
            (_, "holds") => new(defaultMode, 1, 0, 5),
            (_, "experience") => new(defaultMode, 30, 0, 1),
            (_, "corbomite") => new(defaultMode, 50, 0, 0),
            (_, "alignment") when AlienBehaviorProfiles[raceName].Anomalous =>
                new(AlienFormulaMode.AgeScaled, -30, 1, 0),
            (_, "alignment") => new(defaultMode, 400, -350, 0),
            (_, "credits") => new(defaultMode, 1, 1_000, 1),
            _ => throw new ArgumentOutOfRangeException(nameof(component), component, null)
        };
    }

    public int EnsureAlienTraders()
    {
        lock (_executionGate)
        {
            return EnsureAlienTradersCore();
        }
    }

    public int DisableAlienActors()
    {
        lock (_executionGate)
        {
            lock (_alienActorLock)
            {
                var changed = _alienRaceDefinitions.Count > 0 ? 1 : 0;
                _alienRaceDefinitions = [];
                if (GenerationSettings is not null)
                {
                    GenerationSettings = GenerationSettings with { AlienRaces = [] };
                }

                return changed + DeactivateAlienTraders();
            }
        }
    }

    private int EnsureAlienTradersCore()
    {
        var added = 0;
        var now = _timeProvider.GetUtcNow();

        lock (_alienActorLock)
        {
            if (_alienRaceDefinitions.Count == 0)
            {
                return DeactivateAlienTraders();
            }

            lock (_playerRegistrationLock)
            {
                foreach (var alien in _players.Values.Where(player =>
                    player.IsAlien && !player.IsEliminated))
                {
                    ActivateRestoredAlien(alien, now);
                }

                foreach (var definition in GetAlienRaceDefinitions())
                {
                    var raceName = definition.SingularName;
                    var desiredPopulation = definition.Behavior.StartingPopulation;
                    var activePopulation = _players.Values.Count(player =>
                        player.IsAlien &&
                        !player.IsEliminated &&
                        player.AlienRaceName.Equals(raceName, StringComparison.OrdinalIgnoreCase));
                    var builtInSeeds = AlienTraderSeeds
                        .Where(seed => seed.RaceName.Equals(raceName, StringComparison.OrdinalIgnoreCase))
                        .ToArray();
                    var ordinal = _players.Values.Count(player =>
                        player.IsAlien &&
                        player.AlienRaceName.Equals(raceName, StringComparison.OrdinalIgnoreCase)) + 1;
                    while (activePopulation < desiredPopulation)
                    {
                        PlayerState alien;
                        if (GenerationSettings is not null)
                        {
                            alien = CreateAlienReinforcement(raceName, ordinal, 0, now);
                        }
                        else
                        {
                            var seedIndex = Array.FindIndex(
                                builtInSeeds,
                                seed => !_players.ContainsKey(seed.Id));
                            if (seedIndex >= 0)
                            {
                                var seedOrdinal = seedIndex + 1;
                                var seed = builtInSeeds[seedIndex];
                                var sectorId = FindAlienHomeworldSector(seed.RaceName) ??
                                    (_sectors.ContainsKey(seed.SectorId)
                                        ? seed.SectorId
                                        : _sectors.Keys.Min());
                                var shipType = ResolveInitialAlienShipType(
                                    definition,
                                    seed.ShipType,
                                    seedOrdinal);
                                seed = seed with { ShipType = shipType };
                                alien = CreateAlienTrader(seed, sectorId, now);
                                PlaceAlienWithinHomeSpace(alien);
                            }
                            else
                            {
                                alien = CreateAlienReinforcement(raceName, ordinal, 0, now);
                            }
                        }

                        while (_players.ContainsKey(alien.Id))
                        {
                            ordinal++;
                            alien = CreateAlienReinforcement(raceName, ordinal, 0, now);
                        }

                        _players[alien.Id] = alien;
                        activePopulation++;
                        ordinal++;
                        added++;
                    }
                }
            }
        }

        return added;
    }

    private int DeactivateAlienTraders()
    {
        var changed = 0;
        foreach (var alien in _players.Values.Where(player => player.IsAlien))
        {
            if (alien.IsOnline ||
                alien.PendingAlienReactionTargetPlayerId is not null ||
                alien.PendingAlienReactionTargetShipOwnerId is not null)
            {
                changed++;
            }

            alien.IsOnline = false;
            alien.PendingAlienReactionTargetPlayerId = null;
            alien.PendingAlienReactionTargetShipOwnerId = null;
            alien.PendingAlienReactionTargetShipId = null;
            alien.PendingAlienReactionDueAtUtc = default;
            alien.PendingAlienReactionIsProvoked = false;
        }

        return changed;
    }

    private void ActivateRestoredAlien(PlayerState alien, DateTimeOffset now)
    {
        if (alien.IsEscapePod)
        {
            EliminateAlienAfterShipLoss(alien, alien.CurrentSectorId);
            return;
        }

        alien.IsOnline = true;
        RefreshAlienRankTitle(alien);
        RepairRestoredAlienHomeBehavior(alien);
        alien.AlienExploredSectorIds ??= [];
        alien.AlienExploredSectorIds.Add(alien.CurrentSectorId);
        if (alien.AlienAiMode == AlienAiMode.Sleep)
        {
            alien.AlienAiMode = AlienAiMode.Seek;
        }

        if (alien.NextAlienMoveAtUtc == default)
        {
            ScheduleNextAlienAction(alien, now);
        }
    }

    private long? FindAlienHomeworldSector(string raceName)
    {
        var definition = GetAlienRaceDefinitions().FirstOrDefault(candidate =>
            candidate.SingularName.Equals(raceName, StringComparison.OrdinalIgnoreCase));
        if (definition?.Homeworld is null)
        {
            return null;
        }

        foreach (var sectorId in _planetSectorIds.Order())
        {
            var sector = _sectors[sectorId];
            if (GetPlanetInventories(sector).Any(inventory => IsAlienRaceHomeworld(inventory, definition)))
            {
                return sector.Id;
            }
        }

        return null;
    }

    private static bool IsAlienRaceHomeworld(PlanetInventory inventory, AlienRaceDefinition definition) =>
        string.Equals(inventory.AlienHomeworldRaceId, definition.RaceId, StringComparison.OrdinalIgnoreCase);

    private void RestoreLegacyAlienHomeworldIdentities()
    {
        var planets = _planetSectorIds.SelectMany(id => GetPlanetInventories(_sectors[id])).ToArray();
        foreach (var definition in GetAlienRaceDefinitions().Where(race => race.Homeworld is not null))
        {
            if (planets.Any(inventory => IsAlienRaceHomeworld(inventory, definition))) continue;
            var candidates = planets.Where(inventory => inventory.AlienHomeworldRaceId is null &&
                inventory.CreatorName.Equals(definition.SingularName, StringComparison.OrdinalIgnoreCase)).ToArray();
            // Ownership and names can change after capture. Do not guess when old
            // creator metadata identifies more than one possible homeworld.
            if (candidates.Length == 1) candidates[0].AlienHomeworldRaceId = definition.RaceId;
        }
    }

    private PlayerState CreateAlienTrader(
        AlienTraderSeed seed,
        long sectorId,
        DateTimeOffset now)
    {
        var behavior = ResolveAlienBehaviorProfile(seed.RaceName);
        var alien = new PlayerState(seed.Id, seed.Name, sectorId, "@alien/" + seed.Id.ToString("N"))
        {
            IsAlien = true,
            AlienRaceName = seed.RaceName,
            AlienRankTitle = seed.RankTitle,
            AlienAiMode = AlienAiMode.Seek,
            AlienHomeSectorId = HasAlienHomeBehavior(behavior)
                ? FindAlienHomeworldSector(seed.RaceName) ?? sectorId
                : null,
            NextAlienMoveAtUtc = now + AlienActorPollingInterval,
            IsOnline = true,
            Turns = -1,
            Credits = seed.Credits,
            Alignment = seed.Alignment,
            Experience = seed.Experience,
            OnlineAutoFleeEnabled = true,
            ShipName = seed.ShipName,
            ShipType = seed.ShipType,
            CorbomiteDevices = 0
        };

        var ship = alien.Ships[alien.ShipId];
        ship.Name = seed.ShipName;
        ship.Type = seed.ShipType;
        ship.SectorId = sectorId;
        ship.CorbomiteDevices = 0;
        ApplyAlienHullDefinition(ship);
        ship.Holds = ship.MaxHolds;
        ship.Fighters = Math.Min(seed.Fighters, ship.MaxFighters);
        ship.Shields = ship.MaxShields;
        ApplyShip(alien, ship);
        RefreshAlienRankTitle(alien);
        alien.AlienExploredSectorIds.Add(sectorId);
        EnsureAlienHomeSpace(alien);
        return alien;
    }

    private static bool HasAlienHomeBehavior(AlienBehaviorProfile profile) =>
        profile.HasHomeSector ||
        profile.StaysHome ||
        profile.HasHomeworld ||
        profile.RestrictWeakToHomeSpace;

    private void RepairRestoredAlienHomeBehavior(PlayerState alien)
    {
        var definition = GetAlienRaceDefinitions().FirstOrDefault(candidate =>
            candidate.SingularName.Equals(alien.AlienRaceName, StringComparison.OrdinalIgnoreCase));
        if (definition is null)
        {
            return;
        }

        var behavior = definition.Behavior;

        if (!HasAlienHomeBehavior(behavior))
            alien.AlienHomeSectorId = null;
        else if (alien.AlienHomeSectorId is not { } homeSectorId || !_sectors.ContainsKey(homeSectorId))
            alien.AlienHomeSectorId = FindAlienHomeworldSector(alien.AlienRaceName);
        alien.AlienHomeSpaceSectorIds ??= [];
        alien.AlienRaceGrudgePlayerIds ??= [];
        alien.AlienSatisfiedGrudgePlayerIds ??= [];
        EnsureAlienHomeSpace(alien);
        SynchronizeAlienRaceGrudges(alien.AlienRaceName);
    }

    private void EnsureAlienHomeSpace(PlayerState alien)
    {
        var profile = ResolveAlienBehaviorProfile(alien.AlienRaceName);
        if ((!profile.HasHomeSector && !profile.RestrictWeakToHomeSpace) ||
            alien.AlienHomeSectorId is not { } homeSectorId ||
            !_sectors.ContainsKey(homeSectorId))
        {
            alien.AlienHomeSpaceSectorIds = [];
            return;
        }

        var existing = _players.Values.FirstOrDefault(candidate =>
            candidate.IsAlien &&
            candidate.Id != alien.Id &&
            candidate.AlienRaceName.Equals(alien.AlienRaceName, StringComparison.OrdinalIgnoreCase) &&
            candidate.AlienHomeSpaceSectorIds is { Count: > 0 });
        if (existing is not null)
        {
            alien.AlienHomeSpaceSectorIds = new SortedSet<long>(existing.AlienHomeSpaceSectorIds);
            return;
        }

        var minimumRim = ResolveAlienRaceDefinition(alien.AlienRaceName)
            .Homeworld?.MinimumOuterSector ?? 10;
        minimumRim = Math.Clamp(minimumRim, 0, 36);
        var rimCount = minimumRim + PositiveModulo(
            StableAlienSeed(alien.AlienRaceName + " homespace", 0),
            37 - minimumRim);

        var selected = new SortedSet<long> { homeSectorId };
        var frontier = new Queue<long>();
        foreach (var adjacent in GetReciprocalAlienWarps(homeSectorId))
        {
            if (selected.Add(adjacent))
            {
                frontier.Enqueue(adjacent);
            }
        }

        var targetCount = Math.Min(_sectors.Count, selected.Count + rimCount);
        while (frontier.Count > 0 && selected.Count < targetCount)
        {
            var sectorId = frontier.Dequeue();
            foreach (var adjacent in GetReciprocalAlienWarps(sectorId)
                         .OrderBy(candidate => StableAlienSeed(
                             alien.AlienRaceName + " homespace sector " + candidate,
                             selected.Count)))
            {
                if (!selected.Add(adjacent))
                {
                    continue;
                }

                frontier.Enqueue(adjacent);
                if (selected.Count >= targetCount)
                {
                    break;
                }
            }
        }

        alien.AlienHomeSpaceSectorIds = selected;
    }

    private IEnumerable<long> GetReciprocalAlienWarps(long sectorId)
    {
        if (!_sectors.TryGetValue(sectorId, out var sector))
        {
            return [];
        }

        return sector.Warps
            .Where(destination =>
                _sectors.TryGetValue(destination, out var destinationSector) &&
                destinationSector.Warps.Contains(sectorId))
            .Order();
    }

    private void PlaceAlienWithinHomeSpace(PlayerState alien)
    {
        if (alien.AlienHomeSpaceSectorIds.Count == 0)
        {
            return;
        }

        var candidates = alien.AlienHomeSpaceSectorIds
            .Where(sectorId =>
                !ResolveAlienBehaviorProfile(alien.AlienRaceName).FederationShy ||
                !_sectors[sectorId].Region.Contains("Federation", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (candidates.Length == 0)
        {
            candidates = alien.AlienHomeSpaceSectorIds.ToArray();
        }

        var destination = candidates[PositiveModulo(
            StableAlienSeed(alien.AlienRaceName + " homespace spawn", alien.Id.GetHashCode()),
            candidates.Length)];
        alien.CurrentSectorId = destination;
        alien.PreviousSectorId = null;
        alien.AlienExploredSectorIds.Add(destination);
        SyncCurrentShip(alien);
    }

    public int AdvanceServerActors()
    {
        lock (_executionGate)
        {
            lock (_alienActorLock)
            {
                return AdvanceAlienTraders() + (_externRequiresCheckpoint ? 0 : AdvanceFederationExtern()) +
                    AdvancePendingPhotonStrikes(_timeProvider.GetUtcNow()) +
                    AdvancePhotonWaves() + AdvanceAccessSchedule() +
                    AdvancePeriodicHighScoreReport(_timeProvider.GetUtcNow());
            }
        }
    }

    public int AdvanceTimedActions()
    {
        lock (_executionGate)
        {
            lock (_alienActorLock)
            {
                return AdvancePendingPhotonStrikes(_timeProvider.GetUtcNow()) +
                    AdvancePhotonWaves();
            }
        }
    }

    public int AdvanceAlienActors()
    {
        lock (_executionGate)
        {
            lock (_alienActorLock)
            {
                AdvancePlanetaryEconomy(force: false);
                if (_alienRaceDefinitions.Count == 0 || AliensAreSleeping())
                {
                    return 0;
                }

                return AdvanceAlienPopulation() + AdvanceAlienTraders();
            }
        }
    }

    public int AdvanceAlienReactions()
    {
        lock (_executionGate)
        {
            lock (_alienActorLock)
            {
                if (_alienRaceDefinitions.Count == 0 || AliensAreSleeping())
                {
                    return 0;
                }

                return AdvancePendingAlienReactions();
            }
        }
    }

    private bool AliensAreSleeping() =>
        _gameplayRules.AlienSleepWhenNoPlayers &&
        !_players.Values.Any(player => player.IsOnline && !player.IsAlien && !player.IsObserver);

    private int AdvancePendingAlienReactions()
    {
        var now = _timeProvider.GetUtcNow();
        var changed = 0;
        foreach (var alien in _players.Values
                     .Where(candidate =>
                         candidate.IsAlien &&
                         (candidate.PendingAlienReactionTargetPlayerId is not null ||
                          candidate.PendingAlienReactionTargetShipOwnerId is not null) &&
                         candidate.PendingAlienReactionDueAtUtc <= now)
                     .OrderBy(candidate => candidate.PendingAlienReactionDueAtUtc)
                     .ThenBy(candidate => candidate.Id))
        {
            var targetId = alien.PendingAlienReactionTargetPlayerId;
            var wasProvoked = alien.PendingAlienReactionIsProvoked;
            alien.PendingAlienReactionTargetPlayerId = null;
            alien.PendingAlienReactionTargetShipOwnerId = null;
            alien.PendingAlienReactionTargetShipId = null;
            alien.PendingAlienReactionDueAtUtc = default;
            alien.PendingAlienReactionIsProvoked = false;
            changed++;

            if (targetId is not { } id ||
                !_players.TryGetValue(id, out var target) ||
                target.IsEliminated ||
                alien.IsEliminated ||
                alien.IsEscapePod ||
                target.CurrentSectorId != alien.CurrentSectorId)
            {
                continue;
            }

            var profile = ResolveAlienBehaviorProfile(alien.AlienRaceName);
            if (!wasProvoked || profile.Protective)
            {
                ResolveAlienAttackAgainstTarget(alien, target, now, wasProvoked);
                ScheduleNextAlienAction(alien, now);
                continue;
            }

            var sector = _sectors[alien.CurrentSectorId];
            var destinations = sector.Warps.Where(_sectors.ContainsKey).Order().ToArray();
            if (destinations.Length == 0)
            {
                continue;
            }

            var departureObservers = GetOnlineHumanObservers(alien.CurrentSectorId);
            var destination = SelectAlienDestination(alien, destinations);
            if (destination is null)
            {
                ScheduleNextAlienAction(alien, now);
                continue;
            }

            if (TryHoldAlienDeparture(alien))
            {
                ScheduleNextAlienAction(alien, now);
                continue;
            }

            alien.AlienAiMode = AlienAiMode.Move;
            alien.AlienMoveCounter = unchecked(alien.AlienMoveCounter + 1);
            MovePlayerToSector(alien, destination.Value);
            alien.AlienExploredSectorIds.Add(destination.Value);
            ScheduleNextAlienAction(alien, now);
            QueueAlienMovementNotifications(
                alien,
                departureObservers,
                GetOnlineHumanObservers(destination.Value));
        }

        return changed;
    }

    public int AdvanceMaintenanceActors(Action<OpenTwGameSnapshot>? checkpointExtern = null)
    {
        lock (_executionGate)
        {
            lock (_alienActorLock)
            {
                var externChanges = !_externRequiresCheckpoint || checkpointExtern is not null
                    ? AdvanceFederationExtern(checkpointExtern) : 0;
                return externChanges + AdvanceAccessSchedule();
            }
        }
    }

    private int AdvancePhotonWaves()
    {
        if (_activePhotonWaveSectorIds.Count == 0)
        {
            return 0;
        }

        var now = _timeProvider.GetUtcNow();
        var expired = 0;
        foreach (var sectorId in _activePhotonWaveSectorIds.Order().ToArray())
        {
            if (!_sectors.TryGetValue(sectorId, out var sector))
            {
                _activePhotonWaveSectorIds.Remove(sectorId);
                continue;
            }

            if (sector.PhotonWaveExpiresAtUtc is not { } expiresAt || expiresAt > now)
            {
                continue;
            }

            var launcherPlayerId = sector.PhotonWaveLauncherPlayerId;
            sector.PhotonWaveExpiresAtUtc = null;
            sector.PhotonWaveLauncherPlayerId = null;
            _activePhotonWaveSectorIds.Remove(sectorId);
            expired++;

            if (launcherPlayerId is { } playerId &&
                _players.TryGetValue(playerId, out var launcher) &&
                launcher.IsOnline &&
                !launcher.IsEliminated)
            {
                launcher.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                    "Photon Wave Duration has ended in sector " +
                    sector.Id.ToString(CultureInfo.InvariantCulture)));
            }
        }

        return expired;
    }

    private int AdvanceAlienTraders()
    {
        var now = _timeProvider.GetUtcNow();
        PurgeProtectedSectorFighters();
        var changed = 0;
        foreach (var alien in _players.Values
            .Where(player => player.IsAlien && player.IsOnline && !player.IsEliminated)
            .OrderBy(player => player.Id))
        {
            if (alien.NextAlienMoveAtUtc == default)
            {
                ScheduleNextAlienAction(alien, now);
                continue;
            }

            if (alien.PendingAlienReactionTargetPlayerId is not null ||
                alien.PendingAlienReactionTargetShipOwnerId is not null ||
                alien.NextAlienMoveAtUtc > now ||
                !_sectors.TryGetValue(alien.CurrentSectorId, out var currentSector))
            {
                continue;
            }

            var profile = ResolveAlienBehaviorProfile(alien.AlienRaceName);
            ScheduleNextAlienAction(alien, now);
            alien.AlienMoveAttemptCounter = unchecked(alien.AlienMoveAttemptCounter + 1);
            changed++;
            if (!ShouldAlienMoveOnAttempt(alien, profile, now))
            {
                continue;
            }

            if (TryFortifyAlienTerritory(alien, currentSector, profile))
            {
                ScheduleNextAlienAction(alien, now);
                continue;
            }

            alien.AlienAiMode = SelectAlienAiMode(alien, currentSector);
            if (alien.AlienAiMode == AlienAiMode.Attack)
            {
                ResolveAlienAutonomousAttack(alien, currentSector, now);
                if (alien.IsEliminated)
                {
                    continue;
                }

                if (ResolveAlienPlanetaryAssault(alien, currentSector, now))
                {
                    ScheduleNextAlienAction(alien, now);
                    continue;
                }
            }

            if (alien.AlienAiMode == AlienAiMode.Resupply)
            {
                QueueAlienResupplyNotification(alien, currentSector, landing: true);
                ResupplyAlien(alien, currentSector, profile);
                QueueAlienResupplyNotification(alien, currentSector, landing: false);
                alien.AlienAiMode = AlienAiMode.Seek;
                ScheduleNextAlienAction(alien, now);
                continue;
            }

            if (alien.AlienAiMode == AlienAiMode.Trade &&
                currentSector.Port is { IsUnderConstruction: false })
            {
                AdvancePortEconomy(currentSector.Port);
                QueueAlienPortNotification(alien, currentSector, landing: true);
                if (ShouldAlienRobPort(alien, profile) &&
                    CanAlienCommitPortCrime(alien, currentSector.Port, profile))
                {
                    alien.AlienAiMode = AlienAiMode.Rob;
                    if (ResolveAlienPortCrime(alien, currentSector.Port, profile))
                    {
                        UpdateAlienPortPair(alien, currentSector);
                    }
                    else
                    {
                        ClearAlienPortPair(alien);
                    }
                }
                else
                {
                    var hadActivePortPair = HasActiveAlienPortPair(alien);
                    var pairTransition = AlienPortPairTransition.None;
                    if (hadActivePortPair)
                    {
                        pairTransition = UpdateAlienPortPair(alien, currentSector);
                    }

                    ResolveAlienPortTrade(alien, currentSector);
                    if (hadActivePortPair && pairTransition == AlienPortPairTransition.Active)
                    {
                        pairTransition = UpdateAlienPortPair(alien, currentSector);
                    }
                    else if (!hadActivePortPair)
                    {
                        pairTransition = UpdateAlienPortPair(alien, currentSector);
                    }

                    if (pairTransition == AlienPortPairTransition.Active &&
                        AlienCanPurchaseClassZeroUpgrade(alien, profile))
                    {
                        ClearAlienPortPair(alien);
                        pairTransition = AlienPortPairTransition.Stopped;
                    }

                    if (pairTransition == AlienPortPairTransition.Stopped ||
                        (pairTransition == AlienPortPairTransition.Finished &&
                         AlienCanPurchaseClassZeroUpgrade(alien, profile)))
                    {
                        RouteAlienToClassZeroMaintenance(alien);
                    }
                }

                QueueAlienPortNotification(alien, currentSector, landing: false);
            }

            var engageNonOffensiveFighters = AlienModeEngagesNonOffensiveFighters(alien);
            if (alien.AlienAiMode == AlienAiMode.Seek)
            {
                alien.AlienAiMode = AlienAiMode.Scan;
                ScanAlienSurroundings(alien, currentSector);
            }

            if (TryAlienTransWarp(alien, now, engageNonOffensiveFighters))
            {
                continue;
            }

            var destinations = currentSector.Warps
                .Where(_sectors.ContainsKey)
                .Order()
                .ToArray();
            if (destinations.Length == 0)
            {
                ScheduleNextAlienAction(alien, now);
                continue;
            }

            var destination = SelectAlienDestination(alien, destinations);
            if (destination is null)
            {
                ScheduleNextAlienAction(alien, now);
                continue;
            }

            if (TryHoldAlienDeparture(alien))
            {
                ScheduleNextAlienAction(alien, now);
                continue;
            }

            alien.AlienAiMode = AlienAiMode.Move;
            var departureObservers = GetOnlineHumanObservers(alien.CurrentSectorId);
            alien.AlienMoveCounter = unchecked(alien.AlienMoveCounter + 1);
            MovePlayerToSector(alien, destination.Value);
            alien.AlienExploredSectorIds.Add(destination.Value);
            if (alien.AlienTargetSectorId == destination.Value)
            {
                alien.AlienTargetSectorId = null;
            }
            ScheduleNextAlienAction(alien, now);
            QueueAlienMovementNotifications(
                alien,
                departureObservers,
                GetOnlineHumanObservers(destination.Value));
            var destroyedByHazards = ResolveAlienSectorEntryHazards(
                alien,
                _sectors[destination.Value],
                now);
            if (!destroyedByHazards)
            {
                ResolveAlienFighterOperations(
                    alien,
                    _sectors[destination.Value],
                    now,
                    engageNonOffensiveFighters);
                ResolveOrScheduleAlienAutonomousAttack(
                    alien,
                    _sectors[destination.Value],
                    now,
                    defer: true);
            }

            changed += MoveAlienFleetWingmates(
                alien,
                currentSector.Id,
                destination.Value,
                now,
                engageNonOffensiveFighters);
        }

        return changed;
    }

    private void PurgeProtectedSectorFighters()
    {
        for (var sectorId = 1L; sectorId <= ProtectedFedSpaceSectorCount; sectorId++)
        {
            PurgeProtectedSectorFighters(sectorId);
        }

        foreach (var sectorId in _stardockSectorIds)
        {
            if (sectorId > ProtectedFedSpaceSectorCount)
            {
                PurgeProtectedSectorFighters(sectorId);
            }
        }
    }

    private void PurgeProtectedSectorFighters(long sectorId)
    {
        if (!_sectors.TryGetValue(sectorId, out var sector) ||
            sector.Fighters <= 0 ||
            sector.FighterOwnerPlayerId is not null ||
            sector.FighterOwnerCorporationNumber is not null)
        {
            return;
        }

        ClearSectorFighterOwnership(sector);
        sector.Fighters = 0;
    }

    private int MoveAlienFleetWingmates(
        PlayerState leader,
        long originSectorId,
        long destinationSectorId,
        DateTimeOffset now,
        bool engageNonOffensiveFighters)
    {
        var profile = ResolveAlienBehaviorProfile(leader.AlienRaceName);
        if (!profile.FormsFleets || profile.FleetSize <= 1)
        {
            return 0;
        }

        var wingmates = _players.Values
            .Where(candidate =>
                candidate.IsAlien &&
                candidate.IsOnline &&
                !candidate.IsEliminated &&
                candidate.Id != leader.Id &&
                candidate.CurrentSectorId == originSectorId &&
                candidate.AlienRaceName.Equals(
                    leader.AlienRaceName,
                    StringComparison.OrdinalIgnoreCase))
            .OrderBy(candidate => candidate.Id)
            .Take(profile.FleetSize - 1)
            .ToArray();

        var moved = 0;
        foreach (var wingmate in wingmates)
        {
            wingmate.AlienMoveAttemptCounter = unchecked(wingmate.AlienMoveAttemptCounter + 1);
            if (TryHoldAlienDeparture(wingmate))
            {
                ScheduleNextAlienAction(wingmate, now);
                continue;
            }

            var departureObservers = GetOnlineHumanObservers(originSectorId);
            wingmate.AlienAiMode = AlienAiMode.Move;
            wingmate.AlienMoveCounter = unchecked(wingmate.AlienMoveCounter + 1);
            MovePlayerToSector(wingmate, destinationSectorId);
            wingmate.AlienExploredSectorIds.Add(destinationSectorId);
            wingmate.AlienTargetSectorId = null;
            ScheduleNextAlienAction(wingmate, now);
            QueueAlienMovementNotifications(
                wingmate,
                departureObservers,
                GetOnlineHumanObservers(destinationSectorId));
            var destination = _sectors[destinationSectorId];
            var destroyedByHazards = ResolveAlienSectorEntryHazards(wingmate, destination, now);
            if (!destroyedByHazards)
            {
                ResolveAlienFighterOperations(
                    wingmate,
                    destination,
                    now,
                    engageNonOffensiveFighters);
                ResolveOrScheduleAlienAutonomousAttack(
                    wingmate,
                    destination,
                    now,
                    defer: true);
            }

            moved++;
        }

        return moved;
    }

    private int AdvanceAlienPopulation()
    {
        var now = _timeProvider.GetUtcNow();
        var gameAgeDays = Math.Max(0, (int)Math.Floor((now - _createdAtUtc).TotalDays));
        var lastPopulationDay = Math.Max(
            0,
            (int)Math.Floor((_lastAlienPopulationUpdateAtUtc - _createdAtUtc).TotalDays));
        var lastMaintenanceDay = _lastAlienHomeMaintenanceAtUtc == default
            ? -1
            : Math.Max(
                0,
                (int)Math.Floor((_lastAlienHomeMaintenanceAtUtc - _createdAtUtc).TotalDays));
        if (lastPopulationDay >= gameAgeDays && lastMaintenanceDay >= gameAgeDays)
        {
            return 0;
        }

        AdvanceAlienHomeMaintenance(now, gameAgeDays);
        var added = 0;
        lock (_playerRegistrationLock)
        {
            var activePopulationByRace = _players.Values
                .Where(player => player.IsAlien && !player.IsEliminated)
                .GroupBy(player => player.AlienRaceName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
            var totalRecordsByRace = _players.Values
                .Where(player => player.IsAlien)
                .GroupBy(player => player.AlienRaceName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
            foreach (var definition in GetAlienRaceDefinitions()
                .OrderBy(candidate => candidate.SingularName, StringComparer.OrdinalIgnoreCase))
            {
                var raceName = definition.SingularName;
                var profile = definition.Behavior;
                var desiredPopulation = CalculateAlienPopulationForAge(profile, gameAgeDays);
                var activePopulation = activePopulationByRace.GetValueOrDefault(raceName);
                var ordinal = totalRecordsByRace.GetValueOrDefault(raceName) + 1;

                while (activePopulation < desiredPopulation)
                {
                    var alien = CreateAlienReinforcement(raceName, ordinal, gameAgeDays, now);
                    while (_players.ContainsKey(alien.Id))
                    {
                        ordinal++;
                        alien = CreateAlienReinforcement(raceName, ordinal, gameAgeDays, now);
                    }

                    _players[alien.Id] = alien;
                    activePopulation++;
                    ordinal++;
                    added++;
                }
            }
        }

        _lastAlienPopulationUpdateAtUtc = now;
        return added;
    }

    private void AdvanceAlienHomeMaintenance(DateTimeOffset now, int gameAgeDays)
    {
        var initialMaintenance = _lastAlienHomeMaintenanceAtUtc == default;
        var lastMaintenanceDay = initialMaintenance
            ? -1
            : Math.Max(
                0,
                (int)Math.Floor((_lastAlienHomeMaintenanceAtUtc - _createdAtUtc).TotalDays));
        if (lastMaintenanceDay >= gameAgeDays)
        {
            return;
        }

        _lastAlienHomeMaintenanceAtUtc = now;
        foreach (var definition in GetAlienRaceDefinitions()
            .Where(candidate =>
                candidate.Behavior.HasHomeSector &&
                gameAgeDays >= candidate.Behavior.StartingPopulationDay &&
                candidate.Homeworld is not null)
            .OrderBy(candidate => candidate.SingularName, StringComparer.OrdinalIgnoreCase))
        {
            var raceAliens = _players.Values
                .Where(player =>
                    player.IsAlien &&
                    !player.IsEliminated &&
                    player.AlienRaceName.Equals(
                        definition.SingularName,
                        StringComparison.OrdinalIgnoreCase))
                .OrderBy(player => player.Id)
                .ToArray();
            var locatedHomeworldSectorId = FindAlienHomeworldSector(definition.SingularName);
            var configuredHomeSectorId = raceAliens
                .Select(player => player.AlienHomeSectorId)
                .FirstOrDefault(sectorId => sectorId is not null && _sectors.ContainsKey(sectorId.Value));
            var homeSectorId = configuredHomeSectorId ?? locatedHomeworldSectorId;
            if (homeSectorId is not { } resolvedHomeSectorId ||
                !_sectors.TryGetValue(resolvedHomeSectorId, out var homeSector))
            {
                continue;
            }

            var rebuiltHomeworld = locatedHomeworldSectorId is null;
            if (rebuiltHomeworld)
            {
                BuildAlienHomeworld(definition, homeSector);
            }

            foreach (var alien in raceAliens)
            {
                alien.AlienHomeSectorId = resolvedHomeSectorId;
                EnsureAlienHomeSpace(alien);
            }

            if (raceAliens.FirstOrDefault() is { } homeDefender)
            {
                MaintainAlienHomeSectorDefenses(
                    definition,
                    homeDefender,
                    homeSector,
                    gameAgeDays,
                    initialMaintenance || rebuiltHomeworld);
            }

            if (rebuiltHomeworld && definition.Behavior.FortifiesHomeworld)
            {
                if (raceAliens.FirstOrDefault() is { } builder &&
                    FindAlienHomeworldInventory(builder, homeSector) is { } homeworld)
                {
                    FortifyRebuiltAlienHomeworld(builder, homeSector, homeworld);
                }
            }

            EnsureAlienPrimaryOutpost(definition, homeSector);
        }
    }

    private void MaintainAlienHomeSectorDefenses(
        AlienRaceDefinition definition,
        PlayerState alien,
        Sector homeSector,
        int gameAgeDays,
        bool initialize)
    {
        if (IsFederationArmamentSector(homeSector.Id))
        {
            return;
        }

        var ageRatio = CalculateAlienMaximumRankDayRatio(definition, gameAgeDays);
        var fighterMaximum = initialize
            ? Math.Min(100_000, (int)Math.Truncate(92_000d * ageRatio + 8_000d))
            : Math.Min(10_000, (int)Math.Truncate(9_000d * ageRatio + 1_000d));
        var fighterMinimum = initialize
            ? fighterMaximum / 2
            : fighterMaximum * 3 / 4;
        var fighters = _randomNext(fighterMinimum, fighterMaximum + 1);
        AddAlienHomeSectorFighters(homeSector, alien, fighters);

        if (!definition.Behavior.Aggressive)
        {
            return;
        }

        var mines = initialize
            ? NextAlienInitialHomeSectorMines(ageRatio)
            : _randomNext(5, 11);
        AddAlienHomeSectorArmidMines(homeSector, alien, mines);
    }

    private static double CalculateAlienMaximumRankDayRatio(
        AlienRaceDefinition definition,
        int gameAgeDays)
    {
        if (definition.MaximumRankDay == 0)
        {
            return 1d;
        }

        var elapsedDays = Math.Max(
            0,
            gameAgeDays - definition.Behavior.StartingPopulationDay);
        return Math.Min(elapsedDays, definition.MaximumRankDay) /
            (double)definition.MaximumRankDay;
    }

    private int NextAlienInitialHomeSectorMines(double ageRatio)
    {
        var maximum = Math.Min(255, (int)Math.Truncate(235d * ageRatio + 25d));
        return _randomNext(maximum / 2, maximum + 1);
    }

    private void AddAlienHomeSectorFighters(
        Sector sector,
        PlayerState alien,
        long fighters)
    {
        if (fighters <= 0)
        {
            return;
        }

        if (sector.Fighters == 0)
        {
            SetAlienSectorFighterOwnership(sector, alien, fighters);
            return;
        }

        if (IsSectorFortifiedByAlienRace(sector, alien.AlienRaceName))
        {
            sector.Fighters = checked(sector.Fighters + fighters);
        }
    }

    private void AddAlienHomeSectorArmidMines(
        Sector sector,
        PlayerState alien,
        long mines)
    {
        if (mines <= 0 ||
            sector.ArmidMines > 0 && sector.ArmidMineOwnerPlayerId != alien.Id)
        {
            return;
        }

        var deployed = Math.Min(mines, byte.MaxValue - sector.ArmidMines);
        if (deployed <= 0)
        {
            return;
        }

        var pluralName = ResolveAlienRaceDefinition(alien.AlienRaceName).PluralName.Trim();
        var ownerName = pluralName.StartsWith("the ", StringComparison.OrdinalIgnoreCase)
            ? pluralName
            : "the " + pluralName;
        sector.ArmidMines += deployed;
        sector.ArmidMineOwner = "belong to " + ownerName;
        sector.ArmidMineOwnerPlayerId = alien.Id;
        sector.ArmidMineOwnerCorporationNumber = null;
        sector.ArmidMineOwnerName = ownerName;
    }

    private void BuildAlienHomeworld(AlienRaceDefinition definition, Sector homeSector)
    {
        var homeworld = definition.Homeworld ??
            throw new InvalidOperationException("Alien homeworld definition is missing.");
        var inventory = PlanetInventory.CreateDefault();
        var now = _timeProvider.GetUtcNow();
        inventory.RegistryNumber = _nextPlanetRegistryNumber++;
        inventory.CreatorName = definition.SingularName;
        inventory.AlienHomeworldRaceId = definition.RaceId;
        inventory.OwnerName = definition.SingularName;
        inventory.Ownership = new(PlanetOwnerKind.AlienRace, AlienRaceId: definition.RaceId);
        inventory.TreasuryInterestUpdatedAtUtc = now;
        inventory.ProductionUpdatedAtUtc = now;
        var planetClass = homeworld.PlanetCategoryNumber is { } categoryNumber
            ? _planetCatalog.FirstOrDefault(entry => entry.CategoryNumber == categoryNumber)
            : null;
        planetClass ??= _planetCatalog.FirstOrDefault(entry => entry.BaseClass == homeworld.PlanetClass) ??
            StockPlanetCatalog.Definitions.First(entry => entry.BaseClass == homeworld.PlanetClass);
        inventory.ApplyClassDefinition(planetClass);
        homeworld.ApplyStartingInventory(inventory);
        var fighterMaximum = Math.Max(
            10_000,
            homeworld.StartingCitadelLevel * 18_000 - 26_000);
        inventory.Fighters = _randomNext(fighterMaximum / 2, fighterMaximum + 1);
        inventory.MaximumFighters = Math.Max(inventory.MaximumFighters, inventory.Fighters);
        if (homeworld.StartingCitadelLevel > 1)
        {
            var treasuryMaximum = Math.Max(
                100_000,
                homeworld.StartingCitadelLevel * 80_000 - 60_000);
            inventory.TreasuryCredits =
                _randomNext(treasuryMaximum / 2, treasuryMaximum + 1);
        }

        homeSector.AddPlanet(
            $"({planetClass.ClassCode[0]}) {homeworld.Name}",
            inventory);
    }

    private bool EnsureAlienPrimaryOutpost(
        AlienRaceDefinition definition,
        Sector homeSector)
    {
        var outpostName = definition.SingularName + " Outpost";
        var candidates = GetReciprocalAlienWarps(homeSector.Id)
            .Select(sectorId => _sectors[sectorId])
            .ToArray();
        if (candidates.Length == 0 || candidates.Any(candidate =>
                candidate.Port is { Class: 7 } port &&
                port.Name.Equals(outpostName, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var target = candidates.FirstOrDefault(candidate => candidate.Port is null);
        if (target is null)
        {
            return false;
        }

        if (target.HasPortRadiation)
        {
            target.ClearPortRadiation(restoreSpecialPort: false);
        }

        var fuelOre = _randomNext(300, 601);
        var organics = _randomNext(300, 601);
        var equipment = _randomNext(300, 601);
        var now = _timeProvider.GetUtcNow();
        target.Port = new PortInfo(outpostName, 7, "SSS")
        {
            MaximumProduct = _gameplayRules.PortProductionMaximum,
            FuelOre = fuelOre,
            Organics = organics,
            Equipment = equipment,
            FuelOreMaximum = fuelOre * 10,
            OrganicsMaximum = organics * 10,
            EquipmentMaximum = equipment * 10,
            FuelOreMaximumChangePercent = NextPortMaximumChangePercent("SSS", 0),
            OrganicsMaximumChangePercent = NextPortMaximumChangePercent("SSS", 1),
            EquipmentMaximumChangePercent = NextPortMaximumChangePercent("SSS", 2),
            LastRegenerationAtUtc = now,
            ReportFuelOre = fuelOre,
            ReportOrganics = organics,
            ReportEquipment = equipment,
            LastReportAtUtc = now
        };
        return true;
    }

    private void FortifyRebuiltAlienHomeworld(
        PlayerState alien,
        Sector homeSector,
        PlanetInventory homeworld)
    {
        var existingFighters = CalculateHomeworldFortificationSurplus(homeworld);
        var purchasedFighters = homeworld.TreasuryCredits / 4 / _refitPrices.FighterUnitPrice;
        var minePurchase = CalculateHomeworldFortificationMinePurchase(homeworld);
        var (deployedFighters, deployedMines) = DistributeAlienHomeworldAssets(
            alien,
            homeSector,
            checked(existingFighters + purchasedFighters),
            minePurchase);
        var existingFightersUsed = Math.Min(existingFighters, deployedFighters);
        var purchasedFightersUsed = deployedFighters - existingFightersUsed;
        homeworld.Fighters -= existingFightersUsed;
        var cost = checked(
            purchasedFightersUsed * _refitPrices.FighterUnitPrice +
            deployedMines * _refitPrices.ArmidMineUnitPrice);
        homeworld.TreasuryCredits = Math.Max(0, homeworld.TreasuryCredits - cost);
        alien.AlienAiMode = AlienAiMode.FortifyHomeSpace;
        alien.AlienTargetSectorId = null;
    }

    private static int CalculateAlienPopulationForAge(
        AlienBehaviorProfile profile,
        int gameAgeDays)
    {
        if (gameAgeDays <= profile.StartingPopulationDay)
        {
            return profile.StartingPopulation;
        }

        if (gameAgeDays >= profile.MaximumPopulationDay)
        {
            return profile.MaximumPopulation;
        }

        var elapsedDays = gameAgeDays - profile.StartingPopulationDay;
        var rampDays = Math.Max(1, profile.MaximumPopulationDay - profile.StartingPopulationDay);
        var additionalPopulation =
            (profile.MaximumPopulation - profile.StartingPopulation) * elapsedDays / rampDays;
        return profile.StartingPopulation + additionalPopulation;
    }

    private PlayerState CreateAlienReinforcement(
        string raceName,
        int ordinal,
        int gameAgeDays,
        DateTimeOffset now)
    {
        var definition = ResolveAlienRaceDefinition(raceName);
        var template = AlienTraderSeeds.FirstOrDefault(seed =>
            seed.RaceName.Equals(raceName, StringComparison.OrdinalIgnoreCase)) ??
            new AlienTraderSeed(
                CreateAlienReinforcementId(raceName, 0),
                GenerateAlienName(definition, 0),
                raceName,
                definition.ShowsRank ? "Alien" : string.Empty,
                GenerateAlienShipName(definition, 0),
                definition.ShipSelection.FallbackShipType,
                _sectors.Keys.Min(),
                0,
                0,
                0,
                0);
        var profile = definition.Behavior;
        var spawnAgeDays = CalculateAlienSpawnAge(
            raceName,
            gameAgeDays,
            ordinal,
            profile);
        var fixedIdentityIndex = ordinal - profile.StartingPopulation - 1;
        var configuredIdentities = AlienReinforcementIdentities
            .Where(identity => identity.RaceName.Equals(raceName, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var fixedIdentity = fixedIdentityIndex >= 0 && configuredIdentities.Length > 0
            ? configuredIdentities[fixedIdentityIndex % configuredIdentities.Length]
            : null;
        var name = GenerationSettings is null && fixedIdentity is not null
            ? fixedIdentity.Name
            : GenerateAlienName(definition, ordinal);
        var shipName = GenerationSettings is null && fixedIdentity is not null
            ? fixedIdentity.ShipName
            : GenerateAlienShipName(definition, ordinal);
        var experience = CalculateAlienSpawnExperience(raceName, spawnAgeDays, ordinal);
        var alignment = CalculateAlienSpawnAlignment(
            raceName,
            spawnAgeDays,
            experience,
            ordinal);
        var rankTitle = AlienRankCatalog.ResolveTitle(definition, alignment, experience);
        var shipType = SelectAlienReinforcementShipType(
            definition,
            experience,
            ordinal,
            template.ShipType);
        var sectorId = FindAlienHomeworldSector(raceName) ?? template.SectorId;
        var seed = template with
        {
            Id = CreateAlienReinforcementId(raceName, ordinal),
            Name = name,
            RankTitle = rankTitle,
            ShipName = shipName,
            ShipType = shipType,
            SectorId = sectorId,
            Fighters = CalculateAlienSpawnFighters(
                raceName,
                spawnAgeDays,
                experience,
                ordinal),
            Alignment = alignment,
            Experience = experience,
            Credits = CalculateAlienSpawnCredits(
                raceName,
                spawnAgeDays,
                experience,
                ordinal)
        };
        var alien = CreateAlienTrader(seed, sectorId, now);
        alien.Holds = Math.Min(
            alien.MaxHolds,
            CalculateAlienSpawnHolds(raceName, spawnAgeDays, experience, ordinal));
        alien.Shields = Math.Min(
            alien.MaxShields,
            CalculateAlienSpawnShields(raceName, spawnAgeDays, experience, ordinal));
        alien.CorbomiteDevices = CalculateAlienSpawnCorbomite(
            raceName,
            spawnAgeDays,
            alien.Experience,
            ordinal);
        PlaceAlienWithinHomeSpace(alien);
        SyncCurrentShip(alien);
        return alien;
    }

    private string SelectAlienReinforcementShipType(
        AlienRaceDefinition definition,
        long generatedExperience,
        int ordinal,
        string fallbackShipType)
    {
        var raceName = definition.SingularName;
        var selection = definition.ShipSelection;
        var candidates = ShipCatalog
            .Where(ship =>
                IsAlienShipEligible(ship, selection, raceName))
            .Select(ship => new
            {
                Ship = ship,
                Threshold = CalculateAlienShipExperienceThreshold(definition, ship)
            })
            .OrderBy(candidate => candidate.Threshold)
            .ThenBy(candidate => candidate.Ship.CategoryNumber)
            .ThenBy(candidate => candidate.Ship.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (candidates.Length == 0)
        {
            return fallbackShipType;
        }

        var eligibleShips = candidates
            .Where(candidate => generatedExperience >= candidate.Threshold)
            .Select(candidate => candidate.Ship)
            .ToArray();
        if (eligibleShips.Length == 0)
        {
            var firstThreshold = candidates[0].Threshold;
            eligibleShips = candidates
                .TakeWhile(candidate => candidate.Threshold == firstThreshold)
                .Select(candidate => candidate.Ship)
                .ToArray();
        }

        var index = checked((int)AlienSpawnRoll(
            raceName,
            "ship type",
            ordinal,
            eligibleShips.Length - 1L));
        return eligibleShips[index].Name;
    }

    private long CalculateAlienShipExperienceThreshold(
        AlienRaceDefinition definition,
        ShipClassDefinition ship)
    {
        var cacheKey = (definition.SingularName, ship.CategoryNumber, ship.Name);
        if (_alienShipAccessThresholds.TryGetValue(cacheKey, out var cachedThreshold))
        {
            return cachedThreshold;
        }

        var accessDay = CalculateAlienShipAccessDay(
            ship.AlienRoleMask,
            definition.ShipSelection.EffectiveEligibilityDays);
        var maximumDay = Math.Max(accessDay, definition.Behavior.MaximumPopulationDay);
        var dayRange = checked((long)maximumDay - accessDay);
        var samples = new long[AlienShipAccessSampleCount];
        var sampleComponent = "ship access " +
            ship.CategoryNumber.ToString(CultureInfo.InvariantCulture) +
            " " + ship.Name;
        for (var sample = 0; sample < samples.Length; sample++)
        {
            var day = accessDay + checked((int)AlienSpawnRoll(
                definition.SingularName,
                sampleComponent + " day",
                sample + 1,
                dayRange));
            samples[sample] = EvaluateAlienFormula(
                definition.SingularName,
                sampleComponent,
                definition.ExperienceFormula,
                day,
                0,
                definition.MaximumRankDay,
                sample + 1);
        }

        Array.Sort(samples);
        var percentileIndex = (int)Math.Ceiling(samples.Length * 0.75d) - 1;
        var threshold = samples[percentileIndex];
        _alienShipAccessThresholds[cacheKey] = threshold;
        return threshold;
    }

    private string ResolveInitialAlienShipType(
        AlienRaceDefinition definition,
        string seedShipType,
        int ordinal)
    {
        var seedShip = FindShipClass(seedShipType);
        if (seedShip is not null &&
            IsAlienShipEligible(seedShip, definition.ShipSelection, definition.SingularName) &&
            CalculateAlienShipAccessDay(
                seedShip.AlienRoleMask,
                definition.ShipSelection.EffectiveEligibilityDays) <= 1)
        {
            return seedShipType;
        }

        return SelectAlienReinforcementShipType(
            definition,
            CalculateAlienSpawnExperience(definition.SingularName, 0, ordinal),
            ordinal,
            definition.ShipSelection.FallbackShipType);
    }

    private static bool IsAlienShipEligible(
        ShipClassDefinition ship,
        AlienShipSelectionDefinition selection,
        string raceName)
    {
        return ship.IsAvailable &&
            ship.IsFunctional &&
            (selection.GeneralShips && ship.DeploymentMode == 0 && !ship.IsEscapePod ||
             selection.AlienShips &&
             ship.DeploymentMode == 1 &&
             AlienShipRaceMatches(ship.AlienRace, raceName) ||
             selection.SpecificShips &&
             selection.EffectiveSpecificShipCategoryNumbers.Contains(ship.CategoryNumber));
    }

    private static bool AlienShipRaceMatches(string shipRaceName, string raceName)
    {
        if (shipRaceName.Equals(raceName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return raceName.Equals("Ascian Wanderer", StringComparison.OrdinalIgnoreCase) &&
            shipRaceName.Equals("Ascian Wanderers", StringComparison.OrdinalIgnoreCase);
    }

    private static int CalculateAlienShipAccessDay(
        int roleMask,
        AlienShipEligibilityDays eligibilityDays)
    {
        var days = eligibilityDays.InRecordOrder;
        // NONPSERV starts every candidate at day one, then replaces that value
        // with the greatest nonzero configured day among its matching role bits.
        var accessDay = 1;
        for (var role = 0; role < 4; role++)
        {
            for (var tier = 2; tier <= 4; tier++)
            {
                var bit = role * 4 + tier - 1;
                if ((roleMask & (1 << bit)) == 0)
                {
                    continue;
                }

                var configuredDay = days[role * 3 + tier - 2];
                if (configuredDay > 0)
                {
                    accessDay = Math.Max(accessDay, configuredDay);
                }
            }
        }

        return accessDay;
    }

    private static int CalculateAlienSpawnAge(
        string raceName,
        int gameAgeDays,
        int ordinal,
        AlienBehaviorProfile profile)
    {
        if (!profile.Anomalous || profile.AnomalyChanceDenominator <= 0)
        {
            return gameAgeDays;
        }

        var anomalyRoll = AlienSpawnRoll(
            raceName,
            "anomalous",
            ordinal,
            profile.AnomalyChanceDenominator - 1L);
        if (anomalyRoll != 0)
        {
            return gameAgeDays;
        }

        var advancedDays = 100 + AlienSpawnRoll(raceName, "anomalous-days", ordinal, 100);
        return checked(gameAgeDays + (int)advancedDays);
    }

    private Guid CreateAlienReinforcementId(string raceName, int ordinal)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(
            Key + "\n" + raceName + "\n" + ordinal.ToString(CultureInfo.InvariantCulture)));
        var bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0f) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3f) | 0x80);
        return new Guid(bytes);
    }

    private int ResolveAlienRaceOrdinal(PlayerState alien)
    {
        var profile = ResolveAlienBehaviorProfile(alien.AlienRaceName);
        var raceActorCount = _players.Values.Count(candidate =>
            candidate.IsAlien &&
            candidate.AlienRaceName.Equals(
                alien.AlienRaceName,
                StringComparison.OrdinalIgnoreCase));
        var searchLimit = Math.Max(profile.MaximumPopulation, raceActorCount) + 1_000;
        for (var oneBasedOrdinal = 1; oneBasedOrdinal <= searchLimit; oneBasedOrdinal++)
        {
            if (CreateAlienReinforcementId(alien.AlienRaceName, oneBasedOrdinal) == alien.Id)
            {
                return oneBasedOrdinal - 1;
            }
        }

        return _players.Values
            .Where(candidate =>
                candidate.IsAlien &&
                candidate.AlienRaceName.Equals(
                    alien.AlienRaceName,
                    StringComparison.OrdinalIgnoreCase))
            .OrderBy(candidate => candidate.Id)
            .TakeWhile(candidate => candidate.Id != alien.Id)
            .Count();
    }

    private string GenerateAlienName(AlienRaceDefinition definition, int ordinal)
    {
        if (GenerationSettings?.AlienRaces is not { Count: > 0 } ||
            definition.NameGenerator is null)
        {
            return OpenTwNameCatalog.GetAlienName(
                GenerationSettings?.Seed ?? 1,
                GetAlienIdentityRotationOrdinal(definition, ordinal));
        }

        return GenerateOpenTwName(
            definition.NameGenerator,
            StableAlienSeed(definition.SingularName + " name", ordinal));
    }

    private string GenerateAlienShipName(AlienRaceDefinition definition, int ordinal)
    {
        if (GenerationSettings?.AlienRaces is not { Count: > 0 } ||
            definition.ShipNameGenerator is null)
        {
            return OpenTwNameCatalog.GetAlienShipName(
                GenerationSettings?.Seed ?? 1,
                GetAlienIdentityRotationOrdinal(definition, ordinal));
        }

        return GenerateOpenTwName(
            definition.ShipNameGenerator,
            StableAlienSeed(definition.SingularName + " ship name", ordinal));
    }

    private long GetAlienIdentityRotationOrdinal(AlienRaceDefinition definition, int ordinal)
    {
        long rotationOrdinal = ordinal - 1L;
        foreach (var race in _alienRaceDefinitions)
        {
            if (race.RaceId.Equals(definition.RaceId, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            rotationOrdinal += race.Behavior.MaximumPopulation;
        }

        return Math.Max(0, rotationOrdinal);
    }

    private static string GenerateOpenTwName(AlienNameGeneratorDefinition generator, long seed)
    {
        var state = unchecked((uint)seed);
        return GenerateOpenTwName(generator, ref state);
    }

    private static IReadOnlyList<string> GenerateOpenTwNameBatch(
        AlienNameGeneratorDefinition generator,
        long seed,
        int count = 20)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        generator.Validate(nameof(generator));
        var state = unchecked((uint)seed);
        var names = new string[count];
        for (var index = 0; index < names.Length; index++)
        {
            names[index] = GenerateOpenTwName(generator, ref state);
        }

        return names;
    }

    private static long ComputeNonpNameSeed(DateTimeOffset utcNow)
    {
        var value = utcNow.UtcDateTime;
        return (((value.Hour * 60L) + value.Minute) * 60L + value.Second) * 1_000L +
            value.Millisecond;
    }

    private static string GenerateOpenTwName(
        AlienNameGeneratorDefinition generator,
        ref uint state)
    {
        generator.Validate(nameof(generator));
        var title = generator.Title;
        var result = title.Length == 0
            ? string.Empty
            : title + (generator.TitleSpace ? " " : string.Empty);

        if (!generator.BuildName)
        {
            result += PickNameValue(generator.FirstValues, ref state);
            if (generator.Names == 3)
            {
                result += " " + PickNameValue(generator.MiddleValues, ref state);
            }

            if (generator.Names > 1)
            {
                result += " " + PickNameValue(generator.LastValues, ref state);
            }

            return result.Trim();
        }

        var usedStarts = new HashSet<int>();
        var usedMiddles = new HashSet<int>();
        var usedEnds = new HashSet<int>();
        var middleSelections = 0;
        var endSelections = 0;
        var parts = new string[generator.Names];
        for (var part = 0; part < parts.Length; part++)
        {
            var oneBasedPart = part + 1;
            var value = PickNameFragment(
                generator.StartValues,
                usedStarts,
                oneBasedPart,
                generator,
                ref state);
            if (NextNameRoll(ref state, 100) < generator.MiddlePercent)
            {
                middleSelections++;
                value += PickNameFragment(
                    generator.MiddleValues,
                    usedMiddles,
                    middleSelections,
                    generator,
                    ref state);
            }

            if (NextNameRoll(ref state, 100) < generator.EndPercent)
            {
                endSelections++;
                value += PickNameFragment(
                    generator.EndValues,
                    usedEnds,
                    endSelections,
                    generator,
                    ref state);
            }

            parts[part] = value;
        }

        return (result + string.Join(' ', parts)).Trim();
    }

    private static string PickNameValue(IReadOnlyList<string> values, ref uint state) =>
        values[NextNameRoll(ref state, values.Count)];

    private static string PickNameFragment(
        IReadOnlyList<string> values,
        HashSet<int> used,
        int oneBasedSelectionOrdinal,
        AlienNameGeneratorDefinition generator,
        ref uint state)
    {
        while (true)
        {
            var index = NextNameRoll(ref state, values.Count);
            if (!used.Contains(index))
            {
                used.Add(index);
                return values[index];
            }

            var repeatAccepted = generator.Repeats &&
                NextNameRoll(ref state, 100) < generator.RepeatPercent;
            if (repeatAccepted || oneBasedSelectionOrdinal > values.Count)
            {
                return values[index];
            }
        }
    }

    private static int NextNameRoll(ref uint state, int modulus)
    {
        state = unchecked(state * 0x08088405U + 1U);
        return (int)(((ulong)(uint)modulus * state) >> 32);
    }

    private long CalculateAlienSpawnFighters(
        string raceName,
        int gameAgeDays,
        long generatedExperience,
        int ordinal)
    {
        var definition = ResolveAlienRaceDefinition(raceName);
        return EvaluateAlienFormula(
            raceName,
            "fighters",
            definition.FighterFormula,
            gameAgeDays,
            generatedExperience,
            definition.MaximumRankDay,
            ordinal);
    }

    private long CalculateAlienSpawnShields(
        string raceName,
        int gameAgeDays,
        long generatedExperience,
        int ordinal)
    {
        var definition = ResolveAlienRaceDefinition(raceName);
        return EvaluateAlienFormula(
            raceName,
            "shields",
            definition.ShieldFormula,
            gameAgeDays,
            generatedExperience,
            definition.MaximumRankDay,
            ordinal);
    }

    private int CalculateAlienSpawnHolds(
        string raceName,
        int gameAgeDays,
        long generatedExperience,
        int ordinal)
    {
        var definition = ResolveAlienRaceDefinition(raceName);
        return checked((int)Math.Clamp(
            EvaluateAlienFormula(
                raceName,
                "holds",
                definition.HoldFormula,
                gameAgeDays,
                generatedExperience,
                definition.MaximumRankDay,
                ordinal),
            0,
            int.MaxValue));
    }

    private long CalculateAlienSpawnExperience(string raceName, int gameAgeDays, int ordinal)
    {
        var definition = ResolveAlienRaceDefinition(raceName);
        return EvaluateAlienFormula(
            raceName,
            "experience",
            definition.ExperienceFormula,
            gameAgeDays,
            0,
            definition.MaximumRankDay,
            ordinal);
    }

    private int CalculateAlienSpawnCorbomite(
        string raceName,
        int gameAgeDays,
        long alienExperience,
        int ordinal)
    {
        var definition = ResolveAlienRaceDefinition(raceName);
        return checked((int)Math.Clamp(
            EvaluateAlienFormula(
                raceName,
                "corbomite",
                definition.CorbomiteFormula,
                gameAgeDays,
                alienExperience,
                definition.MaximumRankDay,
                ordinal),
            0,
            int.MaxValue));
    }

    private long CalculateAlienSpawnAlignment(
        string raceName,
        int gameAgeDays,
        long generatedExperience,
        int ordinal)
    {
        var definition = ResolveAlienRaceDefinition(raceName);
        return EvaluateAlienFormula(
            raceName,
            "alignment",
            definition.AlignmentFormula,
            gameAgeDays,
            generatedExperience,
            definition.MaximumRankDay,
            ordinal);
    }

    private long CalculateAlienSpawnCredits(
        string raceName,
        int gameAgeDays,
        long generatedExperience,
        int ordinal)
    {
        var definition = ResolveAlienRaceDefinition(raceName);
        return EvaluateAlienFormula(
            raceName,
            "credits",
            definition.CreditFormula,
            gameAgeDays,
            generatedExperience,
            definition.MaximumRankDay,
            ordinal);
    }

    private static long EvaluateAlienFormula(
        string raceName,
        string component,
        AlienFormulaDefinition formula,
        long gameAgeDays,
        long generatedExperience,
        int maximumRankDay,
        int ordinal)
    {
        static long SignedRoll(string race, string part, int item, int multiplier, long scale)
        {
            var magnitude = Math.Abs((long)multiplier);
            var exclusiveMaximum = checked(magnitude * Math.Max(0, scale));
            var roll = AlienFormulaRoll(race, part, item, exclusiveMaximum);
            return multiplier < 0 ? -roll : roll;
        }

        return formula.Mode switch
        {
            AlienFormulaMode.Experience => AlienFormulaRoll(
                raceName,
                component,
                ordinal,
                checked(
                    (AlienFormulaRoll(
                        raceName,
                        component + "-inner",
                        ordinal,
                        Math.Abs((long)formula.Multiplier)) + formula.SecondAdd) *
                    Math.Max(0, gameAgeDays + formula.FirstAdd))),
            AlienFormulaMode.AgeScaled => checked(
                formula.SecondAdd +
                SignedRoll(
                    raceName,
                    component,
                    ordinal,
                    formula.Multiplier,
                    gameAgeDays + formula.FirstAdd)),
            AlienFormulaMode.Holds => checked(
                (long)formula.Multiplier *
                (AlienFormulaRoll(raceName, component, ordinal, Math.Max(0, gameAgeDays)) +
                 formula.FirstAdd) +
                formula.SecondAdd),
            AlienFormulaMode.Corbomite => AlienFormulaRoll(
                raceName,
                component,
                ordinal,
                Math.Max(
                    0,
                    (generatedExperience + formula.FirstAdd) / formula.Multiplier +
                    formula.SecondAdd)),
            AlienFormulaMode.Credits => checked(
                (AlienFormulaRoll(
                    raceName,
                    component + "-age",
                    ordinal,
                    Math.Max(0, gameAgeDays)) +
                 formula.Multiplier) *
                (AlienFormulaRoll(
                    raceName,
                    component + "-multiplier",
                    ordinal,
                    Math.Max(0, formula.FirstAdd)) + formula.SecondAdd)),
            AlienFormulaMode.FixedRange => checked(
                formula.FirstAdd +
                SignedRoll(raceName, component, ordinal, formula.Multiplier, 1)),
            AlienFormulaMode.Exponent => EvaluateAlienExponentFormula(
                raceName,
                component,
                formula,
                gameAgeDays,
                maximumRankDay,
                ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(formula), formula.Mode, null)
        };
    }

    private static long EvaluateAlienExponentFormula(
        string raceName,
        string component,
        AlienFormulaDefinition formula,
        long gameAgeDays,
        int maximumRankDay,
        int ordinal)
    {
        if (maximumRankDay <= 0 || gameAgeDays <= 0)
        {
            return 0;
        }

        var randomRankDay = AlienFormulaRoll(
            raceName,
            component + "-rank-day",
            ordinal,
            maximumRankDay);
        var value = (double)formula.Multiplier / maximumRankDay * gameAgeDays *
            Math.Exp((randomRankDay - maximumRankDay) / (double)formula.FirstAdd);
        return checked((long)Math.Truncate(value));
    }

    private static long AlienFormulaRoll(
        string raceName,
        string component,
        int ordinal,
        long exclusiveMaximum)
    {
        // TEDIT writes these equations with r(N), which is Delphi Random(N):
        // zero through N - 1. Other alien selections intentionally use the
        // inclusive AlienSpawnRoll helper.
        if (exclusiveMaximum <= 1)
        {
            return 0;
        }

        return StableAlienSeed(raceName + " " + component, ordinal) % exclusiveMaximum;
    }

    private static long AlienSpawnRoll(
        string raceName,
        string component,
        int ordinal,
        long inclusiveMaximum)
    {
        if (inclusiveMaximum <= 0)
        {
            return 0;
        }

        var modulus = inclusiveMaximum == long.MaxValue
            ? long.MaxValue
            : inclusiveMaximum + 1;
        return StableAlienSeed(raceName + " " + component, ordinal) % modulus;
    }

    private static long StableAlienSeed(string text, int ordinal)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(
            text + "\n" + ordinal.ToString(CultureInfo.InvariantCulture)));
        return BitConverter.ToInt64(hash, 0) & long.MaxValue;
    }

    private AlienAiMode SelectAlienAiMode(PlayerState alien, Sector sector)
    {
        var profile = ResolveAlienBehaviorProfile(alien.AlienRaceName);
        if (TryAssignAlienHomeworldAssault(alien, profile, out var homeworldSectorId))
        {
            alien.AlienTargetSectorId = homeworldSectorId;
            return homeworldSectorId == alien.CurrentSectorId
                ? AlienAiMode.Attack
                : AlienAiMode.ReturnHome;
        }

        if (TryAssignAlienFortificationTarget(alien, profile, out var fortificationTarget))
        {
            alien.AlienTargetSectorId = fortificationTarget;
            return AlienAiMode.ReturnHome;
        }

        var needsFighterResupply = alien.Fighters < profile.RetreatFighterThreshold;
        var hardwareMaintenanceSectorId = AlienNeedsHardwareMaintenance(alien)
            ? FindAlienHardwareMaintenanceSector(alien)
            : null;
        var canPurchaseClassZeroUpgrade = !HasActiveAlienPortPair(alien) &&
            AlienCanPurchaseClassZeroUpgrade(alien, profile);
        var classZeroUpgradeSectorId = canPurchaseClassZeroUpgrade &&
            IsAlienMaintenancePort(alien.CurrentSectorId)
                ? alien.CurrentSectorId
                : canPurchaseClassZeroUpgrade && needsFighterResupply
                    ? FindAlienClassZeroMaintenanceSector(alien)
                    : null;
        var resupplySectorId = hardwareMaintenanceSectorId ??
            classZeroUpgradeSectorId ??
            (needsFighterResupply ? FindAlienResupplySector(alien) : null);
        if (hardwareMaintenanceSectorId == alien.CurrentSectorId)
        {
            return AlienAiMode.Resupply;
        }

        if (hardwareMaintenanceSectorId is { } hardwareSectorId)
        {
            alien.AlienTargetSectorId = hardwareSectorId;
            return AlienAiMode.ReturnHome;
        }

        if (resupplySectorId == alien.CurrentSectorId &&
            (alien.Fighters < profile.RetreatFighterThreshold ||
             classZeroUpgradeSectorId == alien.CurrentSectorId))
        {
            return AlienAiMode.Resupply;
        }

        if (resupplySectorId is { } maintenanceSectorId &&
            maintenanceSectorId != alien.CurrentSectorId &&
            needsFighterResupply)
        {
            alien.AlienTargetSectorId = maintenanceSectorId;
            return AlienAiMode.ReturnHome;
        }

        var autonomousTargets = _players.Values
            .Where(player =>
                player.Id != alien.Id &&
                player.IsOnline &&
                !player.IsEliminated &&
                player.CurrentSectorId == alien.CurrentSectorId &&
                CanAlienAutonomouslyAttackTarget(alien, player, sector.Id) &&
                ShouldAlienInitiateAttackAgainstTarget(alien, player, profile))
            .ToArray();
        var humanTargets = autonomousTargets.Where(player => !player.IsAlien).ToArray();
        var alienTargets = autonomousTargets.Where(player => player.IsAlien).ToArray();
        if (profile.FederationShy &&
            sector.Region.Contains("Federation", StringComparison.OrdinalIgnoreCase) &&
            autonomousTargets.Length == 0)
        {
            return AlienAiMode.Move;
        }
        if (autonomousTargets.Length > 0 && ShouldAlienRetreat(alien, profile))
        {
            alien.AlienTargetSectorId = alien.PreviousSectorId;
            return AlienAiMode.Move;
        }

        if (alienTargets.Length > 0 ||
            profile.Aggressive && humanTargets.Length > 0)
        {
            return AlienAiMode.Attack;
        }

        if (profile.Aggressive &&
            alien.CanLandOnPlanets &&
            HasAlienPlanetaryAssaultTarget(alien, sector))
        {
            return AlienAiMode.Attack;
        }

        return profile.Trades && IsAlienCommodityPort(sector.Port)
            ? AlienAiMode.Trade
            : AlienAiMode.Seek;
    }

    private bool TryAssignAlienFortificationTarget(
        PlayerState alien,
        AlienBehaviorProfile profile,
        out long targetSectorId)
    {
        targetSectorId = 0;
        if (profile.FortifiesHomeworld &&
            alien.Fighters > alien.MaxFighters / 2 &&
            FindAlienHomeworldSector(alien.AlienRaceName) is { } homeworldSectorId &&
            _sectors.TryGetValue(homeworldSectorId, out var homeworldSector) &&
            FindAlienHomeworldInventory(alien, homeworldSector) is { } homeworld &&
            homeworld.Fighters < homeworld.MaximumFighters)
        {
            targetSectorId = homeworldSectorId;
            return targetSectorId != alien.CurrentSectorId;
        }

        if (!profile.FortifiesHomeSpace)
        {
            return false;
        }

        if (FindAlienHomeworldSector(alien.AlienRaceName) is { } sourceSectorId &&
            _sectors.TryGetValue(sourceSectorId, out var sourceSector) &&
            FindAlienHomeworldInventory(alien, sourceSector) is { } sourceHomeworld &&
            HasDistributableHomeworldAssets(sourceHomeworld))
        {
            targetSectorId = sourceSectorId;
            return targetSectorId != alien.CurrentSectorId;
        }

        if (alien.Fighters <= alien.MaxFighters / 2)
        {
            return false;
        }

        foreach (var sectorId in alien.AlienHomeSpaceSectorIds)
        {
            if (!_sectors.TryGetValue(sectorId, out var candidate) ||
                IsSectorFortifiedByAlienRace(candidate, alien.AlienRaceName))
            {
                continue;
            }

            if (candidate.Fighters == 0)
            {
                targetSectorId = sectorId;
                return targetSectorId != alien.CurrentSectorId;
            }
        }

        return false;
    }

    private bool TryFortifyAlienTerritory(
        PlayerState alien,
        Sector sector,
        AlienBehaviorProfile profile)
    {
        if (IsFederationArmamentSector(sector.Id))
        {
            return false;
        }

        if (profile.FortifiesHomeSpace &&
            FindAlienHomeworldSector(alien.AlienRaceName) == sector.Id &&
            FindAlienHomeworldInventory(alien, sector) is { } sourceHomeworld &&
            TryDistributeAlienHomeworldAssets(alien, sector, sourceHomeworld))
        {
            return true;
        }

        var reserve = alien.MaxFighters / 2;
        var available = Math.Max(0, alien.Fighters - reserve);
        if (available == 0)
        {
            return false;
        }

        if (profile.FortifiesHomeworld &&
            FindAlienHomeworldSector(alien.AlienRaceName) == sector.Id &&
            FindAlienHomeworldInventory(alien, sector) is { } homeworld)
        {
            var capacity = Math.Max(0, homeworld.MaximumFighters - homeworld.Fighters);
            var deployed = Math.Min(capacity, Math.Max(1, available / 10));
            if (deployed > 0)
            {
                alien.AlienAiMode = AlienAiMode.FortifyHomeworld;
                alien.Fighters -= deployed;
                homeworld.Fighters += deployed;
                alien.AlienTargetSectorId = null;
                SyncCurrentShip(alien);
                TryReturnAlienHomeworldToConfiguredSector(alien, sector, homeworld);
                return true;
            }
        }

        if (!profile.FortifiesHomeSpace ||
            !alien.AlienHomeSpaceSectorIds.Contains(sector.Id) ||
            sector.Fighters > 0)
        {
            return false;
        }

        var sectorDeployment = Math.Max(1, available / 10);
        alien.AlienAiMode = AlienAiMode.FortifyHomeSpace;
        alien.Fighters -= sectorDeployment;
        SetAlienSectorFighterOwnership(sector, alien, sectorDeployment);
        alien.AlienTargetSectorId = null;
        SyncCurrentShip(alien);
        QueueAlienResourceActivityNotification(alien, sector, " deploys some fighters.");
        return true;
    }

    private bool TryDistributeAlienHomeworldAssets(
        PlayerState alien,
        Sector homeSector,
        PlanetInventory homeworld)
    {
        var fighterSurplus = CalculateHomeworldFortificationSurplus(homeworld);
        var minePurchase = CalculateHomeworldFortificationMinePurchase(homeworld);
        if (fighterSurplus <= 0 && minePurchase <= 0)
        {
            return false;
        }

        var (deployedFighters, deployedMines) = DistributeAlienHomeworldAssets(
            alien,
            homeSector,
            fighterSurplus,
            minePurchase);
        if (deployedFighters == 0 && deployedMines == 0)
        {
            return false;
        }

        homeworld.Fighters -= deployedFighters;
        homeworld.TreasuryCredits -= checked(deployedMines * _refitPrices.ArmidMineUnitPrice);
        alien.AlienAiMode = AlienAiMode.FortifyHomeSpace;
        alien.AlienTargetSectorId = null;
        return true;
    }

    private (long Fighters, long Mines) DistributeAlienHomeworldAssets(
        PlayerState alien,
        Sector homeSector,
        long fighterQuantity,
        long mineQuantity)
    {
        var homeTargets = FortificationTargets(alien, [homeSector.Id]);
        var directIds = homeSector.Warps
            .Where(alien.AlienHomeSpaceSectorIds.Contains)
            .ToHashSet();
        var directTargets = FortificationTargets(alien, directIds);
        var outerTargets = FortificationTargets(
            alien,
            alien.AlienHomeSpaceSectorIds.Where(sectorId =>
                sectorId != homeSector.Id && !directIds.Contains(sectorId)));

        var deployedFighters = 0L;
        deployedFighters += DistributeFortificationGroup(
            alien,
            homeTargets,
            fighterQuantity * 60 / 100);
        deployedFighters += DistributeFortificationGroup(
            alien,
            directTargets,
            fighterQuantity * 30 / 100);
        deployedFighters += DistributeFortificationGroup(
            alien,
            outerTargets,
            fighterQuantity - fighterQuantity * 90 / 100);

        var deployedMines = 0L;
        deployedMines += DistributeFortificationMineGroup(
            alien,
            homeTargets,
            mineQuantity * 60 / 100);
        deployedMines += DistributeFortificationMineGroup(
            alien,
            directTargets,
            mineQuantity * 30 / 100);
        deployedMines += DistributeFortificationMineGroup(
            alien,
            outerTargets,
            mineQuantity - mineQuantity * 90 / 100);
        return (deployedFighters, deployedMines);
    }

    private IReadOnlyList<Sector> FortificationTargets(
        PlayerState alien,
        IEnumerable<long> sectorIds) =>
        sectorIds
            .Distinct()
            .Select(sectorId => _sectors.TryGetValue(sectorId, out var candidate) ? candidate : null)
            .Where(candidate => candidate is not null &&
                !IsFederationArmamentSector(candidate.Id) &&
                (candidate.Fighters == 0 || IsSectorFortifiedByAlienRace(candidate, alien.AlienRaceName)))
            .Cast<Sector>()
            .OrderBy(candidate => candidate.Id)
            .ToArray();

    private long DistributeFortificationGroup(
        PlayerState alien,
        IReadOnlyList<Sector> targets,
        long quantity)
    {
        if (targets.Count == 0 || quantity <= 0)
        {
            return 0;
        }

        var perTarget = quantity / targets.Count;
        var remainder = quantity % targets.Count;
        for (var index = 0; index < targets.Count; index++)
        {
            var deployed = perTarget + (index < remainder ? 1 : 0);
            if (deployed <= 0)
            {
                continue;
            }

            var target = targets[index];
            if (target.Fighters == 0)
            {
                SetAlienSectorFighterOwnership(target, alien, deployed);
            }
            else
            {
                target.Fighters = checked(target.Fighters + deployed);
            }

            QueueAlienResourceActivityNotification(alien, target, " deploys some fighters.");
        }

        return quantity;
    }

    private long DistributeFortificationMineGroup(
        PlayerState alien,
        IReadOnlyList<Sector> targets,
        long quantity)
    {
        if (targets.Count == 0 || quantity <= 0)
        {
            return 0;
        }

        var perTarget = quantity / targets.Count;
        var remainder = quantity % targets.Count;
        var carry = 0L;
        var deployedTotal = 0L;
        for (var index = 0; index < targets.Count; index++)
        {
            var target = targets[index];
            var desired = perTarget + (index < remainder ? 1 : 0) + carry;
            var ownedByAlien = target.ArmidMines == 0 ||
                target.ArmidMineOwnerPlayerId == alien.Id;
            var capacity = ownedByAlien
                ? Math.Max(0, byte.MaxValue - target.ArmidMines)
                : 0;
            var deployed = Math.Min(desired, capacity);
            carry = desired - deployed;
            if (deployed <= 0)
            {
                continue;
            }

            target.ArmidMines += deployed;
            target.ArmidMineOwner = "belong to " + alien.AlienRaceName + " " + alien.Name;
            target.ArmidMineOwnerPlayerId = alien.Id;
            target.ArmidMineOwnerCorporationNumber = null;
            target.ArmidMineOwnerName = alien.AlienRaceName + " " + alien.Name;
            deployedTotal += deployed;
            QueueAlienResourceActivityNotification(alien, target, " deploys some space mines.");
        }

        return deployedTotal;
    }

    private static long CalculateHomeworldFortificationSurplus(PlanetInventory homeworld)
    {
        if (homeworld.Fighters <= 0)
        {
            return 0;
        }

        var reserve = homeworld.CitadelLevel < 2
            ? 0L
            : Math.Min(
                homeworld.Fighters,
                Math.Max(5_000L, homeworld.CitadelLevel * 9_000L - 13_000L));
        return homeworld.Fighters - reserve;
    }

    private bool HasDistributableHomeworldAssets(PlanetInventory homeworld) =>
        CalculateHomeworldFortificationSurplus(homeworld) > 0 ||
        CalculateHomeworldFortificationMinePurchase(homeworld) > 0;

    private long CalculateHomeworldFortificationMinePurchase(PlanetInventory homeworld)
    {
        if (homeworld.CitadelLevel < 2 ||
            homeworld.TreasuryCredits <= 0 ||
            _refitPrices.ArmidMineUnitPrice <= 0)
        {
            return 0;
        }

        return homeworld.TreasuryCredits / checked(_refitPrices.ArmidMineUnitPrice * 10L);
    }

    private PlanetInventory? FindAlienHomeworldInventory(PlayerState alien, Sector sector)
    {
        var definition = ResolveAlienRaceDefinition(alien.AlienRaceName);
        if (definition.Homeworld is null)
        {
            return null;
        }

        return GetPlanetInventories(sector)
            .Where(inventory => IsAlienRaceHomeworld(inventory, definition))
            .FirstOrDefault(inventory => IsPlanetOwnedByAlienRace(inventory, alien.AlienRaceName));
    }

    private bool TryReturnAlienHomeworldToConfiguredSector(
        PlayerState alien,
        Sector currentSector,
        PlanetInventory homeworld)
    {
        if (alien.AlienHomeSectorId is not { } homeSectorId ||
            homeSectorId == currentSector.Id ||
            !_sectors.TryGetValue(homeSectorId, out var homeSector) ||
            homeworld.CitadelLevel < 5)
        {
            return false;
        }

        var path = FindShortestPath(currentSector.Id, homeSectorId);
        if (path.Count < 2)
        {
            return false;
        }

        const int fuelOrePerHop = 400;
        var fuelCost = checked((path.Count - 1) * fuelOrePerHop);
        if (homeworld.FuelOre < fuelCost)
        {
            return false;
        }

        var planetIndex = Enumerable.Range(0, currentSector.Planets.Count)
            .FirstOrDefault(index => ReferenceEquals(
                currentSector.GetPlanetInventoryAt(index),
                homeworld),
                -1);
        if (planetIndex < 0)
        {
            return false;
        }

        var (planetName, inventory) = currentSector.RemovePlanetAt(planetIndex);
        inventory.FuelOre -= fuelCost;
        homeSector.AddPlanet(planetName, inventory);

        MovePlanetOccupants(currentSector.Id, homeSectorId, inventory.RegistryNumber, planetName);

        return true;
    }

    private bool IsSectorFortifiedByAlienRace(Sector sector, string raceName)
    {
        if (sector.Fighters <= 0 || sector.FighterOwnerAlienId is not { } ownerId)
        {
            return false;
        }

        return _players.TryGetValue(ownerId, out var owner) &&
            owner.IsAlien &&
            owner.AlienRaceName.Equals(raceName, StringComparison.OrdinalIgnoreCase);
    }

    private bool TryAssignAlienHomeworldAssault(
        PlayerState alien,
        AlienBehaviorProfile profile,
        out long homeworldSectorId)
    {
        homeworldSectorId = 0;
        if (!profile.RecapturesHomeworld ||
            FindAlienHomeworldSector(alien.AlienRaceName) is not { } locatedSectorId ||
            !_sectors.TryGetValue(locatedSectorId, out var sector))
        {
            return false;
        }

        var definition = ResolveAlienRaceDefinition(alien.AlienRaceName);
        var captured = GetPlanetInventories(sector)
            .Where(inventory => IsAlienRaceHomeworld(inventory, definition))
            .Any(inventory =>
                !string.IsNullOrWhiteSpace(inventory.OwnerName) &&
                !IsPlanetOwnedByAlienRace(inventory, alien.AlienRaceName));
        if (!captured)
        {
            return false;
        }

        var activeRace = _players.Values
            .Where(candidate =>
                candidate.IsAlien &&
                candidate.IsOnline &&
                !candidate.IsEliminated &&
                candidate.AlienRaceName.Equals(
                    alien.AlienRaceName,
                    StringComparison.OrdinalIgnoreCase))
            .OrderBy(candidate => candidate.Id)
            .ToArray();
        var assaultCount = Math.Max(
            1,
            (int)Math.Ceiling(activeRace.Length * Math.Clamp(profile.AssaultSize, 0, 100) / 100d));
        if (!activeRace.Take(assaultCount).Any(candidate => candidate.Id == alien.Id))
        {
            return false;
        }

        homeworldSectorId = locatedSectorId;
        return true;
    }

    private static bool ShouldAlienRetreat(
        PlayerState alien,
        AlienBehaviorProfile profile)
    {
        return profile.Shy && alien.PreviousSectorId is not null;
    }

    private long? SelectAlienDestination(PlayerState alien, IReadOnlyList<long> destinations)
    {
        var profile = ResolveAlienBehaviorProfile(alien.AlienRaceName);
        var rememberedFirstPortId = GetRememberedFirstPortWhileSeekingPair(alien, profile);
        if (rememberedFirstPortId is { } firstPortId &&
            alien.AlienTargetSectorId == firstPortId)
        {
            alien.AlienTargetSectorId = null;
        }

        var restrictWeakToHomeSpace =
            (profile.RestrictWeakToHomeSpace || profile.StaysHome) &&
            alien.Fighters < CalculateAlienHomeSpaceExitThreshold(profile);

        if (restrictWeakToHomeSpace &&
            !alien.AlienHomeSpaceSectorIds.Contains(alien.CurrentSectorId) &&
            alien.AlienHomeSectorId is { } restrictedHomeSectorId)
        {
            var returnPath = FindShortestPath(alien.CurrentSectorId, restrictedHomeSectorId);
            if (returnPath.Count > 1 && destinations.Contains(returnPath[1]))
            {
                return returnPath[1];
            }
        }

        if (alien.AlienAiMode == AlienAiMode.ReturnHome &&
            (alien.AlienTargetSectorId ?? alien.AlienHomeSectorId) is { } homeSectorId)
        {
            var path = FindShortestPath(alien.CurrentSectorId, homeSectorId);
            if (path.Count > 1 &&
                destinations.Contains(path[1]) &&
                (!restrictWeakToHomeSpace ||
                 alien.AlienHomeSpaceSectorIds.Contains(path[1])))
            {
                return path[1];
            }

            if (restrictWeakToHomeSpace &&
                alien.AlienTargetSectorId == homeSectorId &&
                alien.AlienHomeSectorId != homeSectorId)
            {
                alien.AlienTargetSectorId = null;
                alien.AlienAiMode = AlienAiMode.Move;
            }
        }

        if (alien.AlienTargetSectorId is { } targetSectorId)
        {
            var path = FindShortestPath(alien.CurrentSectorId, targetSectorId);
            if (path.Count > 1 &&
                destinations.Contains(path[1]) &&
                (!restrictWeakToHomeSpace ||
                 alien.AlienHomeSpaceSectorIds.Contains(path[1])))
            {
                return path[1];
            }

            alien.AlienTargetSectorId = null;
        }

        var candidates = destinations;
        if (rememberedFirstPortId is { } rememberedPortId && candidates.Count > 1)
        {
            var forward = candidates
                .Where(destination => destination != rememberedPortId)
                .ToArray();
            if (forward.Length > 0)
            {
                candidates = forward;
            }
        }

        if (profile.FederationShy && alien.AlienAiMode != AlienAiMode.ReturnHome)
        {
            var outsideFederation = candidates
                .Where(destination => !_sectors[destination].Region.Contains(
                    "Federation",
                    StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (outsideFederation.Length > 0)
            {
                candidates = outsideFederation;
            }
        }

        if (restrictWeakToHomeSpace &&
            alien.AlienHomeSpaceSectorIds.Contains(alien.CurrentSectorId) &&
            alien.AlienHomeSpaceSectorIds.Count > 0)
        {
            var insideHomeSpace = candidates
                .Where(alien.AlienHomeSpaceSectorIds.Contains)
                .ToArray();
            if (insideHomeSpace.Length > 0)
            {
                candidates = insideHomeSpace;
            }
            else
            {
                return null;
            }
        }

        if (profile.Shy && candidates.Count > 1)
        {
            var unoccupied = candidates
                .Where(destination => !_players.Values.Any(player =>
                    !player.IsAlien &&
                    player.IsOnline &&
                    !player.IsEliminated &&
                    player.CurrentSectorId == destination))
                .ToArray();
            if (unoccupied.Length > 0)
            {
                candidates = unoccupied;
            }
        }

        var exploreRoll = PositiveModulo(
            StableAlienSeed(alien.AlienRaceName + " exploration " + alien.Id.ToString("N"),
                alien.AlienMoveAttemptCounter),
            100);
        if (exploreRoll < profile.ExplorationProbabilityPercent &&
            alien.PreviousSectorId is { } previousSectorId &&
            candidates.Count > 1)
        {
            var forward = candidates
                .Where(destination => destination != previousSectorId)
                .ToArray();
            if (forward.Length > 0)
            {
                candidates = forward;
            }
        }

        return candidates[PositiveModulo(alien.AlienMoveCounter, candidates.Count)];
    }

    private static bool AlienModeEngagesNonOffensiveFighters(PlayerState alien) =>
        alien.AlienAiMode is
            AlienAiMode.Seek or
            AlienAiMode.ReturnHome or
            AlienAiMode.Resupply or
            AlienAiMode.FortifyHomeworld or
            AlienAiMode.FortifyHomeSpace ||
        alien.AlienTargetSectorId is not null &&
        alien.AlienAiMode is AlienAiMode.Trade or AlienAiMode.Rob;

    private long CalculateAlienHomeSpaceExitThreshold(AlienBehaviorProfile profile)
    {
        var gameAgeDays = Math.Max(
            0,
            (int)Math.Floor((_timeProvider.GetUtcNow() - _createdAtUtc).TotalDays));
        if (gameAgeDays <= profile.StartingPopulationDay)
        {
            return 100;
        }

        if (gameAgeDays >= profile.MaximumPopulationDay ||
            profile.MaximumPopulationDay <= profile.StartingPopulationDay)
        {
            return 1_000;
        }

        var elapsed = gameAgeDays - profile.StartingPopulationDay;
        var duration = profile.MaximumPopulationDay - profile.StartingPopulationDay;
        return 100 + (900L * elapsed / duration);
    }

    private bool TryAlienTransWarp(
        PlayerState alien,
        DateTimeOffset now,
        bool engageNonOffensiveFighters)
    {
        if (alien.AlienAiMode != AlienAiMode.ReturnHome ||
            (alien.AlienTargetSectorId ?? alien.AlienHomeSectorId) is not { } homeSectorId ||
            alien.TransWarpDrive <= 0)
        {
            return false;
        }

        var path = FindShortestPath(alien.CurrentSectorId, homeSectorId);
        if (path.Count <= 2)
        {
            return false;
        }

        var fuelCost = CalculateTransWarpFuelCost(path);
        if (alien.FuelOre < fuelCost)
        {
            return false;
        }

        if (TryHoldAlienDeparture(alien))
        {
            ScheduleNextAlienAction(alien, now);
            return true;
        }

        var departureObservers = GetOnlineHumanObservers(alien.CurrentSectorId);
        foreach (var observer in departureObservers)
        {
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                alien.Name + " is about to TransWarp out of the sector"));
        }

        alien.FuelOre -= fuelCost;
        alien.AlienMoveCounter = unchecked(alien.AlienMoveCounter + 1);
        MovePlayerToSector(alien, homeSectorId);
        alien.AlienExploredSectorIds.Add(homeSectorId);
        alien.AlienTargetSectorId = null;
        alien.AlienAiMode = AlienAiMode.Move;
        ScheduleNextAlienAction(alien, now);
        SyncCurrentShip(alien);

        foreach (var observer in departureObservers)
        {
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                alien.Name + " TransWarped out of the sector"));
        }

        foreach (var observer in GetOnlineHumanObservers(homeSectorId))
        {
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                alien.Name + " is about to TransWarp in to the sector"));
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                alien.Name + " TransWarped in to the sector"));
        }

        var destination = _sectors[homeSectorId];
        var destroyedByHazards = ResolveAlienSectorEntryHazards(alien, destination, now);
        if (!destroyedByHazards)
        {
            ResolveAlienFighterOperations(
                alien,
                destination,
                now,
                engageNonOffensiveFighters);
            ResolveOrScheduleAlienAutonomousAttack(alien, destination, now, defer: true);
        }

        return true;
    }

    private long? FindAlienResupplySector(PlayerState alien)
    {
        var homeworldSectorId = FindAlienHomeworldSector(alien.AlienRaceName);
        if (homeworldSectorId is { } locatedHomeworldSectorId)
        {
            return locatedHomeworldSectorId;
        }

        if (alien.AlienHomeSectorId is { } homeSectorId && _sectors.ContainsKey(homeSectorId))
        {
            return homeSectorId;
        }

        return FindAlienClassZeroMaintenanceSector(alien);
    }

    private bool IsAlienMaintenancePort(long sectorId) =>
        sectorId != 1 && _classZeroSectorIds.Contains(sectorId) &&
        _sectors[sectorId].Port is { Class: 0, IsUnderConstruction: false };

    private long? FindAlienClassZeroMaintenanceSector(PlayerState alien)
    {
        if (IsAlienMaintenancePort(alien.CurrentSectorId))
        {
            return alien.CurrentSectorId;
        }

        if (alien.AlienTargetSectorId is { } target && IsAlienMaintenancePort(target) &&
            FindShortestPath(alien.CurrentSectorId, target).Count > 1)
        {
            return target;
        }

        var candidates = _classZeroSectorIds.Where(IsAlienMaintenancePort).ToArray();
        var first = candidates.Length > 1 ? _randomNext(0, candidates.Length) : 0;
        for (var i = 0; i < candidates.Length; i++)
        {
            var sectorId = candidates[(first + i) % candidates.Length];
            if (FindShortestPath(alien.CurrentSectorId, sectorId).Count > 1)
            {
                return sectorId;
            }
        }

        return null;
    }

    private long? FindAlienHardwareMaintenanceSector(PlayerState alien)
    {
        return FindNearestReachableSector(
            alien.CurrentSectorId,
            _stardockSectorIds.Where(IsStardockSector));
    }

    private long? FindNearestReachableSector(long originSectorId, IEnumerable<long> targetSectorIds)
    {
        var targets = targetSectorIds.ToHashSet();
        if (targets.Count == 0 || !_sectors.ContainsKey(originSectorId))
        {
            return null;
        }
        if (targets.Contains(originSectorId))
        {
            return originSectorId;
        }

        var visited = new HashSet<long> { originSectorId };
        var pending = new Queue<(long SectorId, int Distance)>();
        pending.Enqueue((originSectorId, 0));
        long? nearest = null;
        var nearestDistance = int.MaxValue;
        while (pending.TryDequeue(out var candidate))
        {
            if (candidate.Distance >= nearestDistance)
            {
                continue;
            }

            foreach (var destination in _sectors[candidate.SectorId].Warps)
            {
                if (!visited.Add(destination))
                {
                    continue;
                }

                var distance = candidate.Distance + 1;
                if (targets.Contains(destination))
                {
                    if (distance < nearestDistance ||
                        distance == nearestDistance && destination < nearest)
                    {
                        nearest = destination;
                        nearestDistance = distance;
                    }
                    continue;
                }

                if (distance < nearestDistance)
                {
                    pending.Enqueue((destination, distance));
                }
            }
        }

        return nearest;
    }

    private bool AlienNeedsHardwareMaintenance(PlayerState alien)
    {
        var shipClass = FindShipClass(alien.ShipType);
        if (shipClass is null)
        {
            return false;
        }

        return shipClass.HasTransWarp && alien.TransWarpDrive <= 0 ||
            shipClass.HasPlanetScanner && !alien.PlanetScanner ||
            shipClass.LongRangeScanner.Equals("Holo", StringComparison.OrdinalIgnoreCase) &&
            !alien.LongRangeScanner.Equals("Holo", StringComparison.OrdinalIgnoreCase);
    }

    private void ScanAlienSurroundings(PlayerState alien, Sector currentSector)
    {
        alien.AlienExploredSectorIds ??= [];
        alien.AlienExploredSectorIds.Add(currentSector.Id);
        var profile = ResolveAlienBehaviorProfile(alien.AlienRaceName);
        var rememberedFirstPortId = GetRememberedFirstPortWhileSeekingPair(alien, profile);
        var adjacentSectorIds = currentSector.Warps
            .Where(_sectors.ContainsKey)
            .Order()
            .ToArray();

        if ((profile.Aggressive || profile.Xenophobic) && !profile.Shy)
        {
            var target = _players.Values
                .Where(player =>
                    player.Id != alien.Id &&
                    player.IsOnline &&
                    !player.IsEliminated &&
                    adjacentSectorIds.Contains(player.CurrentSectorId) &&
                    CanAlienAutonomouslyAttackTarget(
                        alien,
                        player,
                        player.CurrentSectorId) &&
                    ShouldAlienInitiateAttackAgainstTarget(alien, player, profile))
                .OrderBy(player => player.CurrentSectorId)
                .ThenBy(player => player.Name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (target is not null)
            {
                alien.AlienTargetSectorId = target.CurrentSectorId;
                return;
            }

        }

        if (profile.Trades)
        {
            var portTarget = adjacentSectorIds.FirstOrDefault(sectorId =>
                sectorId != rememberedFirstPortId &&
                IsAlienCommodityPort(_sectors[sectorId].Port) &&
                (!profile.Shy || !_players.Values.Any(player =>
                    !player.IsAlien &&
                    player.IsOnline &&
                    !player.IsEliminated &&
                    player.CurrentSectorId == sectorId)) &&
                IsUsefulAlienTradePort(alien, _sectors[sectorId].Port!));
            if (portTarget > 0)
            {
                alien.AlienTargetSectorId = portTarget;
            }
        }
    }

    private static long? GetRememberedFirstPortWhileSeekingPair(
        PlayerState alien,
        AlienBehaviorProfile profile) =>
        profile.TradesPortPairs &&
        alien.AlienTradePortAId is { } firstPortId &&
        alien.AlienTradePortBId is null
            ? firstPortId
            : null;

    private static bool IsAlienCommodityPort(PortInfo? port) =>
        port is { Class: >= 1 and <= 8, IsUnderConstruction: false };

    private static bool IsUsefulAlienTradePort(PlayerState alien, PortInfo port)
    {
        for (var productIndex = 0; productIndex < 3; productIndex++)
        {
            if ((!IsPortSellingProduct(port, productIndex) &&
                 GetAlienCargo(alien, productIndex) > 0) ||
                (IsPortSellingProduct(port, productIndex) &&
                 GetEmptyCargoHolds(alien) > 0 &&
                 GetPortProductQuantity(port, GetPortProductName(productIndex)) > 0))
            {
                return true;
            }
        }

        return false;
    }

    private AlienPortPairTransition UpdateAlienPortPair(PlayerState alien, Sector currentSector)
    {
        var hadActivePair = HasActiveAlienPortPair(alien);
        var profile = ResolveAlienBehaviorProfile(alien.AlienRaceName);
        if (!profile.TradesPortPairs ||
            currentSector.Port is null ||
            !IsAlienCommodityPort(currentSector.Port))
        {
            ClearAlienPortPair(alien);
            return hadActivePair
                ? AlienPortPairTransition.Finished
                : AlienPortPairTransition.None;
        }

        if (alien.AlienTradePortAId is { } portAId &&
            alien.AlienTradePortBId is { } portBId)
        {
            var otherSectorId = currentSector.Id == portAId
                ? portBId
                : currentSector.Id == portBId
                    ? portAId
                    : 0;
            var path = otherSectorId > 0
                ? FindShortestPath(currentSector.Id, otherSectorId, maximumPathLength: 4)
                : [];
            if (otherSectorId > 0 &&
                path.Count is > 1 and <= 5 &&
                _sectors.TryGetValue(otherSectorId, out var otherSector) &&
                otherSector.Port is { } otherPort && IsAlienCommodityPort(otherPort))
            {
                var currentMask = GetPortProductAvailabilityMask(
                    currentSector.Port,
                    profile.PortDepletionPercent);
                if (!TryGetAlienPortPairProducts(
                        currentSector.Port,
                        otherPort,
                        currentMask,
                        out _,
                        out _))
                {
                    ClearAlienPortPair(alien);
                    return AlienPortPairTransition.Finished;
                }

                if (currentSector.Id == portAId)
                {
                    alien.AlienTradePortAProductMask = currentMask;
                }
                else
                {
                    alien.AlienTradePortBProductMask = currentMask;
                }

                alien.AlienTargetSectorId = otherSectorId;
                return AlienPortPairTransition.Active;
            }

            ClearAlienPortPair(alien);
            return AlienPortPairTransition.Finished;
        }

        var currentProductMask = GetPortProductAvailabilityMask(
            currentSector.Port,
            profile.MinimumPortPairCapacityPercent);
        if (alien.AlienTradePortAId is { } previousPortId &&
            previousPortId != currentSector.Id &&
            _sectors.TryGetValue(previousPortId, out var previousSector) &&
            previousSector.Port is { } previousPort && IsAlienCommodityPort(previousPort))
        {
            var path = FindShortestPath(currentSector.Id, previousPortId, maximumPathLength: 4);
            if (path.Count is > 1 and <= 5 &&
                PortProductMasksFormTradePair(
                    previousPort,
                    currentSector.Port,
                    alien.AlienTradePortAProductMask,
                    currentProductMask))
            {
                alien.AlienTradePortBId = currentSector.Id;
                alien.AlienTradePortBProductMask = currentProductMask;
                alien.AlienTargetSectorId = previousPortId;
                return AlienPortPairTransition.Active;
            }
        }

        alien.AlienTradePortAId = currentSector.Id;
        alien.AlienTradePortBId = null;
        alien.AlienTradePortAProductMask = currentProductMask;
        alien.AlienTradePortBProductMask = 0;
        return AlienPortPairTransition.None;
    }

    private void RouteAlienToClassZeroMaintenance(PlayerState alien)
    {
        if (FindAlienClassZeroMaintenanceSector(alien) is not { } sectorId)
        {
            alien.AlienTargetSectorId = null;
            return;
        }

        alien.AlienTargetSectorId = sectorId;
        alien.AlienAiMode = sectorId == alien.CurrentSectorId
            ? AlienAiMode.Resupply
            : AlienAiMode.ReturnHome;
    }

    private static bool HasActiveAlienPortPair(PlayerState alien) =>
        alien.AlienTradePortAId is not null && alien.AlienTradePortBId is not null;

    private static void ClearAlienPortPair(PlayerState alien)
    {
        if (alien.AlienTradePortAId is null &&
            alien.AlienTradePortBId is null &&
            alien.AlienTradePortAProductMask == 0 &&
            alien.AlienTradePortBProductMask == 0)
        {
            return;
        }

        alien.AlienTradePortAId = null;
        alien.AlienTradePortBId = null;
        alien.AlienTradePortAProductMask = 0;
        alien.AlienTradePortBProductMask = 0;
        alien.AlienTargetSectorId = null;
    }

    private static bool PortsFormTradePair(PortInfo first, PortInfo second)
    {
        var firstSellsToSecond = false;
        var secondSellsToFirst = false;
        for (var productIndex = 0; productIndex < 3; productIndex++)
        {
            firstSellsToSecond |=
                IsPortSellingProduct(first, productIndex) &&
                !IsPortSellingProduct(second, productIndex);
            secondSellsToFirst |=
                IsPortSellingProduct(second, productIndex) &&
                !IsPortSellingProduct(first, productIndex);
        }

        return firstSellsToSecond && secondSellsToFirst;
    }

    private static bool PortPairMeetsCapacityThreshold(
        PortInfo first,
        PortInfo second,
        int minimumPercent) =>
        TryGetPortPairProductMasks(first, second, minimumPercent, out _, out _);

    private static bool TryGetPortPairProductMasks(
        PortInfo first,
        PortInfo second,
        int minimumPercent,
        out int firstProductMask,
        out int secondProductMask)
    {
        firstProductMask = GetPortProductAvailabilityMask(first, minimumPercent);
        secondProductMask = GetPortProductAvailabilityMask(second, minimumPercent);
        return PortProductMasksFormTradePair(
            first,
            second,
            firstProductMask,
            secondProductMask);
    }

    private static bool PortProductMasksFormTradePair(
        PortInfo first,
        PortInfo second,
        int firstProductMask,
        int secondProductMask)
    {
        if (!PortsFormTradePair(first, second))
        {
            return false;
        }

        var differingDirections = GetPortSellingProductMask(first) ^
            GetPortSellingProductMask(second);
        var usableProducts = differingDirections & firstProductMask & secondProductMask;
        return usableProducts is 3 or 5 or 6 or 7;
    }

    private static bool TryGetAlienPortPairProducts(
        PortInfo currentPort,
        PortInfo otherPort,
        int currentProductMask,
        out int inboundProduct,
        out int outboundProduct)
    {
        var differingDirections = GetPortSellingProductMask(currentPort) ^
            GetPortSellingProductMask(otherPort);
        var usableProducts = differingDirections & currentProductMask;
        inboundProduct = Enumerable.Range(0, 3).FirstOrDefault(
            productIndex =>
                (usableProducts & GetPortProductBit(productIndex)) != 0 &&
                !IsPortSellingProduct(currentPort, productIndex) &&
                IsPortSellingProduct(otherPort, productIndex),
            -1);
        outboundProduct = Enumerable.Range(0, 3).FirstOrDefault(
            productIndex =>
                (usableProducts & GetPortProductBit(productIndex)) != 0 &&
                IsPortSellingProduct(currentPort, productIndex) &&
                !IsPortSellingProduct(otherPort, productIndex),
            -1);
        return inboundProduct >= 0 && outboundProduct >= 0;
    }

    private static int GetPortProductAvailabilityMask(PortInfo port, int minimumPercent)
    {
        var mask = 0;
        for (var productIndex = 0; productIndex < 3; productIndex++)
        {
            var product = GetPortProductName(productIndex);
            if (IsPortProductAvailableForAlienTrade(port, productIndex, minimumPercent))
            {
                mask |= GetPortProductBit(productIndex);
            }
        }

        return mask;
    }

    private static int GetPortSellingProductMask(PortInfo port)
    {
        var mask = 0;
        for (var productIndex = 0; productIndex < 3; productIndex++)
        {
            if (IsPortSellingProduct(port, productIndex))
            {
                mask |= GetPortProductBit(productIndex);
            }
        }

        return mask;
    }

    private static int GetPortProductBit(int productIndex) => 1 << (2 - productIndex);

    private static bool IsPortProductAvailableForAlienTrade(
        PortInfo port,
        int productIndex,
        int minimumPercent)
    {
        var product = GetPortProductName(productIndex);
        var maximum = GetPortProductMaximum(port, product);
        if (maximum <= 0)
        {
            return false;
        }

        var quantity = GetPortProductQuantity(port, product);
        var percent = Math.Clamp(minimumPercent, 0, 100);
        // PortInfo stores the displayed tradable amount. For buying ports this is
        // maximum minus the actor's internal stock, so both classic branches
        // reduce to the same available-capacity comparison here.
        return (long)quantity * 100 >= (long)maximum * percent;
    }

    private void QueueAlienPortNotification(PlayerState alien, Sector sector, bool landing)
    {
        if (sector.Port is null || sector.Port.IsUnderConstruction)
        {
            return;
        }

        var activityName = GetAlienPortActivityName(alien);
        var text = IsStardockSector(sector.Id)
            ? activityName + (landing
                ? " lands on the StarDock."
                : " blasts off from the StarDock.")
            : activityName + (landing
                ? " docks at " + sector.Port.Name + "."
                : " lifts off from " + sector.Port.Name + ".");
        foreach (var observer in GetOnlineHumanObservers(sector.Id))
        {
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(text));
        }
    }

    private void QueueAlienResupplyNotification(PlayerState alien, Sector sector, bool landing)
    {
        if (sector.Port is { IsUnderConstruction: false } &&
            (IsAlienMaintenancePort(sector.Id) || IsStardockSector(sector.Id)))
        {
            QueueAlienPortNotification(alien, sector, landing);
            return;
        }

        var planetIndex = FindAlienResupplyPlanetIndex(alien, sector);
        if (planetIndex < 0)
        {
            return;
        }

        var text = GetAlienPortActivityName(alien) + (landing
            ? " lands on "
            : " lifts off from ") + NormalizePlanetName(sector.Planets[planetIndex]) + ".";
        foreach (var observer in GetOnlineHumanObservers(sector.Id))
        {
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(text));
        }
    }

    private static int PositiveModulo(long value, int modulus) =>
        (int)(((value % modulus) + modulus) % modulus);

    private bool ShouldAlienMoveOnAttempt(
        PlayerState alien,
        AlienBehaviorProfile profile,
        DateTimeOffset now)
    {
        var gameAgeDays = Math.Max(0, (int)Math.Floor((now - _createdAtUtc).TotalDays));
        var targetPopulation = CalculateAlienPopulationForAge(profile, gameAgeDays);
        var populationCap = Math.Max(1, checked(targetPopulation * 2));
        var effectiveDenominator = Math.Min(
            Math.Max(1, profile.MovementChanceDenominator),
            populationCap);
        if (profile.FormsFleets)
        {
            var localFleetSize = _players.Values.Count(candidate =>
                candidate.IsAlien &&
                candidate.IsOnline &&
                !candidate.IsEliminated &&
                candidate.CurrentSectorId == alien.CurrentSectorId &&
                candidate.AlienRaceName.Equals(
                    alien.AlienRaceName,
                    StringComparison.OrdinalIgnoreCase));
            var fleetMultiplier = Math.Max(
                1,
                Math.Min(Math.Max(1, profile.FleetSize), localFleetSize));
            effectiveDenominator = checked(effectiveDenominator * fleetMultiplier);
        }

        var roll = PositiveModulo(
            StableAlienSeed(
                alien.AlienRaceName + " movement " + alien.Id.ToString("N"),
                alien.AlienMoveAttemptCounter),
            effectiveDenominator);
        return roll == 0;
    }

    private void ResupplyAlien(
        PlayerState alien,
        Sector sector,
        AlienBehaviorProfile profile)
    {
        if (alien.Ships.TryGetValue(alien.ShipId, out var ship))
        {
            ApplyAlienHullDefinition(ship);
            ApplyShip(alien, ship);
        }

        if (IsAlienMaintenancePort(sector.Id) && sector.Port is { } maintenancePort)
        {
            PurchaseAlienClassZeroUpgrades(alien, profile, maintenancePort);
        }
        else
        {
            var planetIndex = FindAlienResupplyPlanetIndex(alien, sector);
            if (planetIndex >= 0)
            {
                var homeworld = sector.GetPlanetInventoryAt(planetIndex);
                var fighterNeed = Math.Max(0, alien.MaxFighters - alien.Fighters);
                var fighters = Math.Min(fighterNeed, homeworld.Fighters);
                alien.Fighters += fighters;
                homeworld.Fighters -= fighters;

                var fuelNeed = Math.Max(0, alien.Holds - GetUsedCargoHolds(alien));
                var fuel = Math.Min(fuelNeed, homeworld.FuelOre);
                alien.FuelOre += fuel;
                homeworld.FuelOre -= fuel;
            }
        }

        alien.AlienTargetSectorId = null;
        SyncCurrentShip(alien);
    }

    private int FindAlienResupplyPlanetIndex(PlayerState alien, Sector sector)
    {
        if (!alien.CanLandOnPlanets)
        {
            return -1;
        }

        var inHomeSpace = alien.AlienHomeSpaceSectorIds.Contains(sector.Id);
        var homeworld = FindAlienHomeworldInventory(alien, sector);
        return Enumerable.Range(0, sector.Planets.Count)
            .FirstOrDefault(index =>
            {
                var inventory = sector.GetPlanetInventoryAt(index);
                // Relocated homeworlds are handled separately from ordinary race planets.
                return (inHomeSpace || ReferenceEquals(inventory, homeworld)) &&
                    IsPlanetOwnedByAlienRace(inventory, alien.AlienRaceName);
            }, -1);
    }

    private bool AlienCanPurchaseClassZeroUpgrade(
        PlayerState alien,
        AlienBehaviorProfile profile)
    {
        var reservedTradeCapital = alien.Holds * 1.5d *
            OpenTwFormulas.EquipmentBaseUnitPrice;
        var availableCredits = alien.Credits - reservedTradeCapital;
        var holdBatch = profile.HoldUpgradeUnits;
        if (alien.Holds + holdBatch <= alien.MaxHolds)
        {
            var holdCost = OpenTwFormulas.CalculateHoldUpgradeCost(
                _refitPrices.BaseHoldCost,
                alien.Holds,
                alien.Holds + holdBatch);
            return holdCost < availableCredits;
        }

        var fighterBatch = profile.FighterUpgradeUnits;
        if (alien.Fighters + fighterBatch > alien.MaxFighters)
        {
            return false;
        }

        var classZeroPrices = GetClassZeroUnitPrices();
        var fighterCost = checked((long)fighterBatch * classZeroPrices.FighterUnitPrice);
        return fighterCost < availableCredits;
    }

    private (int FighterUnitPrice, int ShieldUnitPrice) GetClassZeroUnitPrices()
    {
        return _refitPrices.UseDynamicClassZeroPrices
            ? OpenTwFormulas.CalculateClassZeroUnitPrices(_timeProvider.GetLocalNow())
            : (_refitPrices.FighterUnitPrice, _refitPrices.ShieldUnitPrice);
    }

    private void PurchaseAlienClassZeroUpgrades(
        PlayerState alien,
        AlienBehaviorProfile profile,
        PortInfo port)
    {
        var classZeroPrices = GetClassZeroUnitPrices();
        var fighterNeed = Math.Max(0, alien.MaxFighters - alien.Fighters);
        if (fighterNeed > 0)
        {
            var fighters = Math.Min(
                fighterNeed,
                alien.Credits / classZeroPrices.FighterUnitPrice);
            alien.Fighters += fighters;
            alien.Credits -= fighters * classZeroPrices.FighterUnitPrice;
        }

        var shieldNeed = Math.Max(0, alien.MaxShields - alien.Shields);
        if (shieldNeed > 0)
        {
            var shields = Math.Min(
                shieldNeed,
                alien.Credits / classZeroPrices.ShieldUnitPrice);
            alien.Shields += shields;
            alien.Credits -= shields * classZeroPrices.ShieldUnitPrice;
        }
    }

    private static bool ShouldAlienRobPort(
        PlayerState alien,
        AlienBehaviorProfile profile)
    {
        return profile.Robs &&
            profile.RobProfitPercent > 0 &&
            alien.Alignment <= PortThieveryAlignmentRequirement;
    }

    private bool CanAlienRobPort(
        PlayerState alien,
        PortInfo port,
        AlienBehaviorProfile profile)
    {
        return CalculateAlienPortRobberyAmount(alien, port, profile) > 0;
    }

    private bool CanAlienCommitPortCrime(
        PlayerState alien,
        PortInfo port,
        AlienBehaviorProfile profile) =>
        CanAlienRobPort(alien, port, profile) ||
        TrySelectAlienPortTheft(alien, port, out _, out _, out _);

    private bool ResolveAlienPortCrime(
        PlayerState alien,
        PortInfo port,
        AlienBehaviorProfile profile)
    {
        var robberyAmount = CalculateAlienPortRobberyAmount(alien, port, profile);
        var canSteal = TrySelectAlienPortTheft(
            alien,
            port,
            out var product,
            out var quantity,
            out var theftValue);
        if (canSteal && theftValue > robberyAmount)
        {
            return ResolveAlienPortStealing(alien, port, product, quantity);
        }

        return robberyAmount > 0
            ? ResolveAlienPortRobbery(alien, port, robberyAmount)
            : true;
    }

    private long CalculateAlienPortRobberyAmount(
        PlayerState alien,
        PortInfo port,
        AlienBehaviorProfile profile)
    {
        var safeLimit = OpenTwFormulas.EstimateRobLimitCredits(
            alien.Experience,
            _gameplayRules.RobFactor);
        var profitCap = OpenTwFormulas.CalculateAlienPortRobProfitCap(
            port.TreasuryCredits,
            Math.Clamp(profile.RobProfitPercent, 0, 100));
        var desiredReserve = OpenTwFormulas.CalculateAlienDesiredCashReserve(
            alien.Fighters,
            alien.Shields,
            alien.DefensiveOdds);
        var cashShortfall = Math.Max(0L, desiredReserve - alien.Credits);
        return Math.Min(profitCap, Math.Min(safeLimit, cashShortfall));
    }

    private bool ResolveAlienPortRobbery(
        PlayerState alien,
        PortInfo port,
        long attemptedAmount)
    {
        alien.PortCrimeAttemptCount = alien.PortCrimeAttemptCount == int.MaxValue
            ? 1
            : alien.PortCrimeAttemptCount + 1;
        alien.LastPortCrimeSectorId = alien.CurrentSectorId;
        alien.LastPortCrimeAttemptAmount = attemptedAmount;
        alien.LastPortCrimeWasRob = true;
        alien.AlienRobCounter = unchecked(alien.AlienRobCounter + 1);
        alien.AlienTradeCounter = unchecked(alien.AlienTradeCounter + 1);

        var stolen = Math.Min(port.TreasuryCredits, attemptedAmount);
        port.TreasuryCredits -= stolen;
        alien.Credits = checked(alien.Credits + stolen);
        SyncCurrentShip(alien);
        return true;
    }

    private bool ResolveAlienPortStealing(
        PlayerState alien,
        PortInfo port,
        string product,
        int quantity)
    {
        alien.PortCrimeAttemptCount = alien.PortCrimeAttemptCount == int.MaxValue
            ? 1
            : alien.PortCrimeAttemptCount + 1;
        alien.LastPortCrimeSectorId = alien.CurrentSectorId;
        alien.LastPortCrimeAttemptAmount = quantity;
        alien.LastPortCrimeWasRob = false;
        alien.AlienRobCounter = unchecked(alien.AlienRobCounter + 1);
        alien.AlienTradeCounter = unchecked(alien.AlienTradeCounter + 1);

        RemovePortProduct(port, product, quantity);
        AddCargo(alien, product, quantity);
        SyncCurrentShip(alien);
        return true;
    }

    private bool TrySelectAlienPortTheft(
        PlayerState alien,
        PortInfo port,
        out string product,
        out int quantity,
        out long value)
    {
        product = string.Empty;
        quantity = 0;
        value = 0;
        var safeLimit = OpenTwFormulas.EstimateStealLimitHolds(
            alien.Experience,
            _gameplayRules.StealFactor);
        var maximum = Math.Min(GetEmptyCargoHolds(alien), safeLimit);
        if (maximum <= 0)
        {
            return false;
        }

        for (var productIndex = 0; productIndex < 3; productIndex++)
        {
            if (!IsPortSellingProduct(port, productIndex))
            {
                continue;
            }

            var candidate = GetPortProductName(productIndex);
            var available = GetPortProductQuantity(port, candidate);
            if (available <= 0)
            {
                continue;
            }

            var candidateQuantity = Math.Min(maximum, available);
            var candidateValue = checked(
                (long)candidateQuantity * GetPortProductUnitPrice(port, productIndex));
            if (candidateValue <= value)
            {
                continue;
            }

            product = candidate;
            quantity = candidateQuantity;
            value = candidateValue;
        }

        return quantity > 0;
    }

    private void ResolveAlienPortTrade(PlayerState alien, Sector currentSector)
    {
        var port = currentSector.Port!;
        var pairedPort = TryGetAlienPortPairOtherPort(alien, currentSector);
        var currentProductMask = currentSector.Id == alien.AlienTradePortAId
            ? alien.AlienTradePortAProductMask
            : currentSector.Id == alien.AlienTradePortBId
                ? alien.AlienTradePortBProductMask
                : 0;
        var pairProductMask = pairedPort is not null
            ? (GetPortSellingProductMask(port) ^ GetPortSellingProductMask(pairedPort)) &
                currentProductMask
            : 0;
        for (var productIndex = 0; productIndex < 3; productIndex++)
        {
            var product = GetPortProductName(productIndex);
            var cargo = GetAlienCargo(alien, productIndex);
            if (!IsPortSellingProduct(port, productIndex) && cargo > 0)
            {
                var unitPrice = GetPortProductUnitPrice(port, productIndex);
                var capacity = GetPortProductQuantity(port, product);
                var quantity = Math.Min(cargo, capacity);
                if (quantity > 0)
                {
                    var value = checked((long)quantity * unitPrice);
                    RemovePortProduct(port, product, quantity);
                    SetAlienCargo(alien, productIndex, cargo - quantity);
                    alien.Credits = checked(alien.Credits + value);
                    SettlePortPayout(port, value);
                }
            }
        }

        var selectedPairProduct = pairedPort is null
            ? -1
            : Enumerable.Range(0, 3).FirstOrDefault(
                productIndex =>
                    (pairProductMask & GetPortProductBit(productIndex)) != 0 &&
                    IsPortSellingProduct(port, productIndex) &&
                    !IsPortSellingProduct(pairedPort, productIndex),
                -1);
        var purchaseOrder = selectedPairProduct < 0
            ? Enumerable.Range(0, 3)
            : new[] { selectedPairProduct }
                .Concat(Enumerable.Range(0, 3).Where(index => index != selectedPairProduct));
        foreach (var productIndex in purchaseOrder)
        {
            if (!IsPortSellingProduct(port, productIndex) ||
                (pairedPort is not null &&
                 (currentProductMask & GetPortProductBit(productIndex)) == 0))
            {
                continue;
            }

            var emptyHolds = GetEmptyCargoHolds(alien);
            var available = GetPortProductQuantity(port, GetPortProductName(productIndex));
            var unitPrice = GetPortProductUnitPrice(port, productIndex);
            var affordable = unitPrice <= 0 ? 0 : (int)Math.Min(int.MaxValue, alien.Credits / unitPrice);
            var quantity = Math.Min(emptyHolds, Math.Min(available, affordable));
            if (quantity <= 0)
            {
                continue;
            }

            var value = checked((long)quantity * unitPrice);
            RemovePortProduct(port, GetPortProductName(productIndex), quantity);
            SetAlienCargo(alien, productIndex, GetAlienCargo(alien, productIndex) + quantity);
            alien.Credits -= value;
            port.TreasuryCredits = checked(port.TreasuryCredits + value);
        }

        alien.AlienTradeCounter = unchecked(alien.AlienTradeCounter + 1);
        SyncCurrentShip(alien);
    }

    private PortInfo? TryGetAlienPortPairOtherPort(PlayerState alien, Sector currentSector)
    {
        var otherSectorId = currentSector.Id == alien.AlienTradePortAId
            ? alien.AlienTradePortBId
            : currentSector.Id == alien.AlienTradePortBId
                ? alien.AlienTradePortAId
                : null;
        return otherSectorId is { } id &&
            FindShortestPath(currentSector.Id, id, maximumPathLength: 4).Count is > 1 and <= 5 &&
            _sectors.TryGetValue(id, out var otherSector) &&
            otherSector.Port is { } otherPort && IsAlienCommodityPort(otherPort)
                ? otherPort
                : null;
    }

    private static int GetAlienCargo(PlayerState alien, int productIndex) => productIndex switch
    {
        0 => alien.FuelOre,
        1 => alien.Organics,
        2 => alien.Equipment,
        _ => 0
    };

    private static void SetAlienCargo(PlayerState alien, int productIndex, int value)
    {
        switch (productIndex)
        {
            case 0: alien.FuelOre = value; break;
            case 1: alien.Organics = value; break;
            case 2: alien.Equipment = value; break;
        }
    }

    private enum AlienPortPairTransition
    {
        None,
        Active,
        Finished,
        Stopped
    }

    private bool ResolveAlienAutonomousAttack(
        PlayerState alien,
        Sector sector,
        DateTimeOffset now) =>
        ResolveOrScheduleAlienAutonomousAttack(alien, sector, now, defer: false);

    private bool ResolveOrScheduleAlienAutonomousAttack(
        PlayerState alien,
        Sector sector,
        DateTimeOffset now,
        bool defer)
    {
        if (alien.IsEscapePod)
        {
            return false;
        }

        RefreshAlienSatisfiedGrudges(alien);
        var profile = ResolveAlienBehaviorProfile(alien.AlienRaceName);
        var target = _players.Values
            .Where(player =>
                player.Id != alien.Id &&
                player.IsOnline &&
                !player.IsEliminated &&
                player.CurrentSectorId == alien.CurrentSectorId &&
                CanAlienAutonomouslyAttackTarget(alien, player, sector.Id) &&
                ShouldAlienInitiateAttackAgainstTarget(alien, player, profile))
            .OrderBy(player => GetAlienGrudgeIndex(alien, player.Id) < 0 ? int.MaxValue : GetAlienGrudgeIndex(alien, player.Id))
            .ThenBy(player => player.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (target is null)
        {
            return false;
        }

        if (defer)
        {
            ScheduleAlienReaction(alien, target.Id, now, provoked: false);
            return true;
        }

        ResolveAlienAttackAgainstTarget(alien, target, now);
        return true;
    }

    private bool ResolveAlienAttackAgainstTarget(
        PlayerState alien,
        PlayerState target,
        DateTimeOffset now,
        bool provoked = false)
    {
        if (IsTruceActive) return false;
        if (alien.IsEscapePod || target.IsEliminated ||
            target.CurrentSectorId != alien.CurrentSectorId ||
            !CanAlienAutonomouslyAttackTarget(
                alien,
                target,
                target.CurrentSectorId,
                provoked))
        {
            return false;
        }

        var grudgeIndex = GetAlienGrudgeIndex(alien, target.Id);
        alien.AlienSatisfiedGrudgePlayerIds.Add(target.Id);
        var wave = CalculateAlienCounterattackWave(alien);
        if (grudgeIndex >= 0)
        {
            var severityTenths = 20 - Math.Min(9, grudgeIndex);
            wave = Math.Min(
                Math.Min(alien.Fighters, alien.MaxFightersPerAttack),
                Math.Max(1, wave * severityTenths / 10));
        }

        QueueAlienAttackNotifications(alien, target.Name, unmanned: false);
        var damage = OpenTwFormulas.CalculateShipCombatDamage(
            wave,
            alien.OffensiveOdds,
            GetCombatDefensiveOdds(target),
            target.Shields,
            target.Fighters,
            _randomNext);
        alien.Fighters -= damage.AttackerLosses;
        SyncCurrentShip(alien);
        target.Shields = Math.Max(0, target.Shields - damage.ShieldDamage);
        target.Fighters = Math.Max(0, target.Fighters - damage.FighterDamage);
        QueueAlienCombatNotification(target, alien, damage, now);
        if (damage.BattlePoints > 0)
        {
            ApplyAccidentalPhotonDetonation(target);
        }

        if (!IsShipDestroyed(target))
        {
            SyncCurrentShip(target);
            return false;
        }

        ResolveAlienCorbomiteRetaliation(alien, target);

        var destroyedShipType = target.ShipType;
        var victorName = alien.AlienRaceName + " " + alien.Name;
        if (target.IsAlien)
        {
            _ = LaunchAlienEscapePod(
                target,
                victorName,
                destroyedShipType,
                target.AlienRaceName + " " + target.Name +
                "'s " + destroyedShipType + " was destroyed by " + victorName + "!");
        }
        else
        {
            _ = LaunchEscapePod(
                target,
                victorName,
                salvageOwner: null,
                destroyedShipType,
                target.HasEscapePod,
                target.IsEscapePod,
                abandonedShip: false);
        }
        return true;
    }

    private bool ResolveAlienCorbomiteRetaliation(PlayerState alien, PlayerState target)
    {
        var devices = Math.Max(0, target.CorbomiteDevices);
        if (devices == 0)
        {
            return false;
        }

        var battlePoints = OpenTwFormulas.CalculateCorbomiteBattlePoints(devices);
        var damage = OpenTwFormulas.CalculateBattlePointDamage(
            battlePoints,
            alien.Shields,
            alien.Fighters);
        alien.Shields -= damage.ShieldDamage;
        alien.Fighters -= damage.FighterDamage;
        ApplyAccidentalPhotonDetonation(alien);
        SyncCurrentShip(alien);
        RecordDailyLog(
            alien.AlienRaceName + " " + alien.Name +
            " took radiation damage attacking " + target.Name);

        if (!IsShipDestroyed(alien))
        {
            return false;
        }

        target.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
            "Your Corbomite Devices DESTROYED " +
            alien.AlienRaceName + " " + alien.Name));
        var destroyedShipType = alien.ShipType;
        _ = LaunchAlienEscapePod(
            alien,
            target.Name,
            destroyedShipType,
            FormatAlienCorbomiteDestructionJournal(alien, destroyedShipType));
        return true;
    }

    private static string FormatAlienCorbomiteDestructionJournal(
        PlayerState alien,
        string destroyedShipType) =>
        alien.AlienRaceName +
        " " +
        alien.Name +
        "'s " +
        destroyedShipType +
        " was destroyed by a Corbomite Reaction!";

    private bool CanAlienAutonomouslyAttackTarget(
        PlayerState alien,
        PlayerState target,
        long sectorId,
        bool provoked = false)
    {
        if (!target.IsOnline ||
            IsDockedAtPort(target) ||
            target.IsObserver ||
            target.IsCloaked ||
            IsLandedOnPlanet(target))
        {
            return false;
        }

        if (target.IsAlien)
        {
            if (!AlienRaceIsHostileToAlien(alien, target))
            {
                return false;
            }
        }
        else
        {
            var hasGrudge = IsUnsatisfiedAlienGrudge(alien, target.Id);

            var profile = ResolveAlienBehaviorProfile(alien.AlienRaceName);
            if (!hasGrudge &&
                profile.LimitsAggressionByAlignment &&
                OpenTwFormulas.AlienAggressionIsLimitedByAlignment(
                    target.Alignment,
                    alien.Alignment))
            {
                return false;
            }

            if (IsFederationArmamentSector(sectorId))
            {
                return !IsPlayerFedSafe(target) &&
                    (provoked ||
                    IsShipboardInterdictorReady(target) ||
                    hasGrudge && _gameplayRules.AlienGrudgesOverrideFederationProtection);
            }
        }

        return !IsFederationArmamentSector(sectorId);
    }

    private bool ShouldAlienInitiateAttackAgainstTarget(
        PlayerState alien,
        PlayerState target,
        AlienBehaviorProfile profile)
    {
        if (target.IsAlien)
        {
            return AlienRaceIsHostileToAlien(alien, target);
        }

        return (profile.Aggressive &&
                !alien.AlienSatisfiedGrudgePlayerIds.Contains(target.Id)) ||
            IsUnsatisfiedAlienGrudge(alien, target.Id);
    }

    private bool AlienRaceIsHostileToAlien(PlayerState alien, PlayerState target)
    {
        if (!target.IsAlien ||
            alien.AlienRaceName.Equals(target.AlienRaceName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var profile = ResolveAlienBehaviorProfile(alien.AlienRaceName);
        if (!profile.Xenophobic)
        {
            return false;
        }

        var actingAlignment = ResolveAlienDefinitionAlignment(alien);
        var targetAlignment = ResolveAlienDefinitionAlignment(target);
        return !OpenTwFormulas.AlienRaceIsIgnored(
            actingAlignment,
            targetAlignment,
            profile.IgnoresOtherAlienRaces,
            profile.IgnoresRacesByAlignment);
    }

    private long ResolveAlienDefinitionAlignment(PlayerState alien)
    {
        var definitionAlignment = ResolveAlienRaceDefinition(alien.AlienRaceName)
            .AlignmentFormula.Multiplier;
        return definitionAlignment == 0 ? alien.Alignment : definitionAlignment;
    }

    private void RefreshAlienSatisfiedGrudges(PlayerState alien)
    {
        alien.AlienSatisfiedGrudgePlayerIds.RemoveWhere(playerId =>
            !_players.TryGetValue(playerId, out var player) ||
            player.CurrentSectorId != alien.CurrentSectorId);
    }

    private void ClearAlienSatisfiedGrudgesOnDeparture(PlayerState player, long originSectorId)
    {
        if (player.IsAlien)
        {
            return;
        }

        foreach (var alien in _players.Values.Where(candidate =>
                     candidate.IsAlien &&
                     candidate.CurrentSectorId == originSectorId))
        {
            alien.AlienSatisfiedGrudgePlayerIds.Remove(player.Id);
        }
    }

    private static bool IsUnsatisfiedAlienGrudge(PlayerState alien, Guid playerId) =>
        GetAlienGrudgeIndex(alien, playerId) >= 0 &&
        !alien.AlienSatisfiedGrudgePlayerIds.Contains(playerId);

    private static int GetAlienGrudgeIndex(PlayerState alien, Guid playerId) =>
        alien.AlienRaceGrudgePlayerIds.IndexOf(playerId);

    private void SynchronizeAlienRaceGrudges(string raceName)
    {
        var aliens = _players.Values
            .Where(candidate =>
                candidate.IsAlien &&
                candidate.AlienRaceName.Equals(raceName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(candidate => candidate.AlienRaceGrudgePlayerIds?.Count ?? 0)
            .ThenBy(candidate => candidate.Id)
            .ToArray();
        var canonical = aliens
            .Select(candidate => candidate.AlienRaceGrudgePlayerIds ?? [])
            .FirstOrDefault(list => list.Count > 0)
            ?.Distinct()
            .Take(10)
            .ToList() ?? [];
        foreach (var alien in aliens)
        {
            alien.AlienRaceGrudgePlayerIds = [.. canonical];
        }
    }

    private void RecordAlienRaceGrudge(PlayerState defeatedAlien, PlayerState attacker)
    {
        var profile = ResolveAlienBehaviorProfile(defeatedAlien.AlienRaceName);
        if (!profile.Unforgiving || attacker.IsAlien ||
            !_players.Values.Any(witness =>
                witness.IsAlien &&
                witness.Id != defeatedAlien.Id &&
                witness.IsOnline &&
                !witness.IsEliminated &&
                witness.AlienRaceName.Equals(
                    defeatedAlien.AlienRaceName,
                    StringComparison.OrdinalIgnoreCase) &&
                witness.CurrentSectorId == defeatedAlien.CurrentSectorId))
        {
            return;
        }

        RecordAlienRaceHostility(defeatedAlien, attacker);
    }

    private void RecordAlienRaceHostility(PlayerState attackedAlien, PlayerState attacker)
    {
        if (attacker.IsAlien)
        {
            return;
        }

        var grudges = attackedAlien.AlienRaceGrudgePlayerIds ?? [];
        grudges.Remove(attacker.Id);
        grudges.Insert(0, attacker.Id);
        if (grudges.Count > 10)
        {
            grudges.RemoveRange(10, grudges.Count - 10);
        }

        foreach (var alien in _players.Values.Where(candidate =>
                     candidate.IsAlien &&
                     candidate.AlienRaceName.Equals(
                         attackedAlien.AlienRaceName,
                         StringComparison.OrdinalIgnoreCase)))
        {
            alien.AlienRaceGrudgePlayerIds = [.. grudges];
            alien.AlienSatisfiedGrudgePlayerIds.Remove(attacker.Id);
        }

    }

    private bool ResolveAlienEntryAttacks(PlayerState player)
    {
        if (IsTruceActive) return false;
        if (player.IsAlien || player.IsEliminated ||
            !_sectors.TryGetValue(player.CurrentSectorId, out var sector))
        {
            return false;
        }

        foreach (var alien in _players.Values
                     .Where(candidate =>
                         candidate.IsAlien &&
                         candidate.IsOnline &&
                         !candidate.IsEliminated &&
                         !candidate.IsEscapePod &&
                         candidate.CurrentSectorId == player.CurrentSectorId)
                     .OrderBy(candidate => candidate.Id))
        {
            RefreshAlienSatisfiedGrudges(alien);
            var profile = ResolveAlienBehaviorProfile(alien.AlienRaceName);
            if ((!profile.Aggressive ||
                 alien.AlienSatisfiedGrudgePlayerIds.Contains(player.Id)) &&
                !IsUnsatisfiedAlienGrudge(alien, player.Id))
            {
                continue;
            }

            ScheduleAlienReaction(
                alien,
                player.Id,
                _timeProvider.GetUtcNow(),
                provoked: false);
        }

        return false;
    }

    private bool ResolveAlienPlanetaryAssault(
        PlayerState alien,
        Sector sector,
        DateTimeOffset now)
    {
        if (IsTruceActive) return false;
        var definition = ResolveAlienRaceDefinition(alien.AlienRaceName);
        var targetIndex = Enumerable.Range(0, sector.Planets.Count)
            .Where(index =>
                IsAlienPlanetaryAssaultTarget(
                    alien,
                    sector,
                    sector.GetPlanetInventoryAt(index)) ||
                IsCapturedAlienHomeworld(alien, sector, index))
            .OrderBy(index =>
                IsAlienRaceHomeworld(sector.GetPlanetInventoryAt(index), definition)
                    ? 0
                    : 1)
            .ThenBy(index => index)
            .FirstOrDefault(-1);
        if (targetIndex < 0)
        {
            return false;
        }

        var inventory = sector.GetPlanetInventoryAt(targetIndex);
        var planetName = NormalizePlanetName(sector.Planets[targetIndex]);
        var ownerName = inventory.OwnerName;
        var ownerIdentity = inventory.Ownership ?? InferLegacyPlanetOwnership(ownerName);
        var recapturingHomeworld = IsCapturedAlienHomeworld(alien, sector, targetIndex);

        if (inventory.AtmosphericQCannonLevelPercent > 0 &&
            inventory.FuelOre > 0 &&
            !IsPlanetPhotonDampened(sector, inventory))
        {
            var level = inventory.AtmosphericQCannonLevelPercent / 100d;
            var damage = OpenTwFormulas.CalculateAtmosphericQCannonDamage(
                inventory.FuelOre,
                level,
                _gameplayRules.AtmosphericQCannonDamageMultiplierPercent);
            if (damage > 0)
            {
                inventory.FuelOre -= CalculateQCannonFuelSpent(inventory.FuelOre, level);
                if (!alien.AlienRaceName.Equals("Ferrengi", StringComparison.OrdinalIgnoreCase))
                {
                    RecordDailyLog(
                        alien.AlienRaceName + " " + alien.Name +
                        " was blasted by a Quasar Cannon!");
                }
                ApplyAlienPlanetaryBattlePointDamage(alien, damage);
                QueueAlienPlanetaryDefenseReport(
                    ownerName,
                    now,
                    "Quasar Cannon on " + planetName + " blasted " +
                    alien.AlienRaceName + " " + alien.Name + " for " +
                    damage.ToString("N0", CultureInfo.InvariantCulture) +
                    " points (atmos)", ownerIdentity);
                if (DestroyAlienDuringPlanetaryAssault(alien, "a Quasar Cannon"))
                {
                    return true;
                }
            }
        }

        if (inventory.PlanetaryShieldingPowerLevel > 0)
        {
            var shieldCombat = OpenTwFormulas.CalculateOpenTwCasualtyExchange(
                alien.Fighters,
                ToOpenTwOddsWeight(alien.OffensiveOdds),
                checked(inventory.PlanetaryShieldingPowerLevel * 20),
                Math.Max(1, _gameplayRules.PlanetShieldDefensiveOddsTimes100 / 200),
                _randomNext);
            var destroyedShields = shieldCombat.DefenderLosses / 20;
            alien.Fighters = Math.Max(0, alien.Fighters - shieldCombat.AttackerLosses);
            inventory.PlanetaryShieldingPowerLevel -= destroyedShields;
            alien.AlienAttackCounter = unchecked(alien.AlienAttackCounter + 1);
            SyncCurrentShip(alien);
            QueueAlienPlanetaryDefenseReport(
                ownerName,
                now,
                alien.AlienRaceName + " " + alien.Name + " destroyed " +
                destroyedShields.ToString("N0", CultureInfo.InvariantCulture) +
                " of your Planetary Shields on planet " + planetName, ownerIdentity);
            if (inventory.PlanetaryShieldingPowerLevel == 0)
            {
                QueueAlienPlanetaryDefenseReport(
                    ownerName,
                    now,
                    alien.AlienRaceName + " " + alien.Name +
                    " wiped out the Shields on " + planetName, ownerIdentity);
                QueueAlienPlanetaryObserverReport(
                    sector.Id,
                    ownerName,
                    alien.AlienRaceName + " " + alien.Name +
                    " destroyed the Shields on " + planetName + "!", ownerIdentity);
                RecordDailyLog(
                    alien.AlienRaceName + " " + alien.Name +
                    " destroyed the Shields on " + planetName + "!");
            }
            return true;
        }

        var reactionPercent = Math.Clamp(inventory.MilitaryReactionPercent, 0, 100);
        var offensiveFighters = Math.Min(
            inventory.Fighters,
            (long)Math.Floor(inventory.Fighters * reactionPercent / 100d));
        if (offensiveFighters > 0 && !IsPlanetPhotonDampened(sector, inventory))
        {
            var reactionCombat = OpenTwFormulas.CalculateOpenTwCasualtyExchange(
                offensiveFighters,
                Math.Max(1, _gameplayRules.PlanetOffensiveFighterOddsTimes100 / 10),
                checked(alien.Shields + alien.Fighters),
                ToOpenTwOddsWeight(alien.DefensiveOdds),
                _randomNext);
            inventory.Fighters -= reactionCombat.AttackerLosses;
            ApplyAlienPlanetaryBattlePointDamage(alien, reactionCombat.DefenderLosses);
            QueueAlienPlanetaryDefenseReport(
                ownerName,
                now,
                "Your fighters on planet " + planetName + " lost " +
                reactionCombat.AttackerLosses.ToString("N0", CultureInfo.InvariantCulture) +
                " attacking " +
                alien.AlienRaceName + " " + alien.Name, ownerIdentity);
            if (DestroyAlienInvadingPlanet(alien, planetName, ownerName, now, ownerIdentity))
            {
                return true;
            }
        }

        if (inventory.Fighters == 0)
        {
            CaptureAlienPlanet(
                alien,
                sector,
                inventory,
                planetName,
                ownerName,
                recapturingHomeworld,
                now, ownerIdentity);
            return true;
        }

        var combat = OpenTwFormulas.CalculateOpenTwCasualtyExchange(
            alien.Fighters,
            ToOpenTwOddsWeight(alien.OffensiveOdds),
            inventory.Fighters,
            Math.Max(1, _gameplayRules.PlanetDefensiveFighterOddsTimes100 / 10),
            _randomNext);
        alien.Fighters = Math.Max(0, alien.Fighters - combat.AttackerLosses);
        inventory.Fighters = Math.Max(0, inventory.Fighters - combat.DefenderLosses);
        alien.AlienAttackCounter = unchecked(alien.AlienAttackCounter + 1);
        SyncCurrentShip(alien);

        var report =
            alien.AlienRaceName +
            " " +
            alien.Name +
            " destroyed " +
            combat.DefenderLosses.ToString("N0", CultureInfo.InvariantCulture) +
            " of your fighters on planet " +
            planetName;
        QueueAlienPlanetaryDefenseReport(ownerName, now, report, ownerIdentity);

        if (inventory.Fighters == 0)
        {
            CaptureAlienPlanet(
                alien,
                sector,
                inventory,
                planetName,
                ownerName,
                recapturingHomeworld,
                now, ownerIdentity);
        }

        if (!IsShipDestroyed(alien))
        {
            return true;
        }

        _ = DestroyAlienInvadingPlanet(alien, planetName, ownerName, now, ownerIdentity);
        return true;
    }

    private static void ApplyAlienPlanetaryBattlePointDamage(PlayerState alien, long damage)
    {
        var applied = OpenTwFormulas.CalculateBattlePointDamage(
            damage,
            alien.Shields,
            alien.Fighters);
        alien.Shields -= applied.ShieldDamage;
        alien.Fighters -= applied.FighterDamage;
    }

    private static int ToOpenTwOddsWeight(double odds) =>
        Math.Max(1, checked((int)Math.Round(odds * 10d, MidpointRounding.AwayFromZero)));

    private void CaptureAlienPlanet(
        PlayerState alien,
        Sector sector,
        PlanetInventory inventory,
        string planetName,
        string defeatedOwnerName,
        bool recapturingHomeworld,
        DateTimeOffset now,
        PlanetOwnership defeatedOwner)
    {
        inventory.OwnerName = alien.AlienRaceName;
        inventory.Ownership = new(PlanetOwnerKind.AlienRace,
            AlienRaceId: ResolveAlienRaceDefinition(alien.AlienRaceName).RaceId);
        alien.AlienTargetSectorId = null;
        QueueAlienPlanetaryDefenseReport(
            defeatedOwnerName,
            now,
            alien.AlienRaceName + " " + alien.Name +
            " invaded and captured " + planetName, defeatedOwner);
        var claimReport = alien.AlienRaceName + " claimed " + planetName;
        QueueAlienPlanetaryDefenseReport(defeatedOwnerName, now, claimReport, defeatedOwner);
        QueueAlienPlanetaryObserverReport(sector.Id, defeatedOwnerName, claimReport, defeatedOwner);
        if (recapturingHomeworld)
        {
            if (ResolveAlienBehaviorProfile(alien.AlienRaceName).FortifiesHomeworld)
            {
                alien.AlienAiMode = AlienAiMode.FortifyHomeworld;
            }

            return;
        }

        RecordDailyLog(
            alien.AlienRaceName + " " + alien.Name +
            " invaded " + planetName + "!");
    }

    private bool IsCapturedAlienHomeworld(PlayerState alien, Sector sector, int planetIndex)
    {
        var definition = ResolveAlienRaceDefinition(alien.AlienRaceName);
        if (definition.Homeworld is null ||
            !IsAlienRaceHomeworld(sector.GetPlanetInventoryAt(planetIndex), definition))
        {
            return false;
        }

        var inventory = sector.GetPlanetInventoryAt(planetIndex);
        return !string.IsNullOrWhiteSpace(inventory.OwnerName) &&
            !IsPlanetOwnedByAlienRace(inventory, alien.AlienRaceName);
    }

    private bool DestroyAlienDuringPlanetaryAssault(PlayerState alien, string cause)
    {
        SyncCurrentShip(alien);
        if (!IsShipDestroyed(alien))
        {
            return false;
        }

        var destroyedShipType = alien.ShipType;
        var journalShip = cause.Equals("a Quasar Cannon", StringComparison.Ordinal)
            ? FormatAlienQCannonJournalShip(alien)
            : destroyedShipType;
        _ = LaunchAlienEscapePod(
            alien,
            cause,
            destroyedShipType,
            dailyLogText:
                alien.AlienRaceName + " " + alien.Name + "'s " + journalShip +
                " was destroyed by " + cause + "!");
        return true;
    }

    private bool DestroyAlienInvadingPlanet(
        PlayerState alien,
        string planetName,
        string ownerName,
        DateTimeOffset now,
        PlanetOwnership ownerIdentity)
    {
        SyncCurrentShip(alien);
        if (!IsShipDestroyed(alien))
        {
            return false;
        }

        var actor = alien.AlienRaceName + " " + alien.Name;
        QueueAlienPlanetaryDefenseReport(
            ownerName,
            now,
            "Your fighters DESTROYED " + actor + "'s ship!", ownerIdentity);
        var destroyedShipType = alien.ShipType;
        _ = LaunchAlienEscapePod(
            alien,
            "planetary fighters",
            destroyedShipType,
            dailyLogText:
                actor + "'s ship was destroyed while invading " + planetName + "!");
        return true;
    }

    private static string FormatAlienQCannonJournalShip(PlayerState alien)
    {
        return alien.AlienRaceName.Equals("Ferrengi", StringComparison.OrdinalIgnoreCase)
            ? alien.ShipType
            : "ship";
    }

    private void QueueAlienPlanetaryDefenseReport(
        string ownerName,
        DateTimeOffset now,
        string report,
        PlanetOwnership ownerIdentity)
    {
        foreach (var owner in GetHumanPlanetOwners(ownerIdentity))
        {
            AppendAlienDefenseMail(owner, now, report);
            if (owner.IsOnline)
            {
                owner.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                    report));
            }
        }
    }

    private static void AppendAlienDefenseMail(
        PlayerState owner,
        DateTimeOffset now,
        string report)
    {
        if (owner.Mailbox.Count > 0)
        {
            var pending = owner.Mailbox[^1];
            if (pending.Sender.Equals("Deployed Fighters", StringComparison.Ordinal) &&
                pending.ReceivedAt == now)
            {
                owner.Mailbox[^1] = pending with
                {
                    Lines = pending.Lines.Append(report).ToArray()
                };
                return;
            }
        }

        owner.Mailbox.Add(new PlayerMailMessage("Deployed Fighters", now, [report]));
    }

    private void QueueAlienPlanetaryObserverReport(
        long sectorId,
        string ownerName,
        string report,
        PlanetOwnership ownerIdentity)
    {
        var ownerIds = GetHumanPlanetOwners(ownerIdentity).Select(owner => owner.Id).ToHashSet();
        foreach (var observer in GetOnlineHumanObservers(sectorId).Where(player =>
                     !ownerIds.Contains(player.Id)))
        {
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(report));
        }
    }

    private bool HasAlienPlanetaryAssaultTarget(PlayerState alien, Sector sector) =>
        Enumerable.Range(0, sector.Planets.Count)
            .Any(index => IsAlienPlanetaryAssaultTarget(
                alien,
                sector,
                sector.GetPlanetInventoryAt(index)));

    private bool IsAlienPlanetaryAssaultTarget(
        PlayerState alien,
        Sector sector,
        PlanetInventory inventory) =>
        alien.AlienHomeSpaceSectorIds.Contains(sector.Id) &&
        (inventory.Fighters > 0 || inventory.PlanetaryShieldingPowerLevel > 0) &&
        !string.IsNullOrWhiteSpace(inventory.OwnerName) &&
        !IsPlanetOwnedByAlienRace(inventory, alien.AlienRaceName);

    private IReadOnlyList<PlayerState> GetOnlineHumanObservers(long sectorId)
    {
        return _players.Values
            .Where(player =>
                !player.IsAlien &&
                player.IsOnline &&
                !player.IsEliminated &&
                !IsDockedAtPort(player) &&
                player.CurrentSectorId == sectorId)
            .OrderBy(player => player.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static void QueueAlienMovementNotifications(
        PlayerState alien,
        IReadOnlyList<PlayerState> departureObservers,
        IReadOnlyList<PlayerState> arrivalObservers)
    {
        foreach (var observer in departureObservers)
        {
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                alien.Name + " warps out of the sector."));
        }

        foreach (var observer in arrivalObservers)
        {
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                alien.Name + " warps into the sector."));
        }
    }

    private bool ResolveAlienDeployedFighterEncounter(
        PlayerState alien,
        Sector sector,
        DateTimeOffset now,
        bool engageNonOffensiveFighters)
    {
        if (IsTruceActive || sector.Fighters <= 0 || IsPhotonWaveActive(sector))
        {
            return false;
        }

        var owners = GetHumanFighterOwners(sector);
        if (owners.Count == 0)
        {
            return false;
        }

        var deployedFightersBefore = sector.Fighters;
        var actor = alien.AlienRaceName + " " + alien.Name;
        var fighterOwner = GetSectorFighterAttackerName(sector);
        var reportLine =
            "Report Sector " +
            sector.Id.ToString(CultureInfo.InvariantCulture) +
            ": " +
            actor +
            "'s " +
            GetAlienDeployedFighterShipType(alien) +
            " entered sector.";

        if (sector.FighterDisposition.Equals("Offensive", StringComparison.OrdinalIgnoreCase))
        {
            var exchange = OpenTwFormulas.CalculateOpenTwCasualtyExchange(
                sector.Fighters,
                attackerOddsWeight: 10,
                checked(alien.Shields + alien.Fighters),
                ToOpenTwOddsWeight(alien.OffensiveOdds),
                _randomNext);
            sector.Fighters -= exchange.AttackerLosses;
            ApplyAlienPlanetaryBattlePointDamage(alien, exchange.DefenderLosses);
            ApplyAccidentalPhotonDetonation(alien);
            SyncCurrentShip(alien);

            var lossLine = sector.FighterOwnerCorporationNumber is not null
                ? "Your Corp's fighters in sector " +
                  sector.Id.ToString(CultureInfo.InvariantCulture) +
                  " lost " +
                  exchange.AttackerLosses.ToString("N0", CultureInfo.InvariantCulture) +
                  " fighting off " +
                  actor
                : "Your fighters in sector " +
                  sector.Id.ToString(CultureInfo.InvariantCulture) +
                  " lost " +
                  exchange.AttackerLosses.ToString("N0", CultureInfo.InvariantCulture) +
                  " attacking " +
                  actor;
            RecordDailyLog(actor + " was attacked by " + fighterOwner + "'s fighters!");
            var lines = new List<string> { reportLine, lossLine };
            if (IsShipDestroyed(alien))
            {
                lines.Add("Your fighters DESTROYED " + actor + "'s ship!");
            }

            QueueAlienSectorFighterReports(owners, now, lines);
            if (sector.Fighters == 0)
            {
                ReplaceDefeatedSectorGridWithAlienFighters(
                    alien,
                    sector,
                    deployedFightersBefore);
            }

            if (IsShipDestroyed(alien))
            {
                var destroyedShipType = alien.ShipType;
                _ = LaunchAlienEscapePod(
                    alien,
                    fighterOwner + "'s fighters",
                    destroyedShipType,
                    actor + "'s " + destroyedShipType + " was destroyed by " +
                    fighterOwner + "'s fighters!");
            }

            return true;
        }

        if (!engageNonOffensiveFighters &&
            !_gameplayRules.InvincibleFerrengal &&
            !IsMbbsFerrengiHomeSpace(sector.Id))
        {
            QueueAlienSectorFighterReports(owners, now, [reportLine]);
            RetreatAlienToPreviousSector(alien);
            return true;
        }

        var fighterExchange = OpenTwFormulas.CalculateOpenTwCasualtyExchange(
            alien.Fighters,
            ToOpenTwOddsWeight(alien.OffensiveOdds),
            sector.Fighters,
            defenderOddsWeight: 10,
            _randomNext);
        alien.Fighters -= fighterExchange.AttackerLosses;
        sector.Fighters -= fighterExchange.DefenderLosses;
        SyncCurrentShip(alien);
        var destroyedLine =
            actor +
            " destroyed " +
            fighterExchange.DefenderLosses.ToString("N0", CultureInfo.InvariantCulture) +
            " of your fighters in sector " +
            sector.Id.ToString(CultureInfo.InvariantCulture);

        QueueAlienSectorFighterReports(owners, now, [reportLine, destroyedLine]);

        if (sector.Fighters == 0)
        {
            ReplaceDefeatedSectorGridWithAlienFighters(
                alien,
                sector,
                deployedFightersBefore);
            return true;
        }

        if (alien.Fighters == 0)
        {
            RetreatAlienToPreviousSector(alien);
        }

        return true;
    }

    private void ReplaceDefeatedSectorGridWithAlienFighters(
        PlayerState alien,
        Sector sector,
        long defeatedFighters)
    {
        ClearSectorFighterOwnership(sector);
        if (IsFederationArmamentSector(sector.Id) ||
            !alien.AlienHomeSpaceSectorIds.Contains(sector.Id) && alien.AlienHomeSectorId != sector.Id)
        {
            sector.Fighters = 0;
            return;
        }

        if (alien.Fighters <= 0 || alien.IsEliminated || alien.IsEscapePod)
        {
            return;
        }

        var threeQuarterFloor =
            (alien.Fighters / 4) * 3 + ((alien.Fighters % 4) * 3) / 4;
        var placementMaximum = Math.Min(
            defeatedFighters,
            alien.Fighters - threeQuarterFloor);
        placementMaximum = Math.Min(placementMaximum, int.MaxValue - 1L);
        if (placementMaximum <= 0)
        {
            return;
        }

        var placed = _randomNext(0, checked((int)placementMaximum + 1));
        if (placed <= 0)
        {
            return;
        }

        alien.Fighters -= placed;
        sector.Fighters = placed;
        SetAlienSectorFighterOwnerIdentity(sector, alien);
        sector.FighterDisposition = "Offensive";
        SyncCurrentShip(alien);
    }

    private static void QueueAlienSectorFighterReports(
        IReadOnlyList<PlayerState> owners,
        DateTimeOffset now,
        IReadOnlyList<string> lines)
    {
        foreach (var owner in owners)
        {
            owner.Mailbox.Add(new PlayerMailMessage("Deployed Fighters", now, lines));
            if (!owner.IsOnline)
            {
                continue;
            }

            for (var index = 0; index < lines.Count; index++)
            {
                owner.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                    (index == 0 ? "Deployed Fighters " : string.Empty) + lines[index]));
            }
        }
    }

    private bool IsMbbsFerrengiHomeSpace(long sectorId) =>
        _gameplayRules.Variant == OpenTwVariant.Mbbs &&
        _players.Values.Any(candidate =>
            candidate.IsAlien &&
            candidate.AlienRaceName.Equals("Ferrengi", StringComparison.OrdinalIgnoreCase) &&
            (candidate.AlienHomeSectorId == sectorId ||
             candidate.AlienHomeSpaceSectorIds.Contains(sectorId)));

    private void RetreatAlienToPreviousSector(PlayerState alien)
    {
        if (alien.PreviousSectorId is not { } previousSectorId ||
            !_sectors.ContainsKey(previousSectorId) ||
            TryHoldAlienDeparture(alien))
        {
            return;
        }

        var departureObservers = GetOnlineHumanObservers(alien.CurrentSectorId);
        MovePlayerToSector(alien, previousSectorId);
        QueueAlienMovementNotifications(
            alien,
            departureObservers,
            GetOnlineHumanObservers(previousSectorId));
    }

    private bool TryHoldAlienDeparture(PlayerState alien)
    {
        var sector = _sectors[alien.CurrentSectorId];
        if (_gameplayRules.SectorFightersPreventAlienInterdictorHold &&
            sector.Fighters > 0)
        {
            return false;
        }

        // Alien departure checks the ore reserve without consuming it.
        if (IsCurrentSectorHeldByPlanetaryInterdictor(alien))
        {
            return true;
        }

        var holder = _players.Values
            .Where(candidate =>
                candidate.Id != alien.Id &&
                !candidate.IsAlien &&
                candidate.IsOnline &&
                !candidate.IsEliminated &&
                !candidate.IsObserver &&
                candidate.CurrentSectorId == alien.CurrentSectorId &&
                !IsDockedAtPort(candidate) &&
                IsShipboardInterdictorReady(candidate))
            .OrderBy(candidate => candidate.Id)
            .FirstOrDefault();
        if (holder is null)
        {
            return false;
        }

        holder.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
            RenderShipboardInterdictorEscapeNotification(holder, alien)));
        return true;
    }

    private void ResolveAlienFighterOperations(
        PlayerState alien,
        Sector sector,
        DateTimeOffset now,
        bool engageNonOffensiveFighters)
    {
        if (IsFederationArmamentSector(sector.Id) &&
            sector.Fighters > 0 &&
            sector.FighterOwnerPlayerId is null &&
            sector.FighterOwnerCorporationNumber is null)
        {
            ClearSectorFighterOwnership(sector);
            sector.Fighters = 0;
            return;
        }

        if (sector.FighterOwnerAlienId == alien.Id && sector.Fighters > 0)
        {
            var profile = ResolveAlienBehaviorProfile(alien.AlienRaceName);
            if (profile.FortifiesHomeSpace &&
                alien.AlienHomeSpaceSectorIds.Contains(sector.Id))
            {
                return;
            }

            var capacity = Math.Max(0, alien.MaxFighters - alien.Fighters);
            var deployedBeforeCollection = sector.Fighters;
            var collected = Math.Min(capacity, sector.Fighters);
            alien.Fighters += collected;
            sector.Fighters -= collected;
            if (sector.Fighters == 0)
            {
                ClearSectorFighterOwnership(sector);
            }

            SyncCurrentShip(alien);
            if (collected > 0)
            {
                QueueAlienResourceActivityNotification(
                    alien,
                    sector,
                    collected == deployedBeforeCollection
                        ? " collects the deployed fighters."
                        : " collects some fighters.");
            }
            return;
        }

        if (!IsTruceActive && sector.FighterOwnerAlienId is { } alienOwnerId &&
            alienOwnerId != alien.Id &&
            sector.Fighters > 0 &&
            !IsPhotonWaveActive(sector))
        {
            var sameRaceOwner = _players.TryGetValue(alienOwnerId, out var owner) &&
                owner.IsAlien &&
                owner.AlienRaceName.Equals(
                    alien.AlienRaceName,
                    StringComparison.OrdinalIgnoreCase);
            if (sameRaceOwner)
            {
                return;
            }

            var combat = OpenTwFormulas.CalculateSectorFighterCombat(
                alien.Fighters,
                alien.OffensiveOdds,
                sector.Fighters,
                _randomNext);
            alien.Fighters -= combat.AttackerLosses;
            sector.Fighters -= combat.DefenderLosses;
            SyncCurrentShip(alien);
            if (sector.Fighters == 0)
            {
                ClearSectorFighterOwnership(sector);
            }
        }

        ResolveAlienDeployedFighterEncounter(alien, sector, now, engageNonOffensiveFighters);
    }

    private void SetAlienSectorFighterOwnership(
        Sector sector,
        PlayerState alien,
        long fighters)
    {
        sector.Fighters = fighters;
        SetAlienSectorFighterOwnerIdentity(sector, alien);
        sector.FighterDisposition = ResolveAlienBehaviorProfile(alien.AlienRaceName).Aggressive
            ? "Offensive"
            : "Defensive";
    }

    private void SetAlienSectorFighterOwnerIdentity(Sector sector, PlayerState alien)
    {
        var pluralName = ResolveAlienRaceDefinition(alien.AlienRaceName).PluralName.Trim();
        var ownerName = pluralName.StartsWith("the ", StringComparison.OrdinalIgnoreCase)
            ? pluralName
            : "the " + pluralName;
        sector.FighterOwner = "belong to " + ownerName;
        sector.FighterOwnerPlayerId = null;
        sector.FighterOwnerCorporationNumber = null;
        sector.FighterOwnerAlienId = alien.Id;
        sector.FighterOwnerName = ownerName;
    }

    private void NormalizeAlienSectorFighterOwnership()
    {
        foreach (var sector in _sectors.Values.Where(sector =>
                     sector.Fighters > 0 && sector.FighterOwnerAlienId is not null))
        {
            if (sector.FighterOwnerAlienId is { } ownerId &&
                _players.TryGetValue(ownerId, out var alien) &&
                alien.IsAlien &&
                _alienRaceDefinitions.Any(definition =>
                    definition.SingularName.Equals(
                        alien.AlienRaceName,
                        StringComparison.OrdinalIgnoreCase)))
            {
                SetAlienSectorFighterOwnerIdentity(sector, alien);
                continue;
            }

            sector.Fighters = 0;
            ClearSectorFighterOwnership(sector);
        }
    }

    private void QueueAlienResourceActivityNotification(
        PlayerState alien,
        Sector sector,
        string action)
    {
        foreach (var observer in GetOnlineHumanObservers(sector.Id))
        {
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                alien.Name + action));
        }
    }

    private bool LaunchAlienEscapePod(
        PlayerState alien,
        string victorName,
        string destroyedShipType,
        string dailyLogText)
    {
        return LaunchEscapePod(
            alien,
            victorName,
            salvageOwner: null,
            destroyedShipType,
            alien.HasEscapePod,
            alien.IsEscapePod,
            abandonedShip: false,
            dailyLogText: dailyLogText,
            observerDestructionText:
                GetAlienPortActivityName(alien) +
                "'s ship just exploded into a brilliant fireball!");
    }

    private bool ResolveAlienMineEncounter(
        PlayerState alien,
        Sector sector,
        DateTimeOffset now)
    {
        if (IsTruceActive) return false;
        if (sector.ArmidMines <= 0)
        {
            ApplyAlienLimpetMineEntry(alien, sector, now);
            return false;
        }

        var alienOwner = sector.ArmidMineOwnerPlayerId is { } ownerId &&
            _players.TryGetValue(ownerId, out var ownerPlayer) &&
            ownerPlayer.IsAlien
                ? ownerPlayer
                : null;
        if (alienOwner?.Id == alien.Id)
        {
            return false;
        }

        var owners = GetHumanMineOwners(sector, "Armid");
        if (owners.Count == 0 && alienOwner is null)
        {
            return false;
        }

        var minimumDamage = 10 + (int)Math.Abs(
            (alien.AlienMoveCounter + sector.Id + alien.Id.GetHashCode()) % 6);
        var damage = Math.Max(minimumDamage, alien.Shields / 2);
        damage = Math.Min(damage, alien.Shields + alien.Fighters);
        sector.ArmidMines--;
        if (sector.ArmidMines == 0)
        {
            ClearSectorMineOwner(sector, "Armid");
        }

        var shieldDamage = Math.Min(alien.Shields, damage);
        alien.Shields -= shieldDamage;
        var fighterDamage = damage - shieldDamage;
        alien.Fighters = Math.Max(0, alien.Fighters - fighterDamage);
        SyncCurrentShip(alien);

        var reportLine =
            "Your mines in " +
            sector.Id.ToString(CultureInfo.InvariantCulture) +
            " did " +
            damage.ToString(CultureInfo.InvariantCulture) +
            " damage to " +
            alien.AlienRaceName +
            " " +
            alien.Name;
        foreach (var owner in owners)
        {
            owner.Mailbox.Add(new PlayerMailMessage("Mines", now, [reportLine]));
            if (owner.IsOnline)
            {
                owner.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(reportLine));
            }
        }

        if (!IsShipDestroyed(alien))
        {
            return false;
        }

        var destroyedShipType = alien.ShipType;
        LaunchAlienEscapePod(
            alien,
            "Armid mines",
            destroyedShipType,
            dailyLogText:
                alien.AlienRaceName +
                " " +
                alien.Name +
                "'s " +
                destroyedShipType +
                " was destroyed by mines!");
        return true;
    }

    private void ApplyAlienLimpetMineEntry(
        PlayerState alien,
        Sector sector,
        DateTimeOffset now)
    {
        if (IsTruceActive) return;
        if (sector.LimpetMines <= 0)
        {
            return;
        }

        var alienOwner = sector.LimpetMineOwnerPlayerId is { } ownerId &&
            _players.TryGetValue(ownerId, out var ownerPlayer) &&
            ownerPlayer.IsAlien
                ? ownerPlayer
                : null;
        if (alienOwner is not null)
        {
            return;
        }

        var owners = GetHumanMineOwners(sector, "Limpet");
        if (owners.Count == 0)
        {
            return;
        }

        var attachment = CreateLimpetAttachment(sector);
        sector.LimpetMines--;
        if (sector.LimpetMines == 0)
        {
            ClearSectorMineOwner(sector, "Limpet");
        }

        alien.LimpetsAttached++;
        SyncCurrentShip(alien);
        alien.Ships[alien.ShipId].LimpetAttachments.Add(attachment);

        QueueLimpetActivationReport(sector, now, owners);
    }

    private void QueueLimpetActivationReport(
        Sector sector,
        DateTimeOffset now,
        IReadOnlyList<PlayerState> owners)
    {
        var activationLine =
            "Limpet mine in " +
            sector.Id.ToString(CultureInfo.InvariantCulture) +
            " activated";
        foreach (var owner in owners)
        {
            owner.Mailbox.Add(new PlayerMailMessage("Mines", now, [activationLine]));
            if (owner.IsOnline)
            {
                owner.PendingSystemNotifications.Enqueue(
                    new PlayerSystemNotification(activationLine));
            }
        }
    }

    private bool ResolveAlienSectorEntryHazards(
        PlayerState alien,
        Sector sector,
        DateTimeOffset now)
    {
        if (ResolveAlienNavigationHazard(alien, sector))
        {
            return true;
        }

        if (ResolveAlienMineEncounter(alien, sector, now))
        {
            return true;
        }

        return ResolveAlienSectorQCannons(alien, sector, now);
    }

    private bool ResolveAlienNavigationHazard(PlayerState alien, Sector sector)
    {
        var hazardPercent = sector.NavigationHazardPercent;
        var roll = PositiveModulo(
            (long)alien.AlienMoveCounter + sector.Id + alien.Id.GetHashCode(),
            100) + 1;
        if (hazardPercent <= 0 ||
            !OpenTwFormulas.NavigationHazardCollisionOccurs(hazardPercent, roll))
        {
            return false;
        }

        var damage = OpenTwFormulas.CalculateNavigationHazardDamage(
            hazardPercent,
            _gameplayRules.NavigationHazardDamagePerPercent);
        var applied = OpenTwFormulas.CalculateBattlePointDamage(
            damage,
            alien.Shields,
            alien.Fighters);
        alien.Shields -= applied.ShieldDamage;
        alien.Fighters -= applied.FighterDamage;
        ApplyAccidentalPhotonDetonation(alien);
        SyncCurrentShip(alien);
        if (!IsShipDestroyed(alien))
        {
            return false;
        }

        var destroyedShipType = alien.ShipType;
        _ = LaunchAlienEscapePod(
            alien,
            "a Navigational Hazard",
            destroyedShipType,
            dailyLogText:
                alien.AlienRaceName +
                " " +
                alien.Name +
                "'s " +
                destroyedShipType +
                " was destroyed by collision with a Navigational Hazard!");
        return true;
    }

    private bool ResolveAlienSectorQCannons(
        PlayerState alien,
        Sector sector,
        DateTimeOffset now)
    {
        foreach (var planet in GetPlanetsInRegistryOrder(sector))
        {
            var inventory = planet.Inventory;
            if (inventory.SectorQCannonLevelPercent <= 0 ||
                inventory.FuelOre <= 0 ||
                IsPlanetPhotonDampened(sector, inventory))
            {
                continue;
            }

            var level = inventory.SectorQCannonLevelPercent / 100d;
            var damage = OpenTwFormulas.CalculateSectorQCannonDamage(
                inventory.FuelOre,
                level,
                _gameplayRules.SectorQCannonDamageMultiplierPercent);
            if (damage <= 0)
            {
                continue;
            }

            inventory.FuelOre -= CalculateQCannonFuelSpent(inventory.FuelOre, level);
            if (!alien.AlienRaceName.Equals("Ferrengi", StringComparison.OrdinalIgnoreCase))
            {
                RecordDailyLog(
                    alien.AlienRaceName + " " + alien.Name +
                    " was blasted by a Quasar Cannon!");
            }
            var applied = OpenTwFormulas.CalculateBattlePointDamage(
                damage,
                alien.Shields,
                alien.Fighters);
            alien.Shields -= applied.ShieldDamage;
            alien.Fighters -= applied.FighterDamage;
            ApplyAccidentalPhotonDetonation(alien);
            SyncCurrentShip(alien);

            var planetName = NormalizePlanetName(planet.Name);
            var report =
                "Quasar Cannon on " + planetName + " blasted " +
                alien.AlienRaceName + " " + alien.Name + " for " +
                damage.ToString("N0", CultureInfo.InvariantCulture) + " points (sect)";
            QueueAlienPlanetaryDefenseReport(inventory.OwnerName, now, report,
                inventory.Ownership ?? InferLegacyPlanetOwnership(inventory.OwnerName));

            if (!IsShipDestroyed(alien))
            {
                continue;
            }

            var destroyedShipType = alien.ShipType;
            _ = LaunchAlienEscapePod(
                alien,
                "a Quasar Cannon",
                destroyedShipType,
                dailyLogText:
                    alien.AlienRaceName +
                    " " +
                    alien.Name +
                    "'s " +
                    FormatAlienQCannonJournalShip(alien) +
                    " was destroyed by a Quasar Cannon!");
            return true;
        }

        return false;
    }

    private bool ResolveAlienCounterattacks(PlayerState attacker, PlayerState attackedAlien)
    {
        var profile = ResolveAlienBehaviorProfile(attackedAlien.AlienRaceName);
        var responders = _players.Values
            .Where(alien =>
                alien.IsAlien &&
                alien.IsOnline &&
                !alien.IsEliminated &&
                !alien.IsEscapePod &&
                alien.AlienRaceName.Equals(
                    attackedAlien.AlienRaceName,
                    StringComparison.OrdinalIgnoreCase) &&
                alien.CurrentSectorId == attacker.CurrentSectorId &&
                alien.Fighters > 0)
            .OrderBy(alien => alien.Id)
            .ToArray();

        if (!profile.Protective)
        {
            responders = responders.Where(alien => alien.Id == attackedAlien.Id).ToArray();
        }

        var now = _timeProvider.GetUtcNow();
        foreach (var alien in responders)
        {
            ScheduleAlienReaction(alien, attacker.Id, now, provoked: true);
        }

        return false;
    }

    private static long CalculateAlienCounterattackWave(PlayerState alien)
    {
        var maximum = Math.Min(alien.Fighters, alien.MaxFightersPerAttack);
        if (maximum <= 0)
        {
            return 0;
        }

        var identitySeed = alien.Id.ToByteArray().Aggregate(0, (sum, value) => sum + value);
        var sequence = identitySeed + ((long)alien.AlienAttackCounter * 37);
        var percentage = 25 + (int)Math.Abs(sequence % 76);
        alien.AlienAttackCounter = unchecked(alien.AlienAttackCounter + 1);
        return Math.Max(1, maximum * percentage / 100);
    }

    private void QueueAlienAttackNotifications(
        PlayerState alien,
        string targetName,
        bool unmanned)
    {
        var activityName = GetAlienPortActivityName(alien);
        foreach (var observer in GetOnlineHumanObservers(alien.CurrentSectorId))
        {
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                activityName + " is powering up weapons systems!"));
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                activityName +
                " launches a wave of fighters at " +
                (unmanned ? "the " : string.Empty) +
                targetName));
        }
    }

    private static void QueueAlienCombatNotification(
        PlayerState target,
        PlayerState alien,
        ShipCombatDamage damage,
        DateTimeOffset now)
    {
        var report = new System.Text.StringBuilder()
            .Append(alien.AlienRaceName)
            .Append(' ')
            .Append(alien.Name)
            .Append(" destroyed ");

        if (damage.ShieldDamage > 0)
        {
            report
                .Append(damage.ShieldDamage.ToString(CultureInfo.InvariantCulture))
                .Append(" shield points and ");
        }

        report
            .Append(damage.FighterDamage.ToString(CultureInfo.InvariantCulture))
            .Append(" fighters.");
        target.Mailbox.Add(new PlayerMailMessage(
            "Shipboard Computers",
            now,
            [report.ToString()]));
        target.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
            "Shipboard Computers " + report));
    }

    private IReadOnlyList<PlayerState> GetHumanFighterOwners(Sector sector)
    {
        if (sector.FighterOwnerPlayerId is { } ownerPlayerId &&
            _players.TryGetValue(ownerPlayerId, out var owner) &&
            !owner.IsAlien)
        {
            return [owner];
        }

        if (sector.FighterOwnerCorporationNumber is { } corporationNumber)
        {
            return _players.Values
                .Where(player => !player.IsAlien && player.CorporationNumber == corporationNumber)
                .OrderBy(player => player.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        return [];
    }

    private IReadOnlyList<PlayerState> GetHumanMineOwners(Sector sector, string mineType)
    {
        var ownerPlayerId = mineType == "Armid"
            ? sector.ArmidMineOwnerPlayerId
            : sector.LimpetMineOwnerPlayerId;
        if (ownerPlayerId is { } playerId &&
            _players.TryGetValue(playerId, out var owner) &&
            !owner.IsAlien)
        {
            return [owner];
        }

        var ownerCorporationNumber = mineType == "Armid"
            ? sector.ArmidMineOwnerCorporationNumber
            : sector.LimpetMineOwnerCorporationNumber;
        if (ownerCorporationNumber is { } corporationNumber)
        {
            return _players.Values
                .Where(player => !player.IsAlien && player.CorporationNumber == corporationNumber)
                .OrderBy(player => player.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        var ownerName = mineType == "Armid"
            ? sector.ArmidMineOwnerName
            : sector.LimpetMineOwnerName;
        if (ownerName.Length > 0)
        {
            var legacyOwner = _players.Values.FirstOrDefault(player =>
                !player.IsAlien &&
                player.Name.Equals(ownerName, StringComparison.OrdinalIgnoreCase));
            if (legacyOwner is not null)
            {
                return [legacyOwner];
            }
        }

        return [];
    }

    private static string GetAlienSectorLabel(PlayerState alien)
    {
        return alien.AlienRaceName switch
        {
            "Ascian Wanderer" => "Ascian W",
            "SubterFuge" => "SubterFu",
            _ => alien.AlienRaceName
        };
    }

    private static string GetAlienShipDisplayType(PlayerState alien)
    {
        if (alien.IsEscapePod)
        {
            return alien.ShipType;
        }

        return alien.AlienRaceName switch
        {
            "Ascian Wanderer" => ". " + alien.ShipType,
            "Ferrengi" => "Ferrengi " + alien.ShipType,
            "SubterFuge" => "Unknown " + alien.ShipType,
            _ => alien.ShipType
        };
    }

    private static string GetAlienDeployedFighterShipType(PlayerState alien)
    {
        return alien.AlienRaceName switch
        {
            "Androsynth" or
            "Arilou" or
            "Chenjesu" or
            "Ilwrath" or
            "Kohr-ah" or
            "Mmrnhrm" or
            "Mycon" or
            "Shofixti" or
            "Spathi" or
            "Syreen" or
            "Umgah" or
            "Ur-Quon" or
            "VUX" or
            "Yehat"
                when alien.ShipType.StartsWith(
                    alien.AlienRaceName + " ",
                    StringComparison.OrdinalIgnoreCase)
                => alien.ShipType[(alien.AlienRaceName.Length + 1)..],
            _ => alien.ShipType
        };
    }

    private static string GetAlienPortActivityName(PlayerState alien)
    {
        var raceName = alien.AlienRaceName;
        var article = raceName.Length > 0 &&
            "AEIOU".Contains(char.ToUpperInvariant(raceName[0]))
                ? "an "
                : "a ";
        return article + raceName + " ship";
    }

    private sealed record AlienTraderSeed(
        Guid Id,
        string Name,
        string RaceName,
        string RankTitle,
        string ShipName,
        string ShipType,
        long SectorId,
        long Fighters,
        long Alignment,
        long Experience,
        long Credits);

    private sealed record AlienHomeworldSeed(
        string RaceName,
        string HomeworldName,
        PlanetClass PlanetClass,
        int StartingCitadelLevel,
        int MinimumOuterSector,
        bool StartsWithPlanetaryShields = false,
        bool StartsWithInterdictor = false,
        int? PlanetCategoryNumber = null,
        string? RaceId = null)
    {
        public AlienHomeworldDefinition ToDefinition() => new(
            HomeworldName,
            PlanetClass,
            StartingCitadelLevel,
            MinimumOuterSector,
            StartsWithPlanetaryShields,
            StartsWithInterdictor,
            PlanetCategoryNumber);
    }

    private sealed record AlienReinforcementIdentity(
        string RaceName,
        string Name,
        string RankTitle,
        string ShipName);
}

public sealed record AlienBehaviorProfile(
    int StartingPopulation,
    int MaximumPopulation,
    int StartingPopulationDay,
    int MaximumPopulationDay,
    int MovementChanceDenominator,
    int AnomalyChanceDenominator,
    int ExplorationProbabilityPercent,
    int RetreatFighterThreshold,
    int RobProfitPercent,
    int FleetSize,
    int AssaultSize,
    bool Protective,
    bool Organized,
    bool FormsFleets,
    bool Anomalous,
    bool Aggressive,
    bool Shy,
    bool FederationShy,
    bool Trades,
    bool Robs,
    bool HasHomeSector,
    bool StaysHome,
    bool HasHomeworld,
    bool Unforgiving = false,
    bool Regenerates = false,
    bool RecapturesHomeworld = false,
    bool FortifiesHomeworld = false,
    bool FortifiesHomeSpace = false,
    int MinimumPortPairCapacityPercent = 50,
    int PortDepletionPercent = 25,
    int HoldUpgradeUnits = 10,
    int FighterUpgradeUnits = 1_000,
    bool Xenophobic = false,
    bool RestrictWeakToHomeSpace = false,
    bool TradesPortPairs = false,
    bool IgnoresOtherAlienRaces = false,
    bool LimitsAggressionByAlignment = false,
    bool IgnoresRacesByAlignment = false,
    bool AwardsKillBounty = false)
{
    [JsonIgnore]
    public int MoveRate => MovementChanceDenominator;

    [JsonIgnore]
    public int ExploreChance => ExplorationProbabilityPercent;

    public bool IsMovementRollSuccessful(long roll) =>
        MovementChanceDenominator > 0 &&
        roll % MovementChanceDenominator == 0;
}
