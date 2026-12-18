namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    public NumericInputRange? GetNumericInputRange(PlayerState player)
    {
        lock (_executionGate)
        {
            return GetNumericInputRangeCore(player);
        }
    }

    private NumericInputRange? GetNumericInputRangeCore(PlayerState player)
    {
        // Reject digits outside the reader range before echoing them.
        // These are reader bounds, not the caller's subsequent inventory checks.
        if (player.PromptMode == PromptMode.ComputerInterrogationRouteFrom ||
            player.PromptMode == PromptMode.ComputerInterrogation && player.PendingInterrogationStartSectorId is not null)
        {
            return new NumericInputRange(1, SectorCount);
        }
        long? maximum = player.PromptMode switch
        {
            PromptMode.Command or
            PromptMode.MoveDestination or
            PromptMode.EtherProbeDestination or
            PromptMode.ComputerCourseStartSector or
            PromptMode.ComputerCourseDestinationSector or
            PromptMode.ComputerAvoidSector or
            PromptMode.ComputerAvoidClearSector or
            PromptMode.ComputerInterSectorWarps or
            PromptMode.ComputerPortReportSector or
            PromptMode.NavPointSettingsSector => SectorCount,

            PromptMode.HostileFighterAttackQuantity or
            PromptMode.PortAttackQuantity => player.PendingDefenseAttackMaximumFighters ?? GetMaxFightersForAttack(player),
            PromptMode.PlayerAttackQuantity => player.PendingShipAttackMaximumFighters ?? GetMaxFightersForAttack(player),
            PromptMode.PlanetCombatAttackQuantity => player.PendingPlanetAssaultMaximumFighters ?? GetMaxFightersForAttack(player),
            PromptMode.PlanetaryAttackColonistQuantity => player.PendingColonistAttackMaximumFighters ?? player.Fighters,

            PromptMode.SectorFighterAction => SectorFighterInputMaximum(player),
            PromptMode.SectorFighterQuantity => SectorFighterInputMaximum(player),
            PromptMode.MineQuantity => MaxMinesPerSectorType,
            PromptMode.TerraColonistQuantity => player.PendingTerraColonistMaximumQuantity ?? (player.PendingTerraColonistTake
                ? Math.Min(TerraColonists, GetTerraTakeMaximum(player))
                : player.Colonists),
            PromptMode.PlanetProductQuantity when player.PendingPlanetProductTransfer is { } transfer
                => transfer.MaximumQuantity ?? GetPlanetProductTransferMax(player, transfer),
            PromptMode.PlanetColonistQuantity when player.PendingPlanetColonistTransfer is { } transfer
                => transfer.MaximumQuantity ?? GetPlanetColonistTransferMax(player, GetCurrentPlanetInventory(player), transfer),
            PromptMode.PlanetMilitaryQuantity when player.PendingPlanetFighterTransfer is { } transfer
                => transfer.MaximumQuantity ?? GetPlanetFighterTransferMax(player, GetCurrentPlanetInventory(player), transfer),
            PromptMode.PlanetPopulationLevel => GetPlanetColonistQuantity(
                GetCurrentPlanetInventory(player), player.PendingPlanetPopulationTarget ?? string.Empty),

            PromptMode.CitadelMilitaryReactionLevel or PromptMode.CitadelQCannonLevelAmount => 100,
            PromptMode.CitadelTreasuryAmount => player.PendingCitadelTreasuryTransfer?.MaximumAmount,
            PromptMode.CitadelShieldTransferToAmount or PromptMode.CitadelShieldTransferFromAmount
                => player.PendingCitadelShieldTransferMaximumAmount,
            PromptMode.CorporateCreditAmount => player.PendingCorporateCreditTransfer?.MaximumAmount,
            PromptMode.CorporateAssetAmount => player.PendingCorporateAssetTransfer?.MaximumAmount,
            PromptMode.CorporateJoinNumber => 50,
            PromptMode.ComputerSettingsSubspaceChannel => 60_000,

            PromptMode.PortQuantity => player.PendingPortTrade?.DefaultQuantity,
            // Offers use the field's ceiling, not the current balance or quote.
            PromptMode.PortOffer or PromptMode.PortPlanetaryTradeOffer => GameplayRuleSettings.MaximumInitialCredits,
            PromptMode.PortThieveryQuantity => GetEmptyCargoHolds(player),
            PromptMode.PortRobAmount => _sectors[player.CurrentSectorId].Port?.TreasuryCredits,
            PromptMode.PortPlanetaryTradeQuantity => player.PendingPlanetaryPortTrade?.DefaultQuantity,
            PromptMode.ShipyardCargoHolds => player.PendingRefitPurchase?.MaximumQuantity ?? Math.Max(0, player.MaxHolds - player.Holds),
            PromptMode.ShipyardFighters => player.PendingRefitPurchase?.MaximumQuantity ?? Math.Min(
                GetRemainingFighterCapacity(player),
                GetAffordableFighterQuantity(player, GetClassNineUnitPrices(player.CurrentSectorId).FighterUnitPrice)),
            PromptMode.ShipyardShields => player.PendingRefitPurchase?.MaximumQuantity ?? Math.Min(
                GetRemainingShieldCapacity(player),
                GetAffordableShieldQuantity(player, GetClassNineUnitPrices(player.CurrentSectorId).ShieldUnitPrice)),
            PromptMode.HardwareQuantity => player.PendingHardwarePurchase?.MaxQuantity,
            PromptMode.StarportUpgradeQuantity when player.PendingStarportConstruction is { Product: { } product } pending
                => pending.MaximumUpgradeUnits ?? GetStarportUpgradeMaxUnits(player, OpenTwFormulas.PortUpgradeProfiles[product]),
            PromptMode.StardockBankAmount or PromptMode.StardockBankTransferAmount
                => player.PendingBankAmountMaximum,
            PromptMode.FedPoliceBountyAmount => player.PendingFederalBountyMaximumCredits ?? player.Credits,
            PromptMode.TavernGrimyTraderBribeAmount => player.Credits,
            PromptMode.UndergroundContractAmount => player.PendingUndergroundContractMaximumCredits,

            // Registry selectors, CIM commands, names, and text use different
            // TWGS readers; do not apply a quantity mask to those prompts.
            _ => null
        };

        if (maximum is null)
            return null;

        long minimum = player.PromptMode switch
        {
            PromptMode.ComputerSettingsSubspaceChannel => -2,
            PromptMode.MoveDestination or
            PromptMode.ComputerCourseStartSector or
            PromptMode.ComputerCourseDestinationSector or
            PromptMode.ComputerPortReportSector or
            PromptMode.ComputerInterSectorWarps => 1,
            PromptMode.ComputerAvoidSector or PromptMode.ComputerAvoidClearSector or PromptMode.TerraColonistQuantity => -1,
            _ => 0
        };
        return new NumericInputRange(minimum, Math.Max(0, maximum.Value),
            _gameplayRules.InteractiveSubPromptsEnabled,
            player.PromptMode is PromptMode.SectorFighterAction or PromptMode.SectorFighterQuantity);
    }

    private long SectorFighterInputMaximum(PlayerState player)
    {
        var sector = _sectors[player.CurrentSectorId];
        var transfer = player.PendingFighterTransfer;
        if (transfer is null || transfer.UsesDesiredSectorCount)
            return Math.Min(int.MaxValue, player.Fighters + sector.Fighters);
        return transfer.MaximumQuantity ?? (transfer.Leaving ? player.Fighters : sector.Fighters);
    }
}
