namespace OpenTW.Core;

public sealed record RefitPriceSettings(
    long BaseHoldCost,
    int FighterUnitPrice,
    int ShieldUnitPrice,
    int ArmidMineUnitPrice = 1_000,
    int GenesisTorpedoUnitPrice = 20_000,
    int LimpetMineUnitPrice = 10_000,
    int BeaconUnitPrice = 100,
    int Type1TransWarpDrivePrice = 50_000,
    int Type2TransWarpDrivePrice = 80_000,
    int TransWarpUpgradePrice = 10_000,
    int PsychicProbePrice = 10_000,
    int PlanetScannerPrice = 30_000,
    int AtomicDetonatorUnitPrice = 15_000,
    int CorbomiteUnitPrice = 2_500,
    int EtherProbeUnitPrice = 3_000,
    int PhotonMissileUnitPrice = 40_000,
    int CloakingDeviceUnitPrice = 25_000,
    int MineDisruptorUnitPrice = 2_000,
    int HolographicScannerPrice = 25_000,
    int DensityScannerPrice = 2_000,
    int TavernAnnouncementPrice = 100,
    int LimpetRemovalPrice = 5_000,
    int ShipReregistrationPrice = 5_000,
    long PlanetTransportUnitPrice = 50_000,
    long PlanetTransportUpgradePrice = 25_000,
    bool UseDynamicClassZeroPrices = true)
{
    public static RefitPriceSettings Default { get; } = new(
        BaseHoldCost: 169,
        FighterUnitPrice: 227,
        ShieldUnitPrice: 122,
        ArmidMineUnitPrice: 1_000,
        GenesisTorpedoUnitPrice: 20_000,
        LimpetMineUnitPrice: 10_000,
        BeaconUnitPrice: 100,
        Type1TransWarpDrivePrice: 50_000,
        Type2TransWarpDrivePrice: 80_000,
        TransWarpUpgradePrice: 10_000,
        PsychicProbePrice: 10_000,
        PlanetScannerPrice: 30_000,
        AtomicDetonatorUnitPrice: 15_000,
        CorbomiteUnitPrice: 2_500,
        EtherProbeUnitPrice: 3_000,
        PhotonMissileUnitPrice: 40_000,
        CloakingDeviceUnitPrice: 25_000,
        MineDisruptorUnitPrice: 2_000,
        HolographicScannerPrice: 25_000,
        DensityScannerPrice: 2_000,
        TavernAnnouncementPrice: 100,
        LimpetRemovalPrice: 5_000,
        ShipReregistrationPrice: 5_000,
        PlanetTransportUnitPrice: 50_000,
        PlanetTransportUpgradePrice: 25_000);

    public void Validate()
    {
        if (BaseHoldCost <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BaseHoldCost),
                BaseHoldCost,
                "Base hold cost must be positive.");
        }

        if (FighterUnitPrice <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(FighterUnitPrice),
                FighterUnitPrice,
                "Fighter unit price must be positive.");
        }

        if (ShieldUnitPrice <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ShieldUnitPrice),
                ShieldUnitPrice,
                "Shield unit price must be positive.");
        }

        ValidateUnsignedShortPrice(ArmidMineUnitPrice, nameof(ArmidMineUnitPrice));
        ValidatePrice(GenesisTorpedoUnitPrice, nameof(GenesisTorpedoUnitPrice));
        ValidateUnsignedShortPrice(LimpetMineUnitPrice, nameof(LimpetMineUnitPrice));
        ValidateUnsignedShortPrice(BeaconUnitPrice, nameof(BeaconUnitPrice));
        ValidatePrice(Type1TransWarpDrivePrice, nameof(Type1TransWarpDrivePrice));
        ValidatePrice(Type2TransWarpDrivePrice, nameof(Type2TransWarpDrivePrice));
        ValidateUnsignedShortPrice(TransWarpUpgradePrice, nameof(TransWarpUpgradePrice));
        ValidateUnsignedShortPrice(PsychicProbePrice, nameof(PsychicProbePrice));
        ValidatePrice(PlanetScannerPrice, nameof(PlanetScannerPrice));
        ValidateUnsignedShortPrice(AtomicDetonatorUnitPrice, nameof(AtomicDetonatorUnitPrice));
        ValidateUnsignedShortPrice(CorbomiteUnitPrice, nameof(CorbomiteUnitPrice));
        ValidateUnsignedShortPrice(EtherProbeUnitPrice, nameof(EtherProbeUnitPrice));
        ValidatePrice(PhotonMissileUnitPrice, nameof(PhotonMissileUnitPrice));
        ValidateUnsignedShortPrice(CloakingDeviceUnitPrice, nameof(CloakingDeviceUnitPrice));
        ValidatePrice(MineDisruptorUnitPrice, nameof(MineDisruptorUnitPrice));
        ValidatePrice(HolographicScannerPrice, nameof(HolographicScannerPrice));
        ValidateUnsignedShortPrice(DensityScannerPrice, nameof(DensityScannerPrice));
        ValidateUnsignedShortPrice(TavernAnnouncementPrice, nameof(TavernAnnouncementPrice));
        ValidateUnsignedShortPrice(LimpetRemovalPrice, nameof(LimpetRemovalPrice));
        ValidateUnsignedShortPrice(ShipReregistrationPrice, nameof(ShipReregistrationPrice));
        ValidateLongPrice(PlanetTransportUnitPrice, nameof(PlanetTransportUnitPrice));
        ValidateLongPrice(PlanetTransportUpgradePrice, nameof(PlanetTransportUpgradePrice));
    }

    private static void ValidatePrice(int value, string parameterName)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value,
                "Hardware price must be non-negative.");
        }
    }

    private static void ValidateUnsignedShortPrice(int value, string parameterName)
    {
        if (value is < 0 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value,
                "Hardware price must be between 0 and 65,535 credits.");
        }
    }

    private static void ValidateLongPrice(long value, string parameterName)
    {
        if (value is < 0 or > uint.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value,
                "Hardware price must be between 0 and 4,294,967,295 credits.");
        }
    }
}

