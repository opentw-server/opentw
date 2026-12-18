using System.Globalization;

namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    private int _specialPortDefenseLevel = 1;

    private int NextPlayerPortMcic(char productDirection)
    {
        var buying = productDirection == 'B';
        if (_gameplayRules.PlayerPortMcicMode == PlayerPortMcicMode.Fixed)
            return buying ? _gameplayRules.PlayerPortFixedBuyingMcic : _gameplayRules.PlayerPortFixedSellingMcic;

        var minimum = buying ? _gameplayRules.PlayerPortBuyingMcicMinimum : _gameplayRules.PlayerPortSellingMcicMinimum;
        var maximum = buying ? _gameplayRules.PlayerPortBuyingMcicMaximum : _gameplayRules.PlayerPortSellingMcicMaximum;
        return minimum == maximum ? minimum : _randomNext(minimum, maximum + 1);
    }

    private static bool CanReadRemotePortReport(PlayerState player, Sector sector) =>
        player.ExploredSectorIds.Contains(sector.Id) &&
        (sector.Fighters <= 0 || IsControlledFighterOwner(sector, player));

    private static string RenderStarportCreationRequirements(PortCreationProfile profile)
    {
        var daily = GetStarportConstructionRequirements(profile.Class);
        return $"\r\nPort Class {profile.Class} will require {profile.Cost:N0} credits.\r\n" +
            "A Planet capable of producing the following per day:\r\n" +
            $"{daily.FuelOre} units of Ore/day for {profile.BuildTimeDays} days\r\n" +
            $"{daily.Organics} units of Organics/day for {profile.BuildTimeDays} days\r\n" +
            $"{daily.Equipment} units of Equipment/day for {profile.BuildTimeDays} days\r\n\r\n";
    }

    private static string FormatPortDefenseRating(long points) =>
        (points / 10m).ToString("#,0.#", CultureInfo.InvariantCulture);

    private static void RestoreZeroPortProduction(PortInfo port)
    {
        // A zero production field is restored to one before reporting.
        if (port.FuelOreMaximum == 0) port.FuelOreMaximum = 10;
        if (port.OrganicsMaximum == 0) port.OrganicsMaximum = 10;
        if (port.EquipmentMaximum == 0) port.EquipmentMaximum = 10;
    }

    private static void ApplyPortProductionCombatDamage(PortInfo port, long damage)
    {
        for (var index = 0; index < 3; index++)
        {
            var product = (PortProduct)index;
            var maximum = GetPortProductMaximum(port, product);
            var remaining = GetPortProductQuantity(port, FormatPortProduct(product));
            var selling = index < port.ProductPattern.Length && port.ProductPattern[index] == 'S';
            var stock = selling ? remaining : maximum - remaining;
            var productionLoss = port.Class is 0 or 9 ? maximum / 100 : damage / 3;
            var newMaximum = (int)Math.Max(0, maximum - productionLoss * 10L);
            var quantity = selling ? Math.Min(stock, newMaximum) : Math.Max(0, newMaximum - stock);
            switch (product)
            {
                case PortProduct.FuelOre: port.FuelOreMaximum = newMaximum; port.FuelOre = quantity; break;
                case PortProduct.Organics: port.OrganicsMaximum = newMaximum; port.Organics = quantity; break;
                case PortProduct.Equipment: port.EquipmentMaximum = newMaximum; port.Equipment = quantity; break;
            }
        }
    }
}
