using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace OpenTW.Core;

public static class OpenTwNameCatalog
{
    private const int AlienCorpusSize = 4_096;
    private const int AlienShipCorpusSize = 4_096;
    private const int PortCorpusSize = 8_192;

    public static IReadOnlyList<string> AlienNames { get; } = BuildAlienNames();

    public static IReadOnlyList<string> AlienShipNames { get; } = BuildAlienShipNames();

    public static IReadOnlyList<string> PortNames { get; } = BuildPortNames();

    public static string GetAlienName(int universeSeed, long ordinal)
    {
        if (ordinal < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ordinal));
        }

        return SelectFromRotation(AlienNames, universeSeed, "alien", ordinal);
    }

    public static string GetPortName(int universeSeed, int ordinal)
    {
        if (ordinal < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ordinal));
        }

        return SelectFromRotation(PortNames, universeSeed, "port", ordinal);
    }

    public static string GetAlienShipName(int universeSeed, long ordinal)
    {
        if (ordinal < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ordinal));
        }

        return SelectFromRotation(AlienShipNames, universeSeed, "alien-ship", ordinal);
    }

    private static IReadOnlyList<string> BuildAlienNames()
    {
        string[] singleStarts =
        [
            "Bel", "Cor", "Dra", "Fal", "Gher", "Kel", "Lun", "Mer",
            "Nex", "Or", "Pra", "Quel", "Sar", "Tor", "Vey", "Zan"
        ];
        string[] singleVowels = ["a", "e", "i", "o", "u", "ae", "io", "ou"];
        string[] singleEnds = ["n", "r", "s", "th", "k", "m", "v", "l"];
        string[] givenEnds = ["an", "en", "ir", "or"];
        string[] familyStarts =
        [
            "Ash", "Brel", "Cev", "Dorn", "Esh", "Faro",
            "Ghalen", "Hav", "Irix", "Jor", "Keth", "Luma"
        ];
        string[] familyEnds = ["ar", "en", "is", "oth"];

        var names = new List<string>(AlienCorpusSize);
        foreach (var start in singleStarts)
        {
            foreach (var vowel in singleVowels)
            {
                foreach (var end in singleEnds)
                {
                    names.Add(start + vowel + end);
                }
            }
        }

        foreach (var start in singleStarts)
        {
            foreach (var givenEnd in givenEnds)
            {
                foreach (var familyStart in familyStarts)
                {
                    foreach (var familyEnd in familyEnds)
                    {
                        names.Add(start + givenEnd + " " + familyStart + familyEnd);
                    }
                }
            }
        }

        return ValidateCorpus(names, AlienCorpusSize, "alien");
    }

    private static IReadOnlyList<string> BuildAlienShipNames()
    {
        string[] qualifiers =
        [
            "Abyssal", "Argent", "Astral", "Bitter", "Black", "Blazing", "Bleak", "Bright",
            "Broken", "Celestial", "Cinder", "Cold", "Cosmic", "Crimson", "Dark", "Dawn",
            "Deep", "Distant", "Dread", "Dusken", "Ebon", "Ember", "Empty", "Endless",
            "Fallen", "Far", "Final", "Frozen", "Ghost", "Glass", "Golden", "Hollow",
            "Iron", "Last", "Lucent", "Lunar", "Midnight", "Nebular", "Night", "Obsidian",
            "Pale", "Phantom", "Quiet", "Radiant", "Red", "Restless", "Royal", "Scarlet",
            "Shadow", "Shattered", "Silent", "Solar", "Starlit", "Storm", "Sunless", "Swift",
            "Twilight", "Umbral", "Verdant", "Violet", "Wandering", "White", "Wild", "Zephyr"
        ];
        string[] subjects =
        [
            "Aegis", "Anvil", "Arrow", "Beacon", "Blade", "Bulwark", "Citadel", "Comet",
            "Corsair", "Covenant", "Crown", "Dagger", "Eclipse", "Ember", "Envoy", "Falcon",
            "Fang", "Fire", "Forge", "Gale", "Gate", "Guardian", "Halo", "Hammer",
            "Harbinger", "Horizon", "Lance", "Mantle", "Mirage", "Nomad", "Oath", "Oracle",
            "Pathfinder", "Pilgrim", "Quasar", "Reach", "Reaver", "Reliquary", "Rift", "Saber",
            "Sentinel", "Seraph", "Shade", "Shard", "Spear", "Star", "Tempest", "Throne",
            "Torch", "Traveler", "Vanguard", "Veil", "Venture", "Vigil", "Voyager", "Warden",
            "Watcher", "Wave", "Whisper", "Wind", "Wing", "Wrath", "Zenith", "Pioneer"
        ];

        var names = new List<string>(AlienShipCorpusSize);
        foreach (var qualifier in qualifiers)
        {
            foreach (var subject in subjects)
            {
                names.Add(qualifier + " " + subject);
            }
        }

        return ValidateCorpus(names, AlienShipCorpusSize, "alien ship");
    }

    private static IReadOnlyList<string> BuildPortNames()
    {
        string[] roots =
        [
            "Ael", "Ar", "Bex", "Bra", "Cald", "Cer", "Damar", "Del",
            "Eris", "Fal", "Galen", "Har", "Ilyr", "Jax", "Kor", "Lyr",
            "Mav", "Ner", "Olan", "Prax", "Quel", "Ryn", "Sel", "Tal",
            "Ul", "Varen", "Wex", "Xan", "Yor", "Zel", "Aven", "Kyre"
        ];
        string[] vowels = ["a", "e", "i", "o", "u", "ae", "ia", "ou"];
        string[] endings =
        [
            "bar", "ca", "den", "fall", "gate", "ion", "kar", "lia",
            "mon", "nar", "ra", "ron", "sa", "tor", "via", "xis"
        ];
        string[] placeStarts =
        [
            "Ava", "Belo", "Cery", "Daro", "Elya", "Fero", "Gala", "Haro",
            "Iona", "Jexa", "Kela", "Lora", "Mira", "Naro", "Ovia", "Pela"
        ];
        string[] placeEnds = ["n", "r", "s", "th", "k", "m", "v", "l"];
        string[] descriptors =
        [
            "Anchorage", "Arcade", "Bastion", "Bazaar", "Crossing", "Depot",
            "Exchange", "Frontier", "Gateway", "Harbor", "Haven", "Junction",
            "Landing", "Market", "Nexus", "Outpost", "Passage", "Pavilion",
            "Reach", "Relay", "Reserve", "Station", "Terminus", "Tradepost",
            "Transit", "Union", "Vault", "Waypoint", "Wharf", "Yards",
            "Concourse", "Platform"
        ];

        var names = new List<string>(PortCorpusSize);
        foreach (var root in roots)
        {
            foreach (var vowel in vowels)
            {
                foreach (var ending in endings)
                {
                    names.Add(root + vowel + ending);
                }
            }
        }

        foreach (var start in placeStarts)
        {
            foreach (var end in placeEnds)
            {
                foreach (var descriptor in descriptors)
                {
                    names.Add(start + end + " " + descriptor);
                }
            }
        }

        return ValidateCorpus(names, PortCorpusSize, "port");
    }

    private static IReadOnlyList<string> ValidateCorpus(
        List<string> names,
        int expectedCount,
        string corpusName)
    {
        if (names.Count != expectedCount ||
            names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != expectedCount)
        {
            throw new InvalidOperationException(
                $"The OpenTW {corpusName} name corpus must contain {expectedCount:N0} unique names.");
        }

        return names.AsReadOnly();
    }

    private static string SelectFromRotation(
        IReadOnlyList<string> corpus,
        int universeSeed,
        string scope,
        long ordinal)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(
            universeSeed.ToString(CultureInfo.InvariantCulture) + "\n" + scope));
        var offset = BitConverter.ToUInt64(hash, 0) % (ulong)corpus.Count;
        var stride = (BitConverter.ToUInt64(hash, 8) | 1UL) % (ulong)corpus.Count;
        if (stride == 0)
        {
            stride = 1;
        }

        var index = (offset + unchecked((ulong)ordinal) * stride) % (ulong)corpus.Count;
        return corpus[(int)index];
    }
}