public sealed record RefitPriceOverrides(
    int? ArmidMineUnitPrice = null,
    int? GenesisTorpedoUnitPrice = null,
    int? LimpetMineUnitPrice = null,
    int? BeaconUnitPrice = null,
    int? Type1TransWarpDrivePrice = null,
    int? Type2TransWarpDrivePrice = null,
    int? TransWarpUpgradePrice = null,
    int? PsychicProbePrice = null,
    int? PlanetScannerPrice = null,
    int? AtomicDetonatorUnitPrice = null,
    int? CorbomiteUnitPrice = null,
    int? EtherProbeUnitPrice = null,
    int? PhotonMissileUnitPrice = null,
    int? CloakingDeviceUnitPrice = null,
    int? MineDisruptorUnitPrice = null,
    int? HolographicScannerPrice = null,
    int? DensityScannerPrice = null,
    int? TavernAnnouncementPrice = null,
    int? LimpetRemovalPrice = null,
    int? ShipReregistrationPrice = null,
    long? PlanetTransportUnitPrice = null,
    long? PlanetTransportUpgradePrice = null)
{
    public bool HasValues =>
        ArmidMineUnitPrice.HasValue ||
        GenesisTorpedoUnitPrice.HasValue ||
        LimpetMineUnitPrice.HasValue ||
        BeaconUnitPrice.HasValue ||
        Type1TransWarpDrivePrice.HasValue ||
        Type2TransWarpDrivePrice.HasValue ||
        TransWarpUpgradePrice.HasValue ||
        PsychicProbePrice.HasValue ||
        PlanetScannerPrice.HasValue ||
        AtomicDetonatorUnitPrice.HasValue ||
        CorbomiteUnitPrice.HasValue ||
        EtherProbeUnitPrice.HasValue ||
        PhotonMissileUnitPrice.HasValue ||
        CloakingDeviceUnitPrice.HasValue ||
        MineDisruptorUnitPrice.HasValue ||
        HolographicScannerPrice.HasValue ||
        DensityScannerPrice.HasValue ||
        TavernAnnouncementPrice.HasValue ||
        LimpetRemovalPrice.HasValue ||
        ShipReregistrationPrice.HasValue ||
        PlanetTransportUnitPrice.HasValue ||
        PlanetTransportUpgradePrice.HasValue;

    public RefitPriceSettings ApplyTo(RefitPriceSettings current)
    {
        ArgumentNullException.ThrowIfNull(current);
        var updated = current with
        {
            ArmidMineUnitPrice = ArmidMineUnitPrice ?? current.ArmidMineUnitPrice,
            GenesisTorpedoUnitPrice =
                GenesisTorpedoUnitPrice ?? current.GenesisTorpedoUnitPrice,
            LimpetMineUnitPrice = LimpetMineUnitPrice ?? current.LimpetMineUnitPrice,
            BeaconUnitPrice = BeaconUnitPrice ?? current.BeaconUnitPrice,
            Type1TransWarpDrivePrice =
                Type1TransWarpDrivePrice ?? current.Type1TransWarpDrivePrice,
            Type2TransWarpDrivePrice =
                Type2TransWarpDrivePrice ?? current.Type2TransWarpDrivePrice,
            TransWarpUpgradePrice = TransWarpUpgradePrice ?? current.TransWarpUpgradePrice,
            PsychicProbePrice = PsychicProbePrice ?? current.PsychicProbePrice,
            PlanetScannerPrice = PlanetScannerPrice ?? current.PlanetScannerPrice,
            AtomicDetonatorUnitPrice =
                AtomicDetonatorUnitPrice ?? current.AtomicDetonatorUnitPrice,
            CorbomiteUnitPrice = CorbomiteUnitPrice ?? current.CorbomiteUnitPrice,
            EtherProbeUnitPrice = EtherProbeUnitPrice ?? current.EtherProbeUnitPrice,
            PhotonMissileUnitPrice =
                PhotonMissileUnitPrice ?? current.PhotonMissileUnitPrice,
            CloakingDeviceUnitPrice =
                CloakingDeviceUnitPrice ?? current.CloakingDeviceUnitPrice,
            MineDisruptorUnitPrice =
                MineDisruptorUnitPrice ?? current.MineDisruptorUnitPrice,
            HolographicScannerPrice =
                HolographicScannerPrice ?? current.HolographicScannerPrice,
            DensityScannerPrice = DensityScannerPrice ?? current.DensityScannerPrice,
            TavernAnnouncementPrice =
                TavernAnnouncementPrice ?? current.TavernAnnouncementPrice,
            LimpetRemovalPrice = LimpetRemovalPrice ?? current.LimpetRemovalPrice,
            ShipReregistrationPrice =
                ShipReregistrationPrice ?? current.ShipReregistrationPrice,
            PlanetTransportUnitPrice =
                PlanetTransportUnitPrice ?? current.PlanetTransportUnitPrice,
            PlanetTransportUpgradePrice =
                PlanetTransportUpgradePrice ?? current.PlanetTransportUpgradePrice
        };
        updated.Validate();
        return updated;
    }
}
