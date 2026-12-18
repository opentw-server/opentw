using System.Globalization;
using OpenTW.Core.Output;

namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    private static TerminalOutput RenderPlanetSpec(PlanetClassDefinition entry)
    {
        var title = $"Planet Category #{entry.CategoryNumber}  {entry.DisplayName}";
        var output = new TerminalOutputBuilder()
            .AppendPreformattedText(new string(' ', Math.Max(0, (79 - title.Length) / 2)))
            .AppendAnsiSequence("\u001b[0;32m")
            .AppendPreformattedText("Planet Category #")
            .AppendAnsiSequence("\u001b[0;1;33m")
            .AppendPreformattedText(entry.CategoryNumber.ToString(CultureInfo.InvariantCulture))
            .AppendAnsiSequence("\u001b[0m")
            .AppendPreformattedText("  ")
            .AppendAnsiSequence("\u001b[0;35m")
            .AppendPreformattedText("Class ")
            .AppendAnsiSequence("\u001b[0;1;37;44m")
            .AppendPreformattedText(entry.ClassCode[..1])
            .AppendAnsiSequence("\u001b[0m")
            .AppendPreformattedText(entry.ClassCode[1..])
            .AppendAnsiSequence("\u001b[0;35m")
            .AppendPreformattedText(", ");
        AppendTwNameMarkup(output, entry.NameMarkup, entry.Name);
        output.AppendAnsiSequence("\u001b[0m").AppendPreformattedText("\r\n\r\n");
        if (!string.IsNullOrWhiteSpace(entry.Description))
        {
            output.AppendText(entry.Description.ReplaceLineEndings("\r\n").TrimEnd() + "\r\n\r\n");
        }
        output.AppendText(
            $"         Product Maximums: Ore  - {entry.MaximumFuelOre,10:N0} Cols - {entry.MaximumFuelOreColonists,10:N0} / 2\r\n" +
            $"                           Org  - {entry.MaximumOrganics,10:N0} Cols - {entry.MaximumOrganicsColonists,10:N0} / 2\r\n" +
            $"                           Eq   - {entry.MaximumEquipment,10:N0} Cols - {entry.MaximumEquipmentColonists,10:N0} / 2\r\n" +
            $"                           Figs - {entry.MaximumFighters,10:N0} Cols - {entry.FighterProductionRatio,7:N0}:1\r\n\r\n");
        AppendPlanetCitadelTable(output, entry);
        return output.ToOutput();
    }

    private static void AppendPlanetCitadelTable(TerminalOutputBuilder output, PlanetClassDefinition entry)
    {
        const string green = "\u001b[0;32m", cyan = "\u001b[0;1;36m", reset = "\u001b[0m";
        var upgrades = Enumerable.Range(1, 6)
            .Select(level => CreateCitadelUpgrade(level, entry.CitadelUpgradeDays[level - 1], entry)).ToArray();
        Border('\u250c', '\u252c', '\u2510');
        Row("Cit Building", Enumerable.Range(1, 6).Select(level => $"lvl {level}").ToArray(), "Col:Prod", heading: true);
        Border('\u251c', '\u253c', '\u2524');
        Row("Fuel Ore", upgrades.Select(upgrade => Number(upgrade.RequiredFuelOre)).ToArray(), Ratio(entry.FuelOreProductionRatio));
        Border('\u251c', '\u253c', '\u2524');
        Row("Organics", upgrades.Select(upgrade => Number(upgrade.RequiredOrganics)).ToArray(), Ratio(entry.OrganicsProductionRatio));
        Border('\u251c', '\u253c', '\u2524');
        Row("Equipment", upgrades.Select(upgrade => Number(upgrade.RequiredEquipment)).ToArray(), Ratio(entry.EquipmentProductionRatio));
        Border('\u251c', '\u253c', '\u2524');
        Row("Colonists", upgrades.Select(upgrade => Population(upgrade.RequiredColonists)).ToArray(), "");
        Border('\u251c', '\u253c', '\u2524');
        Row("Days", upgrades.Select(upgrade => Number(upgrade.BuildDays)).ToArray(), "");
        Border('\u251c', '\u2534', '\u2524');
        output.AppendAnsiSequence(green).AppendPreformattedText("\u2502");
        Footer("Citadel Interest Rate", entry.TreasuryDailyInterestPercent.ToString("0.0##", CultureInfo.InvariantCulture) + "%", 38);
        Footer("Restricted Starting Products", entry.RestrictedStartingProducts ? "Yes" : "No", 39);
        output.AppendAnsiSequence(green).AppendPreformattedText("\u2502\r\n" + "\u2514" + new string('\u2500', 77) + "\u2518")
            .AppendAnsiSequence(reset).AppendPreformattedText("\r\n");

        static string Number(long value)
        {
            var full = value.ToString("N0", CultureInfo.InvariantCulture);
            return full.Length <= 8 ? full : FormatCompactTableNumber(value);
        }
        static string Ratio(int? value) => value is null ? "N/A" : Number(value.Value) + ":1";
        static string Population(int colonists)
        {
            var groups = colonists / 1000m;
            var full = groups.ToString("#,##0.###", CultureInfo.InvariantCulture);
            return full.Length <= 8 ? full : FormatCompactTableNumber((long)Math.Ceiling(groups));
        }
        void Border(char first, char junction, char last)
        {
            output.AppendAnsiSequence(green).AppendPreformattedText(
                first + new string('\u2500', 14) + junction +
                string.Join(junction, Enumerable.Repeat(new string('\u2500', 8), 7)) + last + "\r\n");
        }
        void Row(string label, string[] levels, string ratio, bool heading = false)
        {
            output.AppendAnsiSequence(green).AppendPreformattedText("\u2502")
                .AppendAnsiSequence(cyan).AppendPreformattedText((" " + label).PadRight(14));
            foreach (var value in levels.Append(ratio))
            {
                var cell = heading ? value.PadLeft((8 + value.Length) / 2).PadRight(8) : value.PadLeft(8);
                output.AppendAnsiSequence(green).AppendPreformattedText("\u2502")
                    .AppendAnsiSequence(cyan).AppendPreformattedText(cell);
            }
            output.AppendAnsiSequence(green).AppendPreformattedText("\u2502\r\n");
        }
        void Footer(string label, string value, int width)
        {
            var padding = Math.Max(0, width - label.Length - value.Length - 2);
            output.AppendAnsiSequence(cyan).AppendPreformattedText(new string(' ', padding / 2) + label + "  ")
                .AppendAnsiSequence(green).AppendPreformattedText(value + new string(' ', padding - padding / 2));
        }
    }
}
