const twaState = {
  fileName: "",
  summaryFileName: "",
  originalBytes: null,
  inflated: null,
  entries: [],
  entryMap: new Map(),
  summaryValues: {},
  catalogMode: "auto",
  selectedShipKey: "",
  selectedPlanetKey: "",
  selectedAlienKey: "",
  selectedPortId: 1,
  selectedSectorId: 1,
  selectedLiveShipId: 0,
  selectedLivePlanetId: 3,
  selectedCorpRecordId: 0,
  selectedPlayerStateKey: "TWUSER.DAT",
  playerStateRawOffset: 0,
  playerStateRawLength: 128,
  selectedRawKey: "",
  rawOffset: 0,
  rawLength: 64,
  twcfigRawOffset: 0,
  twcfigRawLength: 64,
  layoutProfile: null,
  dirty: false,
  toastTimer: null
};

const $ = id => document.getElementById(id);
const decoder = new TextDecoder("windows-1252");
const encoder = new TextEncoder();

function encodeSingleByteText(value, maxLength = Infinity) {
  const output = [];
  for (const char of String(value)) {
    if (output.length >= maxLength) break;
    const code = char.codePointAt(0);
    output.push(code <= 0xff ? code : 0x3f);
  }
  return Uint8Array.from(output);
}

const TWCFIG_NUMERIC = [
  ["capacities", "sector_count", "Sectors", 0x00, 2, 12, 65535],
  ["capacities", "max_users", "Max users", 0x02, 2, 1, 20000],
  ["capacities", "max_ships", "Max ships", 0x04, 2, 0, 65535],
  ["capacities", "max_ports", "Max ports", 0x06, 2, 0, 65535],
  ["capacities", "max_planets", "Max planets", 0x08, 2, 0, 65535],
  ["capacities", "sector_index_limit", "Sector index limit", 0x70, 2, 0, 65535],
  ["navigation", "max_course_length", "Max course length", 0x0e, 1, 0, 255],
  ["startup", "turns_per_day", "Turns per day", 0x0f, 2, 0, 65535],
  ["startup", "starting_fighters", "Starting fighters", 0x11, 2, 0, 65535],
  ["startup", "starting_holds", "Starting holds", 0x19, 1, 1, 255],
  ["npc_flags", "ferrengi_regeneration", "Ferrengi regeneration %", 0x1a, 1, 0, 100],
  ["planet_rules", "terra_regen_rate", "Terra regen rate", 0x1b, 2, 0, 65535],
  ["planet_rules", "planets_per_sector", "Planets per sector", 0x1d, 1, 1, 255],
  ["corporations", "max_corp_members", "Corp members", 0x1e, 1, 1, 255],
  ["timing", "time_limit_per_day", "Time limit per day (0=Unlim)", 0x1f, 2, 0, 65535],
  ["timing", "squatters_ships_per_second", "FedSpace overnight ship limit", 0x60, 1, 0, 255],
  ["combat", "photon_duration", "Photon duration", 0x61, 1, 0, 255],
  ["combat", "cloak_failure_rate", "Cloak failure %", 0x63, 1, 0, 100],
  ["navigation", "navhaz_clear_rate", "NavHaz clear %", 0x65, 1, 0, 100],
  ["tournament", "tournament_mode", "Tournament mode", 0x67, 2, 0, 1],
  ["tournament", "tournament_days_to_enter", "Tournament days to enter", 0x69, 2, 0, 65535],
  ["tournament", "tournament_max_destroyed", "Tournament maximum destructions", 0x6b, 2, 0, 255],
  ["planet_rules", "planetary_negotiation", "Trade/planet negotiation %", 0x6d, 1, 0, 100],
  ["ports", "port_regen_rate", "Port regen %", 0x6e, 1, 0, 255],
  ["crime", "busts_clear_days", "Busts clear days", 0x6f, 1, 0, 255],
  ["tavern", "tricron_champion_record", "Tri-Cron champion record", 0x8c, 2, 0, 65535],
  ["tavern", "tricron_high_score", "Tri-Cron high score", 0x94, 2, 0, 9990],
  ["special_sectors", "ferrengi_home_sector", "Ferrengi home sector", 0x96, 2, 1, 65535],
  ["special_sectors", "stardock_sector", "StarDock sector", 0x98, 2, 1, 65535],
  ["special_sectors", "class_0_port_2_sector", "Class 0 port 2", 0x9a, 2, 1, 65535],
  ["special_sectors", "class_0_port_3_sector", "Class 0 port 3", 0x9c, 2, 1, 65535],
  ["bubbles", "bubble_count", "Bubbles", 0xa6, 2, 0, 65535],
  ["bubbles", "bubble_min_links", "Bubble min links", 0xa8, 1, 0, 255],
  ["bubbles", "bubble_max_size", "Bubble max size", 0xa9, 2, 0, 65535],
  ["bubbles", "bubble_min_size", "Bubble min size", 0xab, 2, 0, 65535],
  ["ports", "built_port_density", "Built port density %", 0xae, 1, 0, 100],
  ["navigation", "one_way_warp_density", "One-way warp density %", 0xaf, 1, 0, 100],
  ["navigation", "two_way_warp_density", "Two-way warp density %", 0xb1, 1, 0, 200],
  ["ports", "max_product", "Max product", 0xbd, 2, 0, 65535],
  ["combat", "radiation_duration", "Radiation duration", 0xc1, 1, 0, 255],
  ["costs", "planet_transport_upgrade_cost", "Planet xport upgrade", 0xc2, 4, 0, 4294967295],
  ["costs", "planet_transport_cost", "Planet xport", 0xc6, 4, 0, 4294967295],
  ["costs", "tavern_announcement_cost", "Tavern announcement", 0xca, 2, 0, 65535],
  ["costs", "limpet_removal_cost", "Limpet removal", 0xcc, 2, 0, 65535],
  ["costs", "ship_reregistry_cost", "Ship reregistry", 0xce, 2, 0, 65535],
  ["costs", "genesis_torpedo_cost", "Genesis torpedo", 0xd0, 4, 0, 4294967295],
  ["costs", "armid_mine_cost", "Armid mine", 0xd4, 2, 0, 65535],
  ["costs", "limpet_mine_cost", "Limpet mine", 0xd6, 2, 0, 65535],
  ["costs", "beacon_cost", "Beacon", 0xd8, 2, 0, 65535],
  ["costs", "twarp_i_drive_cost", "TWarp I drive", 0xda, 4, 0, 4294967295],
  ["costs", "twarp_ii_drive_cost", "TWarp II drive", 0xde, 4, 0, 4294967295],
  ["costs", "twarp_upgrade_cost", "TWarp upgrade", 0xe2, 2, 0, 65535],
  ["costs", "psychic_probe_cost", "Psychic probe", 0xe4, 2, 0, 65535],
  ["costs", "planet_scanner_cost", "Planet scanner", 0xe6, 4, 0, 4294967295],
  ["costs", "atomic_detonator_cost", "Atomic detonator", 0xea, 2, 0, 65535],
  ["costs", "corbomite_cost", "Corbomite", 0xec, 2, 0, 65535],
  ["costs", "ether_probe_cost", "Ether probe", 0xee, 2, 0, 65535],
  ["costs", "photon_missile_cost", "Photon missile", 0xf0, 4, 0, 4294967295],
  ["costs", "cloaking_device_cost", "Cloaking device", 0xf4, 2, 0, 65535],
  ["costs", "mine_disruptor_cost", "Mine disruptor", 0xf6, 4, 0, 4294967295],
  ["costs", "holographic_scanner_cost", "Holo scanner", 0xfa, 4, 0, 4294967295],
  ["costs", "density_scanner_cost", "Density scanner", 0xfe, 2, 0, 65535],
  ["planet_rules", "terra_max_colonists", "Terra max colonists", 0x100, 4, 0, 4294967295],
  ["ports", "port_regen_max", "Port regen max %", 0x104, 1, 0, 100],
  ["bubbles", "bubble_max_links", "Bubble max links", 0x107, 1, 0, 255],
  ["bubbles", "bubble_min_tunnel_depth", "Min tunnel depth", 0x108, 1, 0, 255],
  ["bubbles", "bubble_max_tunnel_depth", "Max tunnel depth", 0x109, 1, 0, 255],
  ["timing", "turn_accumulation_extra_days", "Turn accumulation extra days", 0x10b, 2, 0, 30],
  ["timing", "inactive_trader_deletion_days", "Inactive trader deletion days", 0x10d, 1, 1, 255],
  ["timing", "inactivity_timeout_seconds", "Inactivity timeout seconds", 0x2c9, 2, 120, 14400],
  ["reports", "high_score_update_mode", "High score update mode", 0x269, 1, 0, 3],
  ["reports", "entry_log_blackout", "Entry log blackout", 0x26a, 1, 0, 3],
  ["reports", "rankings_update_mode", "Rankings update mode", 0x2cf, 1, 0, 3],
  ["reports", "high_score_display_type", "High score display type", 0x2d0, 1, 0, 1],
  ["reports", "rankings_display_type", "Rankings display type", 0x2d1, 1, 0, 1],
  ["reports", "game_log_blackout", "Game log blackout", 0x2d2, 1, 0, 3],
  ["startup", "startup_asset_dropoff_deaths", "Startup asset dropoff deaths (0=Off)", 0x2cc, 1, 0, 100],
  ["combat", "capture_fail_percent", "Capture failure %", 0x112, 1, 0, 100],
  ["combat", "podless_capture_policy", "Podless capture policy", 0x113, 1, 0, 2],
  ["tournament", "tournament_lockout_mode", "Tournament lockout mode", 0x2d4, 1, 0, 2],
  ["economy", "alien_ship_depreciation_percent", "Alien ship depreciation percentage", 0x2d5, 1, 0, 200]
];

const TWCFIG_TEXT = [
  ["general", "underground_password", "Underground password", 0x72, 25, "text"]
];

const TWCFIG_SPECIAL_NUMERIC = [
  ["startup", "starting_credits", "Starting credits", 0x13, 6, 0, 999999999999999, "real48"],
  ["tavern", "tricron_jackpot", "Tri-Cron jackpot", 0x8e, 6, 0, 999999999999999, "real48"],
  ["banking", "maximum_bank_credits", "Maximum bank credits", 0x114, 8, 1, 999999999999999, "float64Default500000"]
];

const TWCFIG_FACTORS = [
  ["crime", "steal_factor", "Steal factor %", 0xbb, 1, 0, 100, 30],
  ["crime", "rob_factor", "Rob factor %", 0xbc, 1, 0, 100, 30]
];

const TWCFIG_BITS = [
  ["npc_flags", "internal_aliens", "Internal aliens", 0x0a, 1, false],
  ["mode_flags", "gold_mode", "Gold mode", 0x0a, 2, false],
  ["npc_flags", "internal_ferrengi", "Internal Ferrengi", 0x0a, 3, false],
  ["mode_flags", "closed_game", "Closed game", 0x0a, 4, false],
  ["navigation", "display_stardock", "Display StarDock in NavPoints", 0x0a, 5, false],
  ["combat", "multiple_photons", "Multiple photons", 0x0a, 7, false],
  ["startup", "new_player_planets", "New player planets", 0x0b, 0, false],
  ["npc_flags", "invincible_ferrengal", "Invincible Ferrengal", 0x0b, 1, false],
  ["mode_flags", "mbbs_mode", "MBBS compatibility", 0x0b, 2, false],
  ["combat", "mbbs_combat", "MBBS combat penalties", 0x0b, 3, false],
  ["crime", "steal_delay", "Steal delay", 0x0b, 4, true],
  ["death", "death_delay", "Death delay", 0x0b, 5, true],
  ["mode_flags", "show_whos_online", "Show who's online", 0x0b, 6, true],
  ["combat", "fedsafe_photons", "FedSafe photons", 0x0b, 7, false],
  ["combat", "photons_disable_players", "Photons disable players", 0x0c, 3, true],
  ["prompts", "interactive_sub_prompts", "Interactive sub-prompts", 0x0c, 0, false],
  ["identity", "allow_aliases", "Allow aliases", 0x0c, 1, false],
  ["npc_flags", "alien_sleep_when_empty", "Alien sleep while empty", 0x0c, 2, false],
  ["crime", "allow_mbbs_megarob_bug", "Allow MBBS MegaRob bug", 0x0c, 4, true],
  ["content", "filter_mature_content", "Filter mature content", 0x0c, 5, false]
];

const GAMESTAT_TWCFIG_MAP = [
  ["Bigbang Settings", "MBBS Compatibility", "mbbs_mode", "bool"],
  ["General Info", "Internal Aliens", "internal_aliens", "bool"],
  ["General Info", "Internal Ferrengi", "internal_ferrengi", "bool"],
  ["General Info", "Closed Game", "closed_game", "bool"],
  ["General Info", "Turn Base", "turns_per_day", "numeric"],
  ["Startup", "Initial Credits", "starting_credits", "real48"],
  ["Startup", "Initial Fighters", "starting_fighters", "numeric"],
  ["Startup", "Initial Holds", "starting_holds", "numeric"],
  ["Startup", "New Player Planets", "new_player_planets", "bool"],
  ["Settings", "Startup Asset Dropoff", "startup_asset_dropoff_deaths", "numeric"],
  ["Settings", "Show Whos Online", "show_whos_online", "bool"],
  ["Settings", "Alien Ship Depreciation", "alien_ship_depreciation_percent", "numeric"],
  ["Settings", "Filter Mature Content", "filter_mature_content", "bool"],
  ["Settings", "Days Til Deletion", "inactive_trader_deletion_days", "numeric"],
  ["General Info", "Inactive Time", "inactivity_timeout_seconds", "numeric"],
  ["Settings", "Interactive Sub-prompts", "interactive_sub_prompts", "bool"],
  ["Settings", "Allow Aliases", "allow_aliases", "bool"],
  ["Settings", "Alien Sleep Mode", "alien_sleep_when_empty", "alienSleepMode"],
  ["Settings", "Max Planet Sector", "planets_per_sector", "numeric"],
  ["Settings", "Max Corp Members", "max_corp_members", "numeric"],
  ["Settings", "Max Bank Credits", "maximum_bank_credits", "float64Default500000"],
  ["Settings", "Photon Missile Duration", "photon_duration", "numeric"],
  ["Settings", "FedSpace Photons", "fedsafe_photons", "bool"],
  ["Settings", "Cloak Fail Percent", "cloak_failure_rate", "numeric"],
  ["Settings", "Trade Percent", "planetary_negotiation", "numeric"],
  ["Settings", "Production Rate", "port_regen_rate", "numeric"],
  ["Settings", "Max Production Regen", "port_regen_max", "numeric"],
  ["Settings", "Multiple Photons", "multiple_photons", "bool"],
  ["Settings", "Photons Disable Players", "photons_disable_players", "bool"],
  ["Settings", "Clear Bust Days", "busts_clear_days", "numeric"],
  ["Settings", "Steal Factor", "steal_factor", "factor30"],
  ["Settings", "Rob Factor", "rob_factor", "factor30"],
  ["Settings", "Port Production Max", "max_product", "numeric"],
  ["Settings", "Radiation Lifetime", "radiation_duration", "numeric"],
  ["Settings", "Invincible Ferengal", "invincible_ferrengal", "bool"],
  ["Settings", "MBBS Combat", "mbbs_combat", "bool"],
  ["Settings", "Allow MBBS MegaRob Bug", "allow_mbbs_megarob_bug", "bool"],
  ["Settings", "Death Delay", "death_delay", "bool"],
  ["Settings", "Max Terra Colonists", "terra_max_colonists", "numeric"],
  ["Settings", "Capture Fail Percent", "capture_fail_percent", "numeric"],
  ["Settings", "Podless Captures", "podless_capture_policy", "podlessCapturePolicy"],
  ["Settings", "Turn Accumulation Days", "turn_accumulation_extra_days", "turnAccumulationDays"],
  ["Reports", "High Score Mode", "high_score_update_mode", "reportUpdateMode"],
  ["Reports", "High Score Type", "high_score_display_type", "highScoreDisplayType"],
  ["Reports", "Rankings Mode", "rankings_update_mode", "reportUpdateMode"],
  ["Reports", "Rankings Type", "rankings_display_type", "rankingsDisplayType"],
  ["Reports", "Entry Log Blackout", "entry_log_blackout", "logBlackoutMode"],
  ["Reports", "Game Log Blackout", "game_log_blackout", "logBlackoutMode"],
  ["Costs", "Tavern Announcement", "tavern_announcement_cost", "numeric"],
  ["Costs", "Limpet Removal", "limpet_removal_cost", "numeric"],
  ["Costs", "Reregister Ship", "ship_reregistry_cost", "numeric"],
  ["Costs", "Citadel Transport Unit", "planet_transport_cost", "numeric"],
  ["Costs", "Citadel Transport Upgrade", "planet_transport_upgrade_cost", "numeric"],
  ["Costs", "Genesis Torpedo", "genesis_torpedo_cost", "numeric"],
  ["Costs", "Armid Mine", "armid_mine_cost", "numeric"],
  ["Costs", "Limpet Mine", "limpet_mine_cost", "numeric"],
  ["Costs", "Beacon", "beacon_cost", "numeric"],
  ["Costs", "Type I TWarp", "twarp_i_drive_cost", "numeric"],
  ["Costs", "Type II TWarp", "twarp_ii_drive_cost", "numeric"],
  ["Costs", "TWarp Upgrade", "twarp_upgrade_cost", "numeric"],
  ["Costs", "Psychic Probe", "psychic_probe_cost", "numeric"],
  ["Costs", "Planet Scanner", "planet_scanner_cost", "numeric"],
  ["Costs", "Atomic Detonator", "atomic_detonator_cost", "numeric"],
  ["Costs", "Corbomite", "corbomite_cost", "numeric"],
  ["Costs", "Ether Probe", "ether_probe_cost", "numeric"],
  ["Costs", "Photon Missile", "photon_missile_cost", "numeric"],
  ["Costs", "Cloaking Device", "cloaking_device_cost", "numeric"],
  ["Costs", "Mine Disruptor", "mine_disruptor_cost", "numeric"],
  ["Costs", "Holographic Scanner", "holographic_scanner_cost", "numeric"],
  ["Costs", "Density Scanner", "density_scanner_cost", "numeric"],
  ["Universe", "Sectors", "sector_count", "numeric"],
  ["Universe", "Users", "max_users", "numeric"],
  ["Universe", "Ships", "max_ships", "numeric"],
  ["Tournament", "Tournament Mode", "tournament_mode", "numeric"],
  ["Tournament", "Days To Enter", "tournament_days_to_enter", "numeric"],
  ["Tournament", "Lockout Mode", "tournament_lockout_mode", "tournamentLockoutMode"],
  ["Tournament", "Max Times Blown Up", "tournament_max_destroyed", "numeric"],
  ["Universe", "Ports", "max_ports", "numeric"],
  ["Universe", "Planets", "max_planets", "numeric"],
  ["Universe", "Ferrengi Home Base", "ferrengi_home_sector", "numeric"],
  ["Universe", "StarDock Sector", "stardock_sector", "numeric"],
  ["Universe", "Second Port Zero Location", "class_0_port_2_sector", "numeric"],
  ["Universe", "Third Port Zero Location", "class_0_port_3_sector", "numeric"],
  ["Universe", "Max Course Length", "max_course_length", "numeric"]
];

const SUMMARY_REPORT_FIELDS = [
  ["mode_flags", "gold_mode", "Gold mode", "bool"],
  ["mode_flags", "closed_game", "Closed game", "bool"],
  ["startup", "starting_credits", "Starting credits", "credits"],
  ["startup", "turn_bank_days", "Turn bank", "days"],
  ["timing", "time_penalty_minutes", "Time penalty", "minutes/logon"],
  ["timing", "fighter_lock_decay", "Fighter lock decay", "seconds"],
  ["runtime", "game_age_days", "Game age", "days"],
  ["runtime", "times_class0_9_blown", "Class 0/9 blown", "count"],
  ["crime", "steal_from_buy", "Steal from buy", "bool"],
  ["crime", "steal_factor", "Steal factor", "percent"],
  ["crime", "rob_factor", "Rob factor", "percent"]
];

const SUMMARY_NUMERIC_PATTERNS = [
  ["game_age_days", /Age of Game:\s*([0-9,]+)/i],
  ["sector_count", /\bSectors:\s*([0-9,]+)/i],
  ["max_users", /Max users:\s*([0-9,]+)/i],
  ["max_ships", /Max ships:\s*([0-9,]+)/i],
  ["max_ports", /Max ports:\s*([0-9,]+)/i],
  ["max_planets", /Max planets:\s*([0-9,]+)/i],
  ["turns_per_day", /Turns per day:\s*([0-9,]+)/i],
  ["turn_bank_days", /Turn bank:\s*([0-9,]+)/i],
  ["time_limit_per_day", /Time limit per day:\s*(Unlim|[0-9,]+)\s*min/i],
  ["time_penalty_minutes", /Time penalty:\s*([0-9,]+)\s*min\/logon/i],
  ["starting_credits", /Starting credits:\s*([0-9,]+)cr/i],
  ["starting_fighters", /Starting figs:\s*([0-9,]+)/i],
  ["starting_holds", /Starting holds:\s*([0-9,]+)/i],
  ["times_class0_9_blown", /Times Class0\/9 Blown:\s*([0-9,]+)/i],
  ["terra_regen_rate", /Terra regen rate:\s*([0-9,]+)/i],
  ["planets_per_sector", /Planets per sector:\s*([0-9,]+)/i],
  ["max_corp_members", /Corp size:\s*([0-9,]+)/i],
  ["squatters_ships_per_second", /Squatters:\s*([0-9,]+)/i],
  ["photon_duration", /Photon duration:\s*([0-9,]+)s/i],
  ["cloak_failure_rate", /Cloak failure rate:\s*([0-9,]+)%/i],
  ["navhaz_clear_rate", /NavHaz clear rate:\s*([0-9,]+)%/i],
  ["planetary_negotiation", /Planetary nego:\s*([0-9,]+)%/i],
  ["port_regen_rate", /Port regen:\s*([0-9,]+)%/i],
  ["busts_clear_days", /Busts clear every:\s*([0-9,]+)/i],
  ["bubble_count", /Bubbles:\s*([0-9,]+)/i],
  ["bubble_min_links", /Min links:\s*([0-9,]+)/i],
  ["bubble_max_links", /Max links:\s*([0-9,]+)/i],
  ["bubble_min_size", /Min size:\s*([0-9,]+)/i],
  ["bubble_max_size", /Max size:\s*([0-9,]+)/i],
  ["bubble_min_tunnel_depth", /Min tunnel depth:\s*([0-9,]+)/i],
  ["bubble_max_tunnel_depth", /Max tunnel depth:\s*([0-9,]+)/i],
  ["built_port_density", /Built port density:\s*([0-9,]+)%/i],
  ["one_way_warp_density", /One-way warp density:\s*([0-9,]+)%/i],
  ["two_way_warp_density", /Two-way warp density:\s*([0-9,]+)%/i],
  ["fighter_lock_decay", /Fighter lock decay:\s*([0-9,]+)s/i],
  ["max_product", /Max product:\s*([0-9,]+)/i],
  ["radiation_duration", /Radiation duration:\s*([0-9,]+)/i],
  ["planet_transport_upgrade_cost", /Plnt xport upg cost:\s*([0-9,]+)/i],
  ["planet_transport_cost", /Planet xport cost:\s*([0-9,]+)/i],
  ["tavern_announcement_cost", /Tavern announcement cost:\s*([0-9,]+)/i],
  ["limpet_removal_cost", /Limpet removal cost:\s*([0-9,]+)/i],
  ["ship_reregistry_cost", /Ship reregistry cost:\s*([0-9,]+)/i],
  ["genesis_torpedo_cost", /Genesis torp cost:\s*([0-9,]+)/i],
  ["armid_mine_cost", /Armid mine cost:\s*([0-9,]+)/i],
  ["limpet_mine_cost", /Limpet mine cost:\s*([0-9,]+)/i],
  ["beacon_cost", /Beacon cost:\s*([0-9,]+)/i],
  ["twarp_i_drive_cost", /TWarp I drive cost:\s*([0-9,]+)/i],
  ["twarp_ii_drive_cost", /TWarp II drive cost:\s*([0-9,]+)/i],
  ["twarp_upgrade_cost", /Twarp upgrade cost:\s*([0-9,]+)/i],
  ["psychic_probe_cost", /Psychic probe cost:\s*([0-9,]+)/i],
  ["planet_scanner_cost", /Planet scanner cost:\s*([0-9,]+)/i],
  ["atomic_detonator_cost", /Atomic det cost:\s*([0-9,]+)/i],
  ["corbomite_cost", /Corbomite cost:\s*([0-9,]+)/i],
  ["ether_probe_cost", /Ether probe cost:\s*([0-9,]+)/i],
  ["photon_missile_cost", /Photon cost:\s*([0-9,]+)/i],
  ["cloaking_device_cost", /Cloak cost:\s*([0-9,]+)/i],
  ["mine_disruptor_cost", /Mine disruptor cost:\s*([0-9,]+)/i],
  ["holographic_scanner_cost", /Holo scanner cost:\s*([0-9,]+)/i],
  ["density_scanner_cost", /Density scanner cost:\s*([0-9,]+)/i],
  ["terra_max_colonists", /Terra max colos:\s*([0-9,]+)/i],
  ["port_regen_max", /Port regen max:\s*([0-9,]+)%/i],
  ["steal_factor", /Steal Factor:\s*([0-9,]+)%/i],
  ["rob_factor", /Rob factor:\s*([0-9,]+)%/i]
];

const SUMMARY_BOOL_PATTERNS = [
  ["closed_game", /Closed game\?\s*(true|false)/i],
  ["internal_aliens", /Internal aliens\?\s*(true|false)/i],
  ["internal_ferrengi", /Internal Ferrengi\?\s*(true|false)/i],
  ["gold_mode", /Gold mode\?\s*(true|false)/i],
  ["multiple_photons", /Multi photons\?\s*(true|false)/i],
  ["new_player_planets", /New player planets\?\s*(true|false)/i],
  ["mbbs_mode", /MBBS mode\?\s*(true|false)/i],
  ["steal_from_buy", /Steal from buy\?\s*(true|false)/i],
  ["steal_delay", /Steal delay\?\s*(true|false)/i],
  ["death_delay", /Death delay\?\s*(true|false)/i],
  ["fedsafe_photons", /Fedsafe Photons\?\s*(true|false)/i]
];

const UNTRUSTED_SUMMARY_KEYS = new Map([
  [
    "twarp_upgrade_cost",
    "confirmed from clean fixtures and corpus checks as a companion TXT/report discrepancy; keep the TWCFIG.DAT value"
  ]
]);

const GAMESTAT_NUMERIC_LIMITS = new Map([
  ["Version\0Major Version", [0, 255]],
  ["Version\0Minor Version", [0, 255]],
  ["Bigbang Settings\0Random Factor", [0, 4294967295]],
  ["General Info\0Game Age", [0, 65535]],
  ["General Info\0Turn Base", [0, 65535]],
  ["General Info\0Inactive Time", [0, 65535]],
  ["Startup\0Initial Fighters", [0, 65535]],
  ["Startup\0Initial Credits", [0, 4294967295]],
  ["Startup\0Initial Holds", [1, 255]],
  ["Settings\0Days Til Deletion", [0, 65535]],
  ["Settings\0Colonist Regen Rate", [0, 65535]],
  ["Settings\0Max Planet Sector", [1, 255]],
  ["Settings\0Max Corp Members", [1, 255]],
  ["Settings\0FedSpace Ship Limit", [0, 255]],
  ["Settings\0Photon Missile Duration", [0, 255]],
  ["Settings\0Cloak Fail Percent", [0, 100]],
  ["Settings\0Debris Loss Percent", [0, 100]],
  ["Settings\0Trade Percent", [0, 65535]],
  ["Settings\0Production Rate", [0, 255]],
  ["Settings\0Max Production Regen", [0, 100]],
  ["Settings\0Clear Bust Days", [0, 255]],
  ["Settings\0Steal Factor", [0, 65535]],
  ["Settings\0Rob Factor", [0, 65535]],
  ["Settings\0Port Production Max", [0, 65535]],
  ["Settings\0Radiation Lifetime", [0, 255]],
  ["Settings\0Fighter Lock Decay", [0, 65535]],
  ["Settings\0Max Terra Colonists", [0, 4294967295]],
  ["Settings\0Turn Accumulation Days", [0, 255]],
  ["Settings\0Capture Fail Percent", [0, 100]],
  ["Settings\0Max Bank Credits", [0, 4294967295]],
  ["Emulation\0Latency", [0, 65535]],
  ["Costs\0Tavern Announcement", [0, 65535]],
  ["Costs\0Limpet Removal", [0, 65535]],
  ["Costs\0Reregister Ship", [0, 65535]],
  ["Costs\0Citadel Transport Unit", [0, 4294967295]],
  ["Costs\0Citadel Transport Upgrade", [0, 4294967295]],
  ["Costs\0Genesis Torpedo", [0, 4294967295]],
  ["Costs\0Armid Mine", [0, 65535]],
  ["Costs\0Limpet Mine", [0, 65535]],
  ["Costs\0Beacon", [0, 65535]],
  ["Costs\0Type I TWarp", [0, 4294967295]],
  ["Costs\0Type II TWarp", [0, 4294967295]],
  ["Costs\0TWarp Upgrade", [0, 65535]],
  ["Costs\0Psychic Probe", [0, 65535]],
  ["Costs\0Planet Scanner", [0, 4294967295]],
  ["Costs\0Atomic Detonator", [0, 65535]],
  ["Costs\0Corbomite", [0, 65535]],
  ["Costs\0Ether Probe", [0, 65535]],
  ["Costs\0Photon Missile", [0, 4294967295]],
  ["Costs\0Cloaking Device", [0, 65535]],
  ["Costs\0Mine Disruptor", [0, 4294967295]],
  ["Costs\0Holographic Scanner", [0, 4294967295]],
  ["Costs\0Density Scanner", [0, 65535]],
  ["Universe\0Sectors", [12, 65535]],
  ["Universe\0Users", [1, 20000]],
  ["Universe\0Aliens", [0, 65535]],
  ["Universe\0Ships", [0, 65535]],
  ["Universe\0Ports", [0, 65535]],
  ["Universe\0Planets", [0, 65535]],
  ["Universe\0Ferrengi Home Base", [1, 65535]],
  ["Universe\0StarDock Sector", [1, 65535]],
  ["Universe\0Second Port Zero Location", [1, 65535]],
  ["Universe\0Third Port Zero Location", [1, 65535]],
  ["Universe\0Max Course Length", [1, 255]],
  ["Tournament\0Tournament Mode", [0, 255]],
  ["Tournament\0Days To Enter", [0, 65535]]
]);

const SHIP_CATALOG_NUMERIC = [
  ["economy", "hold_value", "Hold value", 0x11a, 4, 0, 4294967295, 1],
  ["economy", "drive_value", "Drive value", 0x11e, 4, 0, 4294967295, 1],
  ["economy", "comp_value", "Computer value", 0x122, 4, 0, 4294967295, 1],
  ["economy", "hull_value", "Hull value", 0x126, 4, 0, 4294967295, 1],
  ["capacity", "max_holds", "Max holds", 0x12a, 1, 0, 255, 1],
  ["capacity", "start_holds", "Start holds", 0x12b, 1, 0, 255, 1],
  ["movement", "turns_per_warp", "Turns/warp", 0x12c, 1, 0, 255, 1],
  ["combat", "max_figs", "Max fighters", 0x12d, 4, 0, 4294967295, 1],
  ["combat", "max_shields", "Max shields", 0x131, 4, 0, 4294967295, 1],
  ["combat", "off_odds", "Off odds", 0x135, 1, 0, 25.5, 10],
  ["combat", "def_odds", "Def odds", 0x136, 1, 0, 25.5, 10],
  ["equipment", "mines", "Mines", 0x137, 1, 0, 255, 1],
  ["equipment", "beacons", "Beacons", 0x138, 2, 0, 65535, 1],
  ["equipment", "gen_torps", "Genesis torps", 0x13a, 1, 0, 255, 1],
  ["equipment", "cloaks", "Cloaks", 0x13b, 1, 0, 255, 1],
  ["equipment", "atomic_dets", "Atomic dets", 0x13c, 1, 0, 255, 1],
  ["equipment", "corbomite", "Corbomite", 0x13d, 2, 0, 65535, 1],
  ["equipment", "etherprobes", "Ether probes", 0x13f, 2, 0, 65535, 1],
  ["equipment", "mine_disrpt", "Mine disruptors", 0x141, 2, 0, 65535, 1],
  ["equipment", "photon_miss", "Photon missiles", 0x147, 1, 0, 255, 1],
  ["combat", "figs_per_wave", "Figs/wave", 0x148, 4, 0, 4294967295, 1],
  ["movement", "xport_range", "XPort range", 0x14c, 1, 0, 255, 1],
  ["availability", "xp_needed", "XP needed", 0x14d, 4, 0, 4294967295, 1]
];

const SHIP_CATALOG_BITS = [
  ["availability", "active", "Active", 0x03, 0, false],
  ["scanner_flags", "density_scan", "Density scanner", 0x143, 0, false],
  ["scanner_flags", "holo_scan", "Holo scanner", 0x143, 1, false],
  ["movement_flags", "transwarp", "TransWarp", 0x143, 2, false],
  ["scanner_flags", "planet_scan", "Planet scanner", 0x143, 3, false],
  ["combat_flags", "interdictor", "Interdictor", 0x143, 4, false],
  ["scanner_flags", "combat_scan", "Combat scanner", 0x143, 5, false],
  ["capability_flags", "can_land", "Can land", 0x145, 0, true],
  ["capability_flags", "has_pod", "Has pod", 0x145, 1, true],
  ["combat_flags", "guardian", "Guardian", 0x145, 2, false],
  ["availability", "exchangable", "Exchangeable", 0x145, 3, true],
  ["availability", "req_commish", "Requires commission", 0x145, 4, false],
  ["availability", "req_corp", "Requires corp", 0x146, 0, false],
  ["availability", "req_ceo", "Requires CEO", 0x146, 1, false],
  ["capability_flags", "is_pod", "Is pod", 0x146, 2, false],
  ["movement_flags", "fusion_drive", "Fusion drive", 0x146, 3, false],
  ["availability", "functional", "Functional", 0x146, 4, true],
  ["availability", "unique", "Unique", 0x146, 5, false],
  ["availability", "available", "Available", 0x159, 0, false]
];

const PLANET_CATALOG_NUMERIC = [
  ["capacity", "max_figs", "Max fighters", 0x09d, 4, 0, 4294967295, 1],
  ["capacity", "max_shields", "Max shields", 0x0a1, 4, 0, 4294967295, 1],
  ["colonists", "max_ore_colos", "Max ore colonists", 0x0a5, 4, 0, 4294967295, 1],
  ["colonists", "max_org_colos", "Max organics colonists", 0x0a9, 4, 0, 4294967295, 1],
  ["colonists", "max_equ_colos", "Max equipment colonists", 0x0ad, 4, 0, 4294967295, 1],
  ["inventory", "max_ore_inv", "Max ore inventory", 0x0b1, 4, 0, 4294967295, 1],
  ["inventory", "max_org_inv", "Max organics inventory", 0x0b5, 4, 0, 4294967295, 1],
  ["inventory", "max_equ_inv", "Max equipment inventory", 0x0b9, 4, 0, 4294967295, 1],
  ["startup", "start_ore", "Start ore", 0x0bd, 4, 0, 4294967295, 1],
  ["startup", "start_org", "Start organics", 0x0c1, 4, 0, 4294967295, 1],
  ["startup", "start_equip", "Start equipment", 0x0c5, 4, 0, 4294967295, 1],
  ["production", "ore_prod", "Ore production", 0x0c9, 2, 0, 65535, 1],
  ["production", "org_prod", "Organics production", 0x0cb, 2, 0, 65535, 1],
  ["production", "equ_prod", "Equipment production", 0x0cd, 2, 0, 65535, 1],
  ["production", "fig_prod", "Fighter production", 0x0cf, 2, 0, 65535, 1],
  ["environment", "hazard", "Hazard", 0x10e, 1, 0, 255, 1],
  ["environment", "habitability", "Habitability", 0x10f, 1, 0, 255, 1]
];

for (const [level, base] of [[1, 0x0d2], [2, 0x0dc], [3, 0x0e6], [4, 0x0f0], [5, 0x0fa], [6, 0x104]]) {
  PLANET_CATALOG_NUMERIC.push(
    [`citadel_${level}`, `citlvl${level}_ore`, `Level ${level} ore`, base, 2, 0, 65535, 1],
    [`citadel_${level}`, `citlvl${level}_org`, `Level ${level} organics`, base + 2, 2, 0, 65535, 1],
    [`citadel_${level}`, `citlvl${level}_equ`, `Level ${level} equipment`, base + 4, 2, 0, 65535, 1],
    [`citadel_${level}`, `citlvl${level}_days`, `Level ${level} days`, base + 6, 2, 0, 65535, 1],
    [`citadel_${level}`, `citlvl${level}_cols`, `Level ${level} colonists`, base + 8, 2, 0, 65535, 1]
  );
}

const PLANET_CATALOG_BITS = [
  ["availability", "deleted", "Deleted", 0x02, 0, false],
  ["availability", "active", "Active", 0x03, 0, false],
  ["flags", "general", "General", 0x110, 0, false]
];

const ALIEN_SUMMARY_ORDER = [
  "RacePlural",
  "RaceID",
  "StartNumber",
  "MaxNumber",
  "StartDay",
  "MaxDay",
  "FlagShowRank",
  "FlagOrganization",
  "FlagShy",
  "FlagProtective",
  "FlagBanding",
  "FlagFedShy",
  "FlagAnomalous",
  "FlagGrudge",
  "FlagRegen"
];

const ALIEN_SUMMARY_NUMERIC = [
  ["population", "StartNumber", "Start number", 0, 65535],
  ["population", "MaxNumber", "Max number", 0, 65535],
  ["timing", "StartDay", "Start day", 0, 65535],
  ["timing", "MaxDay", "Max day", 0, 65535]
];

const ALIEN_SUMMARY_FLAGS = [
  ["flags", "FlagShowRank", "Shows rank"],
  ["flags", "FlagOrganization", "Organized"],
  ["flags", "FlagShy", "XNONS legacy shy summary"],
  ["flags", "FlagProtective", "Protective"],
  ["flags", "FlagBanding", "Forms fleets"],
  ["flags", "FlagFedShy", "Fed shy"],
  ["flags", "FlagAnomalous", "Anomalous"],
  ["flags", "FlagGrudge", "XNONS legacy grudge summary"],
  ["flags", "FlagRegen", "XNONS legacy regeneration summary"]
];

const ALIEN_DEF_NUMERIC = [
  ["behavior", "max_rank_day", "Max rank day", 0x09e, 2, 0, 65535, false],
  ["behavior", "move_rate", "Move rate", 0x097, 1, 0, 255, false],
  ["behavior", "anom_chance", "Anomaly chance", 0x228, 2, 0, 65535, false],
  ["behavior", "explore_chance", "Explore chance", 0x22a, 1, 0, 255, false],
  ["behavior", "run_chance", "Run chance", 0x22b, 2, 0, 65535, false],
  ["behavior", "rob_chance", "Rob chance", 0x232, 1, 0, 255, false],
  ["behavior", "fleet_size", "Fleet size", 0x0a0, 1, 0, 255, false],
  ["behavior", "assault_size", "Assault size", 0x1d5, 1, 0, 255, false],
  ["behavior", "start_cap", "Start cap", 0x22e, 1, 0, 255, false],
  ["behavior", "trade_cap", "Trade cap", 0x22d, 1, 0, 255, false],
  ["behavior", "hold_upg", "Hold upgrade", 0x22f, 1, 0, 255, false],
  ["behavior", "fig_upg", "Fighter upgrade", 0x230, 2, 0, 65535, false],
  ["ship_days", "combat2_day", "Combat 2 day", 0x181, 2, 0, 65535, false],
  ["ship_days", "combat3_day", "Combat 3 day", 0x183, 2, 0, 65535, false],
  ["ship_days", "combat4_day", "Combat 4 day", 0x185, 2, 0, 65535, false],
  ["ship_days", "cargo2_day", "Cargo 2 day", 0x187, 2, 0, 65535, false],
  ["ship_days", "cargo3_day", "Cargo 3 day", 0x189, 2, 0, 65535, false],
  ["ship_days", "cargo4_day", "Cargo 4 day", 0x18b, 2, 0, 65535, false],
  ["ship_days", "trans2_day", "Transport 2 day", 0x18d, 2, 0, 65535, false],
  ["ship_days", "trans3_day", "Transport 3 day", 0x18f, 2, 0, 65535, false],
  ["ship_days", "trans4_day", "Transport 4 day", 0x191, 2, 0, 65535, false],
  ["ship_days", "scout2_day", "Scout 2 day", 0x193, 2, 0, 65535, false],
  ["ship_days", "scout3_day", "Scout 3 day", 0x195, 2, 0, 65535, false],
  ["ship_days", "scout4_day", "Scout 4 day", 0x197, 2, 0, 65535, false],
  ["fig_formula", "fig_mult", "Fig multiplier", 0x0a2, 2, 0, 65535, false],
  ["fig_formula", "fig_age_add", "Fig age add", 0x0a4, 2, 0, 65535, false],
  ["fig_formula", "fig_add", "Fig add", 0x0a6, 2, 0, 65535, false],
  ["shield_formula", "shield_mult", "Shield multiplier", 0x0c2, 2, 0, 65535, false],
  ["shield_formula", "shield_age_add", "Shield age add", 0x0c4, 2, 0, 65535, false],
  ["shield_formula", "shield_add", "Shield add", 0x0c6, 2, 0, 65535, false],
  ["hold_formula", "hold_mult", "Hold multiplier", 0x0e2, 2, 0, 65535, false],
  ["hold_formula", "hold_age_add", "Hold age add", 0x0e4, 2, 0, 65535, false],
  ["hold_formula", "hold_add", "Hold add", 0x0e6, 2, 0, 65535, false],
  ["experience_formula", "exp_rnd", "Exp inner rnd", 0x102, 2, 0, 65535, false],
  ["experience_formula", "exp_age_add", "Exp age add", 0x104, 2, 0, 65535, false],
  ["experience_formula", "exp_add", "Exp inner add", 0x106, 2, 0, 65535, false],
  ["corbo_formula", "corbo_div", "Corbo divisor", 0x122, 2, -32768, 32767, true],
  ["corbo_formula", "corbo_xp_add", "Corbo XP add", 0x124, 2, 0, 65535, false],
  ["corbo_formula", "corbo_add", "Corbo add", 0x126, 2, 0, 65535, false],
  ["alignment_formula", "align_mult", "Alignment multiplier", 0x142, 2, -32768, 32767, true],
  ["credit_formula", "credit_age_add", "Credit age add", 0x162, 2, 0, 65535, false],
  ["credit_formula", "credit_rnd", "Credit rnd", 0x164, 2, 0, 65535, false],
  ["credit_formula", "credit_add", "Credit add", 0x166, 2, 0, 65535, false],
  ["homeworld", "hw_type", "Homeworld type", 0x1d3, 1, 0, 255, false],
  ["homeworld", "min_outer_sec", "Min outer sector", 0x233, 1, 0, 255, false],
  ["homeworld", "start_cit", "Starting defense level", 0x234, 1, 0, 7, false]
];

const ALIEN_DEF_BITS = [
  ["definition_flags", "shows_rank", "Shows rank", 0x09c, 0, false],
  ["definition_flags", "organized", "Organized", 0x09c, 1, false],
  ["definition_flags", "xenophobic", "Xenophobic", 0x09c, 2, false],
  ["definition_flags", "protective", "Protective", 0x09c, 3, false],
  ["definition_flags", "forms_fleets", "Forms fleets", 0x09c, 4, false],
  ["definition_flags", "fed_shy", "Fed shy", 0x09c, 5, false],
  ["definition_flags", "anomalous", "Anomalous", 0x09c, 6, false],
  ["definition_flags", "unforgiving", "Unforgiving", 0x09c, 7, false],
  ["definition_flags", "regenerates", "Regenerates", 0x09d, 0, false],
  ["definition_flags", "aggressive", "Aggressive", 0x09d, 1, false],
  ["definition_flags", "has_home_sector", "Maintain home sector", 0x09d, 2, false],
  ["definition_flags", "restrict_weak_home", "Restrict weak aliens to HomeSpace", 0x09d, 3, false],
  ["definition_flags", "robs_steals", "Robs/steals", 0x09d, 4, false],
  ["definition_flags", "trades", "Trades", 0x09d, 5, false],
  ["definition_flags", "trade_pairs", "Trades port pairs", 0x09d, 6, false],
  ["definition_flags", "ignore_aliens", "Ignore other alien races", 0x09d, 7, false],
  ["definition_flags", "has_homeworld", "Has homeworld", 0x1d2, 0, false],
  ["definition_flags", "limited_aggression", "Limit aggression by alignment", 0x1d6, 0, false],
  ["definition_flags", "ignore_by_alignment", "Ignore races by alignment", 0x1d6, 1, false],
  ["definition_flags", "award_bounty", "Award kill bounty", 0x1d6, 2, false],
  ["ship_flags", "general_ships", "General ships", 0x199, 0, false],
  ["ship_flags", "alien_ships", "Alien ships", 0x199, 1, false],
  ["ship_flags", "specific_ships", "Specific ships", 0x199, 2, false]
];

const SHIP_SIZE = 346;
const PLANET_SIZE = 275;
const ALIEN_DEF_SIZE = 565;
const TWA_LAYOUT_PROFILES = [
  {
    id: "opentw-2.20.1",
    label: "OpenTW 2.20.1 current",
    sizes: {
      "TWSECT.DAT": 150,
      "TWSHIP.DAT": 153,
      "TWPLAN.DAT": 172,
      "TWPORT.DAT": 126,
      "TWCORP.DAT": 110
    }
  },
  {
    id: "opentw-legacy-export",
    label: "OpenTW legacy export compatibility",
    sizes: {
      "TWSECT.DAT": 118,
      "TWSHIP.DAT": 121,
      "TWPLAN.DAT": 140,
      "TWPORT.DAT": 92,
      "TWCORP.DAT": 102
    }
  }
];
const TWA_2201_UPGRADE_LAYOUTS = [
  ["TWSECT.DAT", 118, 150, "sector_count"],
  ["TWSHIP.DAT", 121, 153, "max_ships"],
  ["TWPLAN.DAT", 140, 172, "max_planets"],
  ["TWPORT.DAT", 92, 126, "max_ports"],
  ["TWCORP.DAT", 102, 110, null],
  ["GOLD\\PLAND.DAT", 275, 307, null],
  ["GOLD\\SHIPD.DAT", 346, 382, null]
];
const SECTOR_NAME_LENGTH_OFFSET = 2;
const SECTOR_NAME_OFFSET = 3;
const SECTOR_NAME_MAX = 40;
const SECTOR_BEACON_LENGTH_OFFSET = 44;
const SECTOR_BEACON_OFFSET = 45;
const SECTOR_BEACON_MAX = 40;
const SECTOR_WARP_OFFSET = 86;
const TWINDEX_SIZE = 52;
const TWMAP_SIZE = 12;
const TWOPENG_MESSAGE_MAX = 160;
const TWOPENG_TAIL_OFFSET = 161;
const TWPORT_NAME_LENGTH_OFFSET = 0x02;
const TWPORT_NAME_OFFSET = 0x03;
const TWPORT_NAME_MAX = 60;
const TWPORT_PRODUCT_TAIL_OFFSET = 68;
const TWPORT_PRODUCT_TAIL_END = 84;

const TWPORT_HEADER_FIELDS = [
  ["header", "byte_0", "Header byte 0", 0x00, 1, 0, 255],
  ["header", "byte_1", "Header byte 1", 0x01, 1, 0, 255],
  ["header", "flags_63", "Flags byte 63", 0x3f, 1, 0, 255],
  ["header", "signature_64", "Signature byte 64", 0x40, 1, 0, 255],
  ["header", "signature_65", "Signature byte 65", 0x41, 1, 0, 255],
  ["header", "signature_66", "Signature byte 66", 0x42, 1, 0, 255],
  ["header", "class_mode", "Class/mode byte", 0x43, 1, 0, 255]
];

const TWPORT_TAIL_FIELDS = [
  ["products", "fuel_ore_quantity", "Fuel ore quantity", 0x44, 2, 0, 65535],
  ["products", "organics_quantity", "Organics quantity", 0x46, 2, 0, 65535],
  ["products", "equipment_quantity", "Equipment quantity", 0x48, 2, 0, 65535],
  ["products", "tail_3", "Product status tail 3", 0x4a, 2, 0, 65535],
  ["products", "tail_4", "Product status tail 4", 0x4c, 2, 0, 65535],
  ["products", "tail_5", "Product status tail 5", 0x4e, 2, 0, 65535],
  ["products", "tail_6", "Product value tail 6", 0x50, 2, 0, 65535],
  ["products", "tail_7", "Product value tail 7", 0x52, 2, 0, 65535]
];

async function inflate(buffer) {
  const stream = new Blob([buffer]).stream().pipeThrough(new DecompressionStream("deflate"));
  return new Uint8Array(await new Response(stream).arrayBuffer());
}

function readUInt(data, offset, size) {
  let value = 0;
  for (let i = 0; i < size; i++) value += data[offset + i] * (2 ** (8 * i));
  return value;
}

function readInt(data, offset, size) {
  const value = readUInt(data, offset, size);
  const sign = 2 ** (size * 8 - 1);
  return value >= sign ? value - (2 ** (size * 8)) : value;
}

function writeUInt(data, offset, size, value) {
  let remaining = Math.max(0, Number(value));
  for (let i = 0; i < size; i++) {
    data[offset + i] = remaining & 0xff;
    remaining = Math.floor(remaining / 256);
  }
}

function writeInt(data, offset, size, value) {
  const modulus = 2 ** (size * 8);
  let remaining = Number(value);
  if (remaining < 0) remaining = modulus + remaining;
  writeUInt(data, offset, size, remaining);
}

function readBit(data, offset, bit, inverted) {
  const value = ((data[offset] >> bit) & 1) === 1;
  return inverted ? !value : value;
}

function writeBit(data, offset, bit, inverted, checked) {
  const stored = inverted ? !checked : checked;
  if (stored) data[offset] |= 1 << bit;
  else data[offset] &= ~(1 << bit);
}

function layoutKey(name) {
  return name.replace("[GAMEDIR]\\", "").toUpperCase();
}

function readPascal(data, lengthOffset, valueOffset) {
  const length = data[lengthOffset];
  return decoder.decode(data.slice(valueOffset, valueOffset + length));
}

function writePascalString(data, lengthOffset, valueOffset, maxLength, value) {
  const bytes = encodeSingleByteText(value, maxLength);
  data.fill(0, valueOffset, valueOffset + maxLength);
  data[lengthOffset] = bytes.length;
  data.set(bytes, valueOffset);
}

function cleanMarkup(value) {
  return String(value).replace(/\{[^}]*\}/g, "").trim();
}

function parseArchive(bytes) {
  const entries = [];
  let position = 0;
  while (position < bytes.length) {
    const headerOffset = position;
    const nameFieldSize = readUInt(bytes, position, 4);
    position += 4;
    const nameLength = bytes[position++];
    const name = decoder.decode(bytes.slice(position, position + nameLength));
    position += nameLength;
    const size = readUInt(bytes, position, 4);
    position += 4;
    const data = bytes.slice(position, position + size);
    position += size;
    entries.push({ headerOffset, nameFieldSize, nameLength, name, key: layoutKey(name), data });
  }
  return entries;
}

async function loadTwa(file) {
  twaState.fileName = file.name;
  twaState.originalBytes = new Uint8Array(await file.arrayBuffer());
  twaState.inflated = await inflate(twaState.originalBytes);
  twaState.entries = parseArchive(twaState.inflated);
  twaState.entryMap = new Map(twaState.entries.map(entry => [entry.key, entry]));
  twaState.layoutProfile = detectTwaLayoutProfile();
  twaState.dirty = false;
  renderAll();
  showToast(`Loaded ${file.name}`);
}

async function loadSummary(file) {
  twaState.summaryFileName = file.name;
  twaState.summaryValues = parseSummaryText(await file.text());
  renderSettings();
  renderCatalogMode();
  renderShips();
  renderPlanets();
  renderAliens();
  renderIntegrity();
  showToast(`Loaded ${file.name}`);
}

async function loadGameStatFile(file) {
  const data = new Uint8Array(await file.arrayBuffer());
  const name = "[GAMEDIR]\\GAMESTAT.LST";
  let entry = gameStatEntry();
  if (entry) {
    entry.data = data;
  } else {
    entry = {
      headerOffset: 0,
      nameFieldSize: name.length + 1,
      nameLength: name.length,
      name,
      key: layoutKey(name),
      data
    };
    twaState.entries.push(entry);
    twaState.entryMap.set(entry.key, entry);
  }
  markDirty();
  renderArchiveList();
  renderGameStat();
  renderSettings();
  renderCatalogMode();
  renderShips();
  renderPlanets();
  renderAliens();
  renderIntegrity();
  showToast(`Loaded ${file.name} into GAMESTAT.LST`);
}

function parseSummaryText(text) {
  const values = {};
  for (const [key, pattern] of SUMMARY_NUMERIC_PATTERNS) {
    const match = pattern.exec(text);
    if (match) values[key] = parseSummaryNumber(match[1]);
  }
  for (const [key, pattern] of SUMMARY_BOOL_PATTERNS) {
    const match = pattern.exec(text);
    if (match) values[key] = match[1].toLowerCase() === "true";
  }
  return values;
}

function parseSummaryNumber(value) {
  if (/^unlim$/i.test(String(value).trim())) return 0;
  return Number(String(value).replaceAll(",", ""));
}

function renderAll() {
  $("twaTitle").textContent = twaState.fileName || "TWA archive inspection";
  $("twaEntryCount").textContent = String(twaState.entries.length);
  $("twaStatus").textContent = twaState.entries.length ? "Archive loaded" : "No archive loaded";
  $("twaMeta").textContent = twaState.entries.length
    ? `${twaState.entries.length} files · ${(twaState.originalBytes.length / 1024).toFixed(1)} KB compressed · ${activeTwaLayoutProfile().label}${twaState.summaryFileName ? ` · report ${twaState.summaryFileName}` : ""}`
    : "Load a legacy archive to inspect known fields before conversion.";
  $("bigBangButton").disabled = !twaState.entries.length;
  renderArchiveList();
  renderSettings();
  renderGameStat();
  renderCatalogMode();
  renderShips();
  renderPlanets();
  renderLiveState();
  renderPlayerCorpState();
  renderPorts();
  renderUniverse();
  renderAliens();
  renderTextPayloads();
  renderRuntimeStats();
  renderRawEditor();
  renderBigBangControls();
  renderIntegrity();
}

function renderArchiveList() {
  const list = $("twaArchiveList");
  list.replaceChildren();
  for (const entry of twaState.entries) {
    const row = document.createElement("div");
    row.className = "archive-item";
    row.innerHTML = `<strong>${escapeHtml(entry.key)}</strong><span>${entry.data.length.toLocaleString()} bytes</span>`;
    list.append(row);
  }
}

function rawSelectedEntry() {
  if (!twaState.entries.length) return null;
  let entry = twaState.entries.find(item => item.key === twaState.selectedRawKey) || null;
  if (!entry) {
    entry = twaState.entries[0];
    twaState.selectedRawKey = entry.key;
  }
  return entry;
}

function renderRawEditor() {
  const root = $("rawEditor");
  if (!root) return;
  root.replaceChildren();
  const entry = rawSelectedEntry();
  if (!entry) {
    $("rawSummary").textContent = "No archive loaded";
    return;
  }

  twaState.rawLength = Math.min(256, Math.max(1, Math.trunc(Number(twaState.rawLength) || 64)));
  twaState.rawOffset = Math.min(Math.max(0, Math.trunc(Number(twaState.rawOffset) || 0)), Math.max(0, entry.data.length - 1));
  const windowEnd = Math.min(entry.data.length, twaState.rawOffset + twaState.rawLength);
  $("rawSummary").textContent = `${entry.key} · ${entry.data.length.toLocaleString()} bytes · showing 0x${twaState.rawOffset.toString(16)}..0x${windowEnd.toString(16)}`;

  const panel = document.createElement("section");
  panel.className = "catalog-detail";
  const header = document.createElement("div");
  header.className = "catalog-detail-header";
  const titleBlock = document.createElement("div");
  titleBlock.innerHTML = `<h3>${escapeHtml(entry.key)}</h3><span>${escapeHtml(entry.name)} · index ${twaState.entries.indexOf(entry)}</span>`;
  const entrySelect = document.createElement("select");
  for (const candidate of twaState.entries) {
    const option = document.createElement("option");
    option.value = candidate.key;
    option.textContent = `${candidate.key} (${candidate.data.length.toLocaleString()} bytes)`;
    entrySelect.append(option);
  }
  entrySelect.value = entry.key;
  entrySelect.addEventListener("change", () => {
    twaState.selectedRawKey = entrySelect.value;
    twaState.rawOffset = 0;
    renderRawEditor();
  });
  header.append(titleBlock, detailInput("Entry", entrySelect));
  panel.append(header);

  const controls = document.createElement("div");
  controls.className = "detail-grid identity-grid";
  const offsetInput = document.createElement("input");
  offsetInput.type = "number";
  offsetInput.min = "0";
  offsetInput.max = String(Math.max(0, entry.data.length - 1));
  offsetInput.step = "1";
  offsetInput.value = String(twaState.rawOffset);
  offsetInput.addEventListener("change", () => {
    twaState.rawOffset = Math.min(Math.max(0, Math.trunc(Number(offsetInput.value) || 0)), Math.max(0, entry.data.length - 1));
    renderRawEditor();
  });
  const lengthInput = document.createElement("input");
  lengthInput.type = "number";
  lengthInput.min = "1";
  lengthInput.max = "256";
  lengthInput.step = "1";
  lengthInput.value = String(twaState.rawLength);
  lengthInput.addEventListener("change", () => {
    twaState.rawLength = Math.min(256, Math.max(1, Math.trunc(Number(lengthInput.value) || 64)));
    renderRawEditor();
  });
  const ascii = document.createElement("input");
  ascii.readOnly = true;
  ascii.value = asciiPreview(entry.data.subarray(twaState.rawOffset, windowEnd));
  controls.append(
    detailInput("Offset", offsetInput),
    detailInput("Length", lengthInput),
    detailInput("ASCII preview", ascii)
  );
  panel.append(controls);

  const hexInput = document.createElement("textarea");
  hexInput.className = "raw-hex-input";
  hexInput.value = formatHexBytes(entry.data.subarray(twaState.rawOffset, windowEnd));
  panel.append(detailInput("Hex bytes", hexInput));
  const actions = document.createElement("div");
  actions.className = "inline-actions raw-actions";
  const apply = document.createElement("button");
  apply.type = "button";
  apply.className = "secondary";
  apply.textContent = "Apply bytes";
  apply.addEventListener("click", () => {
    try {
      const bytes = parseHexBytes(hexInput.value);
      applyRawBytes(entry, twaState.rawOffset, bytes);
      renderArchiveList();
      renderRawEditor();
      showToast(`Updated ${bytes.length} bytes in ${entry.key}`);
    } catch (error) {
      showToast(error.message, true);
    }
  });
  actions.append(apply);
  panel.append(actions);
  root.append(panel);
}

function renderIntegrity() {
  const root = $("integrityReport");
  if (!root) return;
  root.replaceChildren();
  if (!twaState.entries.length) {
    $("integritySummary").textContent = "No archive loaded";
    return;
  }

  const rows = integrityRows();
  const counts = rows.reduce((totals, row) => {
    totals[row.status] = (totals[row.status] || 0) + 1;
    return totals;
  }, { ok: 0, warn: 0, error: 0 });
  $("integritySummary").textContent = `${counts.ok || 0} OK · ${counts.warn || 0} warnings · ${counts.error || 0} errors`;

  const panel = document.createElement("section");
  panel.className = "catalog-detail integrity-panel";
  const header = document.createElement("div");
  header.className = "catalog-detail-header";
  const titleBlock = document.createElement("div");
  titleBlock.innerHTML = `<h3>Validation Report</h3><span>${rows.length.toLocaleString()} checks against currently loaded archive bytes.</span>`;
  header.append(titleBlock);
  panel.append(header, tableFrame(table(
    ["Area", "Check", "Status", "Details"],
    rows.map(row => [row.area, row.check, rowStatusLabel(row.status), row.details])
  )));
  root.append(panel);
}

function rowStatusLabel(status) {
  if (status === "error") return "Error";
  if (status === "warn") return "Warning";
  return "OK";
}

function integrityRows() {
  const rows = [];
  addArchiveStructureRows(rows);
  addRequiredEntryRows(rows);
  addRecordLayoutRows(rows);
  addCapacityRows(rows);
  addUniverseIntegrityRows(rows);
  addGoldModeIntegrityRows(rows);
  addSummaryValidationRows(rows);
  addCatalogIntegrityRows(rows);
  addBigBangReadinessRows(rows);
  return rows;
}

function addIntegrityRow(rows, area, check, status, details) {
  rows.push({ area, check, status, details });
}

function addArchiveStructureRows(rows) {
  const duplicateCounts = new Map();
  for (const entry of twaState.entries) duplicateCounts.set(entry.key, (duplicateCounts.get(entry.key) || 0) + 1);
  const duplicates = [...duplicateCounts].filter(([, count]) => count > 1);
  addIntegrityRow(
    rows,
    "Archive",
    "Entry keys",
    duplicates.length ? "warn" : "ok",
    duplicates.length
      ? `${duplicates.map(([key, count]) => `${key} x${count}`).join(", ")}; last entry wins in editor map`
      : `${twaState.entries.length.toLocaleString()} unique archive entries`
  );

  const mismatchedHeaders = twaState.entries.filter(entry => entry.nameFieldSize !== entry.nameLength + 1);
  addIntegrityRow(
    rows,
    "Archive",
    "Name header sizes",
    mismatchedHeaders.length ? "warn" : "ok",
    mismatchedHeaders.length
      ? `${mismatchedHeaders.length.toLocaleString()} entries have nonstandard name field lengths`
      : "All name field sizes equal the stored name length plus terminator byte"
  );
}

function addRequiredEntryRows(rows) {
  for (const key of ["TWCFIG.DAT", "TWMAP.DAT", "TWSECT.DAT", "TWINDEX.NDX", "TWPORT.DAT", "TWSHIP.DAT", "TWPLAN.DAT"]) {
    const entry = twaState.entryMap.get(key);
    addIntegrityRow(
      rows,
      "Core files",
      key,
      entry ? "ok" : "error",
      entry ? `${entry.data.length.toLocaleString()} bytes present` : "Required for a complete game import"
    );
  }

  const twcfig = twcfigEntry();
  const minimumTwcfigSize = Math.max(
    ...TWCFIG_NUMERIC.map(field => field[3] + field[4]),
    ...TWCFIG_FACTORS.map(field => field[3] + field[4]),
    ...TWCFIG_BITS.map(field => field[3] + 1),
    ...TWCFIG_TEXT.map(field => field[3] + 1 + field[4]),
    ...TWCFIG_SPECIAL_NUMERIC.map(field => field[3] + field[4])
  );
  if (twcfig) {
    addIntegrityRow(
      rows,
      "Core files",
      "TWCFIG mapped range",
      twcfig.data.length >= minimumTwcfigSize ? "ok" : "error",
      `${twcfig.data.length.toLocaleString()} bytes; mapped settings require at least ${minimumTwcfigSize.toLocaleString()} bytes`
    );
    const coverage = twcfigCoverageStats(twcfig.data);
    addIntegrityRow(
      rows,
      "Core files",
      "TWCFIG unmapped bytes",
      coverage.unmappedNonzero ? "warn" : "ok",
      `${coverage.mappedBytes.toLocaleString()} mapped bytes; ${coverage.unmappedBytes.toLocaleString()} unmapped bytes; ${coverage.unmappedNonzero.toLocaleString()} unmapped nonzero bytes visible on Settings`
    );
  }
}

function addRecordLayoutRows(rows) {
  addRecordLayoutRow(rows, "Universe", "TWMAP.DAT", TWMAP_SIZE);
  addRecordLayoutRow(rows, "Universe", "TWSECT.DAT", twaRecordSize("TWSECT.DAT"));
  addRecordLayoutRow(rows, "Universe", "TWINDEX.NDX", TWINDEX_SIZE);
  addRecordLayoutRow(rows, "Live tables", "TWSHIP.DAT", twaRecordSize("TWSHIP.DAT"));
  addRecordLayoutRow(rows, "Live tables", "TWPLAN.DAT", twaRecordSize("TWPLAN.DAT"));
  addRecordLayoutRow(rows, "Live tables", "TWPORT.DAT", twaRecordSize("TWPORT.DAT"), true);
  addRecordLayoutRow(rows, "Player/corp state", "TWCORP.DAT", twaRecordSize("TWCORP.DAT"));
  addStatePayloadRow(rows, "Player/corp state", "TWUSER.DAT");
  addStatePayloadRow(rows, "Player/corp state", "TWSMF.DAT");
  addStatePayloadRow(rows, "Player/corp state", "TWMAIL.DAT", false);
  addRecordLayoutRow(rows, "Catalogs", "SHIPD.DAT", SHIP_SIZE, false, false);
  addRecordLayoutRow(rows, "Catalogs", "PLAND.DAT", PLANET_SIZE, false, false);
  addRecordLayoutRow(rows, "Catalogs", "GOLD\\SHIPD.DAT", SHIP_SIZE, false, false);
  addRecordLayoutRow(rows, "Catalogs", "GOLD\\PLAND.DAT", PLANET_SIZE, false, false);
  addRecordLayoutRow(rows, "Catalogs", "GOLD\\XNOND.DAT", ALIEN_DEF_SIZE, false, false);
}

function addStatePayloadRow(rows, area, key, required = true) {
  const entry = twaState.entryMap.get(key);
  if (!entry) {
    addIntegrityRow(rows, area, key, required ? "warn" : "ok", required ? "Missing state payload" : "Not present in this archive");
    return;
  }
  const stats = binaryTableStats(entry.data);
  addIntegrityRow(
    rows,
    area,
    key,
    "ok",
    `${entry.data.length.toLocaleString()} bytes; ${stats.nonzero.toLocaleString()} nonzero; first nonzero ${stats.firstNonzero === -1 ? "none" : `0x${stats.firstNonzero.toString(16)}`}`
  );
}

function addRecordLayoutRow(rows, area, key, recordSize, trailingOk = false, required = true) {
  const entry = twaState.entryMap.get(key);
  if (!entry) {
    addIntegrityRow(rows, area, key, required ? "error" : "ok", required ? "Missing required table" : "Not present in this archive");
    return;
  }
  const records = Math.floor(entry.data.length / recordSize);
  const trailing = entry.data.length % recordSize;
  const status = trailing && !trailingOk ? "error" : "ok";
  const trailingText = trailing
    ? trailingOk ? `; ${trailing.toLocaleString()} trailing bytes preserved` : `; ${trailing.toLocaleString()} trailing bytes`
    : "";
  addIntegrityRow(
    rows,
    area,
    `${key} record alignment`,
    status,
    `${records.toLocaleString()} whole ${recordSize}-byte records${trailingText}`
  );
}

function addCapacityRows(rows) {
  const sectorCount = readTwcfigUInt("sector_count", 0);
  const sectorIndexLimit = Math.max(sectorCount, readTwcfigUInt("sector_index_limit", sectorCount));

  addCapacityRow(rows, "Universe sectors", "TWMAP.DAT", TWMAP_SIZE, sectorCount, 0);
  addCapacityRow(rows, "Sector shells", "TWSECT.DAT", twaRecordSize("TWSECT.DAT"), sectorCount, 1);
  addCapacityRow(rows, "Sector index", "TWINDEX.NDX", TWINDEX_SIZE, sectorIndexLimit, 1);
  addCapacityRow(rows, "Live ships", "TWSHIP.DAT", twaRecordSize("TWSHIP.DAT"), readTwcfigUInt("max_ships", 0), 1);
  addCapacityRow(rows, "Live planets", "TWPLAN.DAT", twaRecordSize("TWPLAN.DAT"), readTwcfigUInt("max_planets", 0), 1);
  addCapacityRow(rows, "Ports", "TWPORT.DAT", twaRecordSize("TWPORT.DAT"), readTwcfigUInt("max_ports", 0), 1, true);

  const specialSectors = [
    ["Ferrengi home sector", readTwcfigUInt("ferrengi_home_sector", 0)],
    ["StarDock sector", readTwcfigUInt("stardock_sector", 0)],
    ["Class 0 port 2", readTwcfigUInt("class_0_port_2_sector", 0)],
    ["Class 0 port 3", readTwcfigUInt("class_0_port_3_sector", 0)]
  ];
  for (const [label, value] of specialSectors) {
    addIntegrityRow(
      rows,
      "Capacities",
      label,
      value >= 1 && value <= sectorCount ? "ok" : "error",
      `${value.toLocaleString()} within configured 1..${sectorCount.toLocaleString()} sectors`
    );
  }
}

function addCapacityRow(rows, check, key, recordSize, configuredMax, reservedRecords, trailingOk = false) {
  const entry = twaState.entryMap.get(key);
  if (!entry) {
    addIntegrityRow(rows, "Capacities", check, "error", `${key} missing`);
    return;
  }
  const wholeRecords = Math.floor(entry.data.length / recordSize);
  const trailing = entry.data.length % recordSize;
  const usable = Math.max(0, wholeRecords - reservedRecords);
  let status = "ok";
  if (trailing && !trailingOk) status = "error";
  if (usable < configuredMax) status = "error";
  const extra = usable - configuredMax;
  const extraText = extra > 0 ? `; ${extra.toLocaleString()} extra usable records preserved` : "";
  const trailingText = trailing ? `; ${trailing.toLocaleString()} trailing bytes${trailingOk ? " preserved" : ""}` : "";
  addIntegrityRow(
    rows,
    "Capacities",
    check,
    status,
    `${configuredMax.toLocaleString()} configured; ${usable.toLocaleString()} usable from ${wholeRecords.toLocaleString()} whole records${extraText}${trailingText}`
  );
}

function addUniverseIntegrityRows(rows) {
  const limit = universeSectorLimit();
  const map = mapEntry();
  const sectorTable = sectorEntry();
  if (!limit || !map || !sectorTable) {
    addIntegrityRow(rows, "Universe", "TWMAP/TWSECT warp sync", "error", "Both aligned TWMAP.DAT and TWSECT.DAT are required");
    return;
  }
  const mismatches = countWarpShellMismatches(limit);
  addIntegrityRow(
    rows,
    "Universe",
    "TWMAP/TWSECT warp sync",
    mismatches ? "error" : "ok",
    mismatches
      ? `${mismatches.toLocaleString()} warp slots differ between TWMAP and TWSECT shell`
      : `${limit.toLocaleString()} sectors have synchronized warp slots`
  );
  const topology = currentMapTopologyStats();
  addIntegrityRow(rows, "Universe", "Topology", topology.summary.includes("missing") || topology.summary.includes("not aligned") ? "error" : "ok", topology.summary);
}

function addGoldModeIntegrityRows(rows) {
  const twcfigGold = readTwcfigMappedValue(twcfigField("gold_mode", "bool"), "bool");
  const gameStatGold = readGameStatBool("Bigbang Settings", "Gold Enabled");
  const reportGold = Object.hasOwn(twaState.summaryValues, "gold_mode") ? twaState.summaryValues.gold_mode : null;
  const goldFiles = ["GOLD\\SHIPD.DAT", "GOLD\\PLAND.DAT", "GOLD\\XNONS.LST", "GOLD\\XNOND.DAT"].filter(key => hasEntry(key));
  const mode = effectiveCatalogMode();
  const evidence = [
    twcfigGold === null ? "TWCFIG unset" : `TWCFIG=${twcfigGold}`,
    gameStatGold === null ? "GAMESTAT unset" : `GAMESTAT=${gameStatGold}`,
    reportGold === null ? "TXT unset" : `TXT=${reportGold}`,
    `Gold files=${goldFiles.length}`,
    `effective=${mode}`
  ].join("; ");
  const evidenceValues = [twcfigGold, gameStatGold, reportGold].filter(value => value !== null);
  const disagreement = evidenceValues.some(value => value !== evidenceValues[0]);
  const missingGoldFamily = mode === "gold" && goldFiles.length === 0;
  addIntegrityRow(
    rows,
    "Gold mode",
    "Mode evidence",
    disagreement || missingGoldFamily ? "warn" : "ok",
    evidence
  );

  addIntegrityRow(
    rows,
    "Gold mode",
    "Mode scope",
    "ok",
    `Effective ${mode} mode is applied to ship catalogs, planet catalogs, and alien race catalogs`
  );
}

function addSummaryValidationRows(rows) {
  if (!Object.keys(twaState.summaryValues).length) {
    addIntegrityRow(rows, "Companion TXT", "Mapped value validation", "ok", "No companion TXT report loaded");
    return;
  }
  const comparisons = compareSummaryToTwcfig();
  const mismatches = comparisons.filter(item => item.status === "mismatch");
  const matches = comparisons.filter(item => item.status === "match");
  const skipped = comparisons.filter(item => item.status === "skipped");
  const untrusted = comparisons.filter(item => item.status === "untrusted");
  const unmapped = Object.keys(twaState.summaryValues)
    .filter(key => !comparisons.some(item => item.key === key))
    .sort();
  addIntegrityRow(
    rows,
    "Companion TXT",
    "Mapped value validation",
    mismatches.length || skipped.length || untrusted.length ? "warn" : "ok",
    mismatches.length
      ? `${matches.length.toLocaleString()} mapped values match; mismatches: ${mismatches.map(item => `${item.label} TXT=${item.summaryText} TWCFIG=${item.twcfigText}`).join("; ")}${skipped.length ? `; skipped ${skipped.length.toLocaleString()} out-of-bounds values` : ""}${untrusted.length ? `; ignored ${untrusted.length.toLocaleString()} untrusted report values` : ""}`
      : skipped.length
      ? `${matches.length.toLocaleString()} mapped values match; skipped ${skipped.length.toLocaleString()} out-of-bounds values${untrusted.length ? `; ignored ${untrusted.length.toLocaleString()} untrusted report values` : ""}`
      : untrusted.length
      ? `${matches.length.toLocaleString()} mapped values match; ignored ${untrusted.length.toLocaleString()} untrusted report values`
      : `${matches.length.toLocaleString()} mapped values match the current TWCFIG.DAT bytes`
  );
  addIntegrityRow(
    rows,
    "Companion TXT",
    "Unmapped report values",
    unmapped.length ? "warn" : "ok",
    unmapped.length
      ? `${unmapped.length.toLocaleString()} report values still have no safe binary mapping: ${unmapped.join(", ")}`
      : "Every parsed report value has a mapped TWCFIG field"
  );
}

function compareSummaryToTwcfig() {
  const comparisons = [];
  for (const [key, summaryValue] of Object.entries(twaState.summaryValues)) {
    const numeric = twcfigField(key, "numeric");
    const factor = twcfigField(key, "factor30");
    const bool = twcfigField(key, "bool");
    const field = numeric || factor || bool;
    if (!field) continue;
    const type = numeric ? "numeric" : factor ? "factor30" : "bool";
    const target = readTwcfigMappedValue(field, type);
    const [min, max] = twcfigFieldLimits(field, type);
    const skipped = type === "numeric" && (summaryValue < min || summaryValue > max);
    const untrusted = UNTRUSTED_SUMMARY_KEYS.has(key) && summaryValue !== target;
    comparisons.push({
      key,
      label: field[2],
      type,
      field,
      summaryValue,
      twcfigValue: target,
      summaryText: formatMappedValue(summaryValue, type),
      twcfigText: formatMappedValue(target, type),
      status: skipped ? "skipped" : untrusted ? "untrusted" : summaryValue === target ? "match" : "mismatch"
    });
  }
  return comparisons;
}

function applySummaryToTwcfig() {
  const comparisons = compareSummaryToTwcfig().filter(item => item.status === "mismatch");
  for (const item of comparisons) {
    writeTwcfigMappedValue(item.field, item.type, item.summaryValue);
  }
  markDirty();
  renderArchiveList();
  renderSettings();
  renderGameStat();
  renderPorts();
  renderBigBangControls();
  showToast(`Applied ${comparisons.length} mapped TXT values to TWCFIG.DAT`);
}

function addCatalogIntegrityRows(rows) {
  const ships = effectiveShipCatalog();
  const activeClassicShips = ships.classic.records.filter(record => record.importable).length;
  const activeShips = ships.records.filter(record => record.importable).length;
  addIntegrityRow(
    rows,
    "Ships",
    "Effective ship catalog",
    ships.records.length ? (ships.usedFamily === ships.mode ? "ok" : "warn") : "error",
    `${title(ships.mode)} mode; showing ${ships.records.length.toLocaleString()} records, ${activeShips.toLocaleString()} active+available; Gold ${ships.gold.records.length.toLocaleString()}, Classic ${ships.classic.records.length.toLocaleString()}, active classic add-ons ${activeClassicShips.toLocaleString()}`
  );

  const planets = effectivePlanetCatalog();
  const activeClassicPlanets = planets.classic.records.filter(record => record.importable).length;
  const activePlanets = planets.records.filter(record => record.importable).length;
  addIntegrityRow(
    rows,
    "Planets",
    "Effective planet catalog",
    planets.records.length ? (planets.usedFamily === planets.mode ? "ok" : "warn") : "error",
    `${title(planets.mode)} mode; showing ${planets.records.length.toLocaleString()} records, ${activePlanets.toLocaleString()} active; Gold ${planets.gold.records.length.toLocaleString()}, Classic ${planets.classic.records.length.toLocaleString()}, active classic add-ons ${activeClassicPlanets.toLocaleString()}`
  );

  const aliens = effectiveAlienCatalog();
  const definitionCount = aliens.definitions.records.length;
  const definitionStatus = aliens.records.length && definitionCount < aliens.records.length ? "warn" : "ok";
  addIntegrityRow(
    rows,
    "Aliens",
    "Effective alien catalog",
    aliens.records.length ? definitionStatus : "warn",
    `${title(aliens.mode)} mode; ${aliens.records.length.toLocaleString()} race summaries from ${aliens.source || "no summary file"}; ${definitionCount.toLocaleString()} definition records`
  );

  for (const [label, entry] of [["ALIENS.DAT", aliens.classicAliens], ["FERRENGI.DAT", aliens.classicFerrengi]]) {
    if (!entry) {
      addIntegrityRow(rows, "Aliens", label, "warn", "Classic alien live-state table missing");
      continue;
    }
    const stats = binaryTableStats(entry.data);
    addIntegrityRow(
      rows,
      "Aliens",
      `${label} live-state bytes`,
      aliens.mode === "gold" && stats.nonzero ? "warn" : "ok",
      stats.nonzero
        ? `${stats.nonzero.toLocaleString()} nonzero bytes; first at 0x${stats.firstNonzero.toString(16)}`
        : "All zero; inert classic table in this archive"
    );
  }
}

function addBigBangReadinessRows(rows) {
  const shipStats = clearableRecordStats("TWSHIP.DAT", twaRecordSize("TWSHIP.DAT"), 1, configuredTableRecords("max_ships", 1));
  const planetStats = clearableRecordStats("TWPLAN.DAT", twaRecordSize("TWPLAN.DAT"), 3, configuredTableRecords("max_planets", 1));
  const portStats = clearablePortValueStats();
  const mapStats = currentMapTopologyStats();
  addIntegrityRow(rows, "Big Bang", "Live ship reset", shipStats.summary.includes("not aligned") ? "error" : "ok", shipStats.summary);
  addIntegrityRow(rows, "Big Bang", "Live planet reset", planetStats.summary.includes("not aligned") ? "error" : "ok", planetStats.summary);
  addIntegrityRow(rows, "Big Bang", "Port value reset", portStats.summary.includes("missing") ? "error" : "ok", portStats.summary);
  addIntegrityRow(rows, "Big Bang", "Universe regeneration", mapStats.summary.includes("missing") || mapStats.summary.includes("not aligned") ? "error" : "ok", mapStats.impact);
}

function formatHexBytes(bytes) {
  return Array.from(bytes, byte => byte.toString(16).padStart(2, "0")).join(" ");
}

function parseHexBytes(value) {
  const cleaned = String(value).replace(/(?:0x|\\x)/gi, " ").replace(/[^0-9a-fA-F]+/g, " ").trim();
  if (!cleaned) return new Uint8Array();
  const parts = cleaned.split(/\s+/);
  const bytes = [];
  for (const part of parts) {
    if (!/^[0-9a-fA-F]{1,2}$/.test(part)) throw new Error(`Invalid hex byte '${part}'`);
    bytes.push(parseInt(part, 16));
  }
  if (bytes.length > 256) throw new Error("Raw edit is limited to 256 bytes at a time");
  return Uint8Array.from(bytes);
}

function applyRawBytes(entry, offset, bytes) {
  if (!entry) throw new Error("No archive entry selected");
  if (bytes.length < 1) throw new Error("Enter at least one byte");
  if (offset < 0 || offset + bytes.length > entry.data.length) {
    throw new Error("Raw edit would extend past the end of the entry");
  }
  entry.data.set(bytes, offset);
  markDirty();
}

function asciiPreview(bytes) {
  return Array.from(bytes, byte => byte >= 32 && byte <= 126 ? String.fromCharCode(byte) : ".").join("");
}

function renderSettings() {
  const entry = twaState.entryMap.get("TWCFIG.DAT");
  const root = $("settingsEditor");
  root.replaceChildren();
  renderSummarySettings();
  if (!entry) {
    $("settingsSummary").textContent = "TWCFIG.DAT not found";
    return;
  }
  $("settingsSummary").textContent = `${TWCFIG_NUMERIC.length + TWCFIG_FACTORS.length + TWCFIG_BITS.length + TWCFIG_TEXT.length + TWCFIG_SPECIAL_NUMERIC.length} mapped fields`;
  const groups = new Map();
  for (const field of TWCFIG_NUMERIC) addField(groups, field[0], field);
  for (const field of TWCFIG_FACTORS) addField(groups, field[0], field);
  for (const field of TWCFIG_BITS) addField(groups, field[0], field);
  for (const field of TWCFIG_TEXT) addField(groups, field[0], field);
  for (const field of TWCFIG_SPECIAL_NUMERIC) addField(groups, field[0], field);
  for (const [group, fields] of groups) {
    const section = document.createElement("section");
    section.className = "editor-band";
    section.innerHTML = `<h3>${title(group)}</h3>`;
    const grid = document.createElement("div");
    grid.className = "form-grid four-column";
    for (const field of fields) {
      grid.append(field.at(-1) === "text"
        ? twcfigTextInput(entry.data, field)
        : field.at(-1) === "real48" || field.at(-1) === "float64Default500000"
        ? specialNumericInput(entry.data, field)
        : field.length === 8
        ? factorInput(entry.data, field)
        : field.length === 7
        ? numericInput(entry.data, field)
        : bitInput(entry.data, field));
    }
    section.append(grid);
    root.append(section);
  }
  root.append(renderTwcfigUnmappedBytes(entry));
}

function renderTwcfigUnmappedBytes(entry) {
  const panel = document.createElement("section");
  panel.className = "catalog-detail";
  const coverage = twcfigCoverageStats(entry.data);
  const header = document.createElement("div");
  header.className = "catalog-detail-header";
  const titleBlock = document.createElement("div");
  titleBlock.innerHTML = `<h3>Unmapped TWCFIG Bytes</h3><span>${coverage.mappedBytes.toLocaleString()} mapped bytes · ${coverage.unmappedBytes.toLocaleString()} unmapped bytes · ${coverage.unmappedNonzero.toLocaleString()} unmapped nonzero bytes</span>`;
  header.append(titleBlock, twcfigRawWindowControls(entry));
  panel.append(header);

  const rawWindow = twcfigRawWindow(entry);
  const previewGrid = document.createElement("div");
  previewGrid.className = "detail-grid identity-grid";
  const ascii = document.createElement("input");
  ascii.readOnly = true;
  ascii.value = asciiPreview(entry.data.subarray(rawWindow.start, rawWindow.end));
  previewGrid.append(detailInput("ASCII preview", ascii));
  panel.append(previewGrid);

  const hexInput = document.createElement("textarea");
  hexInput.className = "raw-hex-input twcfig-raw-input";
  hexInput.value = formatHexBytes(entry.data.subarray(rawWindow.start, rawWindow.end));
  panel.append(detailInput(`Hex bytes 0x${rawWindow.start.toString(16)}..0x${rawWindow.end.toString(16)}`, hexInput));
  const actions = document.createElement("div");
  actions.className = "inline-actions raw-actions";
  const apply = document.createElement("button");
  apply.type = "button";
  apply.className = "secondary";
  apply.textContent = "Apply TWCFIG bytes";
  apply.addEventListener("click", () => {
    try {
      const bytes = parseHexBytes(hexInput.value);
      applyRawBytes(entry, rawWindow.start, bytes);
      renderArchiveList();
      renderSettings();
      showToast(`Updated ${bytes.length} TWCFIG bytes`);
    } catch (error) {
      showToast(error.message, true);
    }
  });
  actions.append(apply);
  panel.append(actions);

  if (coverage.rows.length) {
    panel.append(tableFrame(table(
      ["Offset", "Hex", "UInt16", "ASCII", "Mapped?"],
      coverage.rows.map(row => [
        `0x${row.offset.toString(16).padStart(4, "0")}`,
        row.hex,
        row.uint16,
        row.ascii,
        row.mapped ? "Mapped" : "Unmapped"
      ])
    )));
  }
  const note = document.createElement("p");
  note.className = "panel-note inline-note";
  note.textContent = "Only edit these bytes when preserving or testing an unmapped OpenTW setting. Named fields above remain the safer path for known configuration values.";
  panel.append(note);
  return panel;
}

function twcfigRawWindowControls(entry) {
  const controls = document.createElement("div");
  controls.className = "detail-grid twcfig-raw-controls";
  const offsetInput = document.createElement("input");
  offsetInput.type = "number";
  offsetInput.min = "0";
  offsetInput.max = String(Math.max(0, entry.data.length - 1));
  offsetInput.step = "1";
  offsetInput.value = String(twaState.twcfigRawOffset);
  offsetInput.addEventListener("change", () => {
    twaState.twcfigRawOffset = Math.min(Math.max(0, Math.trunc(Number(offsetInput.value) || 0)), Math.max(0, entry.data.length - 1));
    renderSettings();
  });
  const lengthInput = document.createElement("input");
  lengthInput.type = "number";
  lengthInput.min = "1";
  lengthInput.max = "256";
  lengthInput.step = "1";
  lengthInput.value = String(twaState.twcfigRawLength);
  lengthInput.addEventListener("change", () => {
    twaState.twcfigRawLength = Math.min(256, Math.max(1, Math.trunc(Number(lengthInput.value) || 64)));
    renderSettings();
  });
  controls.append(
    detailInput("Offset", offsetInput),
    detailInput("Length", lengthInput)
  );
  return controls;
}

function twcfigRawWindow(entry) {
  twaState.twcfigRawLength = Math.min(256, Math.max(1, Math.trunc(Number(twaState.twcfigRawLength) || 64)));
  twaState.twcfigRawOffset = Math.min(Math.max(0, Math.trunc(Number(twaState.twcfigRawOffset) || 0)), Math.max(0, entry.data.length - 1));
  const end = Math.min(entry.data.length, twaState.twcfigRawOffset + twaState.twcfigRawLength);
  return { start: twaState.twcfigRawOffset, end };
}

function twcfigCoverageStats(data) {
  const mapped = twcfigMappedByteSet();
  let mappedBytes = 0;
  let unmappedNonzero = 0;
  const rows = [];
  for (let offset = 0; offset < data.length; offset++) {
    const isMapped = mapped.has(offset);
    if (isMapped) mappedBytes++;
    if (!isMapped && data[offset] !== 0) {
      unmappedNonzero++;
      if (rows.length < 120) {
        rows.push({
          offset,
          hex: byteHex(data[offset]),
          uint16: offset + 1 < data.length ? readUInt(data, offset, 2).toLocaleString() : "",
          ascii: data[offset] >= 32 && data[offset] <= 126 ? String.fromCharCode(data[offset]) : ".",
          mapped: isMapped
        });
      }
    }
  }
  return {
    mappedBytes,
    unmappedBytes: Math.max(0, data.length - mappedBytes),
    unmappedNonzero,
    rows
  };
}

function twcfigMappedByteSet() {
  const mapped = new Set();
  for (const field of TWCFIG_NUMERIC) {
    const offset = field[3];
    const size = field[4];
    for (let index = 0; index < size; index++) mapped.add(offset + index);
  }
  for (const field of TWCFIG_FACTORS) {
    const offset = field[3];
    const size = field[4];
    for (let index = 0; index < size; index++) mapped.add(offset + index);
  }
  for (const field of TWCFIG_BITS) mapped.add(field[3]);
  for (const field of TWCFIG_TEXT) {
    const offset = field[3];
    const maximumLength = field[4];
    for (let index = 0; index <= maximumLength; index++) mapped.add(offset + index);
  }
  for (const field of TWCFIG_SPECIAL_NUMERIC) {
    const offset = field[3];
    const size = field[4];
    for (let index = 0; index < size; index++) mapped.add(offset + index);
  }
  return mapped;
}

function renderSummarySettings() {
  const root = $("summarySettings");
  root.replaceChildren();
  const syncPanel = renderSummaryTwcfigSyncPanel();
  if (syncPanel) root.append(syncPanel);
  const visibleFields = SUMMARY_REPORT_FIELDS.filter(([, key]) => Object.hasOwn(twaState.summaryValues, key));
  if (!visibleFields.length) return;

  const section = document.createElement("section");
  section.className = "editor-band mode-band report-band";
  const intro = document.createElement("div");
  intro.innerHTML = `<h3>Companion Report Values</h3><p>${escapeHtml(twaState.summaryFileName)} provides these values, but their TWA byte offsets are not verified. They are shown for import validation and are not written when saving.</p>`;
  const groups = new Map();
  for (const field of visibleFields) addField(groups, field[0], field);
  const details = document.createElement("div");
  details.className = "summary-report-grid";
  for (const [group, fields] of groups) {
    const block = document.createElement("div");
    block.className = "summary-report-block";
    block.innerHTML = `<h4>${escapeHtml(title(group))}</h4>`;
    for (const [, key, label, kind] of fields) {
      const row = document.createElement("div");
      row.className = "summary-report-row";
      row.innerHTML = `<span>${escapeHtml(label)}</span><strong>${escapeHtml(formatSummaryValue(twaState.summaryValues[key], kind))}</strong>`;
      block.append(row);
    }
    details.append(block);
  }
  section.append(intro, details);
  root.append(section);
}

function renderSummaryTwcfigSyncPanel() {
  if (!Object.keys(twaState.summaryValues).length || !twcfigEntry()) return null;
  const comparisons = compareSummaryToTwcfig();
  if (!comparisons.length) return null;
  const mismatches = comparisons.filter(item => item.status === "mismatch");
  const skipped = comparisons.filter(item => item.status === "skipped");
  const untrusted = comparisons.filter(item => item.status === "untrusted");
  const panel = document.createElement("section");
  panel.className = "editor-band mode-band report-band sync-panel";
  const intro = document.createElement("div");
  intro.innerHTML = `<h3>Companion TXT Sync</h3><p>${comparisons.length} mapped TXT values · ${mismatches.length} pending binary updates · ${skipped.length} skipped by bounds or parse rules · ${untrusted.length} ignored as untrusted report values. Use this only when the TXT report is more trusted than the archive bytes.</p>`;
  const actions = document.createElement("div");
  actions.className = "sync-actions";
  const button = document.createElement("button");
  button.type = "button";
  button.className = "secondary";
  button.textContent = "Apply mapped TXT values to TWCFIG";
  button.disabled = !mismatches.length;
  button.addEventListener("click", applySummaryToTwcfig);
  actions.append(button);
  panel.append(intro, actions);
  const preview = comparisons
    .filter(item => item.status !== "match")
    .slice(0, 18)
    .map(item => [item.label, item.summaryText, item.twcfigText, title(item.status)]);
  if (preview.length) panel.append(tableFrame(table(["TWCFIG field", "TXT", "TWCFIG", "Status"], preview)));
  return panel;
}

function formatSummaryValue(value, kind) {
  if (kind === "bool") return value ? "true" : "false";
  if (kind === "credits") return `${Number(value).toLocaleString()} cr`;
  if (kind === "percent") return `${Number(value).toLocaleString()}%`;
  if (kind) return `${Number(value).toLocaleString()} ${kind}`;
  return Number(value).toLocaleString();
}

function addField(groups, group, field) {
  if (!groups.has(group)) groups.set(group, []);
  groups.get(group).push(field);
}

function numericInput(data, field) {
  const [, key, label, offset, size, min, max] = field;
  const wrapper = document.createElement("label");
  wrapper.innerHTML = `<span>${escapeHtml(label)}</span>`;
  const input = document.createElement("input");
  input.type = "number";
  input.min = String(min);
  input.max = String(max);
  input.value = String(readUInt(data, offset, size));
  input.dataset.key = key;
  input.addEventListener("change", () => {
    const value = Math.min(max, Math.max(min, Number(input.value)));
    input.value = String(value);
    writeUInt(data, offset, size, value);
    if (key === "sector_count") renderBigBangControls();
    if (key === "max_ports") renderPorts();
    markDirty();
  });
  wrapper.append(input);
  return wrapper;
}

function specialNumericInput(data, field) {
  const [, key, label, offset, , min, max, type] = field;
  const wrapper = document.createElement("label");
  wrapper.innerHTML = `<span>${escapeHtml(label)}</span>`;
  const input = document.createElement("input");
  input.type = "number";
  input.min = String(min);
  input.max = String(max);
  input.step = "1";
  input.value = String(readSpecialTwcfigNumber(data, offset, type));
  input.dataset.key = key;
  input.addEventListener("change", () => {
    const value = Math.min(max, Math.max(min, Math.trunc(Number(input.value) || min)));
    input.value = String(value);
    writeSpecialTwcfigNumber(data, offset, type, value);
    markDirty();
  });
  wrapper.append(input);
  return wrapper;
}

function readSpecialTwcfigNumber(data, offset, type) {
  if (type === "real48") return Math.round(readReal48(data, offset));
  const value = new DataView(data.buffer, data.byteOffset, data.byteLength).getFloat64(offset, true);
  return Number.isFinite(value) && value >= 1 ? Math.round(value) : 500000;
}

function writeSpecialTwcfigNumber(data, offset, type, value) {
  if (type === "real48") writeReal48(data, offset, value);
  else new DataView(data.buffer, data.byteOffset, data.byteLength).setFloat64(offset, value, true);
}

function readReal48(data, offset) {
  const exponent = data[offset];
  if (exponent === 0) return 0;
  let significand = 0n;
  for (let index = 0; index < 5; index++) {
    significand |= BigInt(data[offset + 1 + index]) << BigInt(index * 8);
  }
  const sign = (significand & (1n << 39n)) === 0n ? 1 : -1;
  const mantissa = Number(significand & ((1n << 39n) - 1n)) / (2 ** 39);
  return sign * (2 ** (exponent - 129)) * (1 + mantissa);
}

function writeReal48(data, offset, value) {
  const numeric = Number(value);
  if (!Number.isFinite(numeric) || numeric === 0) {
    data.fill(0, offset, offset + 6);
    return;
  }
  const absolute = Math.abs(numeric);
  const exponent = Math.floor(Math.log2(absolute));
  let storedExponent = Math.min(255, Math.max(1, exponent + 129));
  const normalized = absolute / (2 ** (storedExponent - 129));
  let significand = BigInt(Math.round((normalized - 1) * (2 ** 39)));
  if (significand === 1n << 39n && storedExponent < 255) {
    storedExponent++;
    significand = 0n;
  }
  significand = BigInt.asUintN(39, significand);
  if (numeric < 0) significand |= 1n << 39n;
  data[offset] = storedExponent;
  for (let index = 0; index < 5; index++) {
    data[offset + 1 + index] = Number((significand >> BigInt(index * 8)) & 0xffn);
  }
}

function twcfigTextInput(data, field) {
  const [, key, label, lengthOffset, maxLength] = field;
  const wrapper = document.createElement("label");
  wrapper.innerHTML = `<span>${escapeHtml(label)}</span>`;
  const input = document.createElement("input");
  input.type = "text";
  input.maxLength = maxLength;
  input.value = readPascal(data, lengthOffset, lengthOffset + 1);
  input.dataset.key = key;
  input.addEventListener("change", () => {
    writePascalString(data, lengthOffset, lengthOffset + 1, maxLength, input.value);
    markDirty();
  });
  wrapper.append(input);
  return wrapper;
}

function factorInput(data, field) {
  const [, key, label, offset, size, min, max, base] = field;
  const wrapper = document.createElement("label");
  wrapper.innerHTML = `<span>${escapeHtml(label)}</span>`;
  const input = document.createElement("input");
  input.type = "number";
  input.min = String(min);
  input.max = String(max);
  input.step = "1";
  input.value = String(readFactorPercent(data, offset, size, base));
  input.dataset.key = key;
  input.addEventListener("change", () => {
    const value = Math.min(max, Math.max(min, Math.trunc(Number(input.value) || 0)));
    input.value = String(value);
    writeUInt(data, offset, size, Math.round((value * base) / 100));
    markDirty();
  });
  wrapper.append(input);
  return wrapper;
}

function readFactorPercent(data, offset, size, base) {
  return Math.round((readUInt(data, offset, size) * 100) / base);
}

function bitInput(data, field) {
  const [, key, label, offset, bit, inverted] = field;
  const wrapper = document.createElement("label");
  wrapper.className = "toggle-label compact-toggle";
  wrapper.innerHTML = `<span>${escapeHtml(label)}</span>`;
  const input = document.createElement("input");
  input.type = "checkbox";
  input.checked = readBit(data, offset, bit, inverted);
  input.dataset.key = key;
  const toggle = document.createElement("span");
  toggle.className = "toggle";
  toggle.setAttribute("aria-hidden", "true");
  input.addEventListener("change", () => {
    writeBit(data, offset, bit, inverted, input.checked);
    markDirty();
    if (key === "gold_mode") {
      renderCatalogMode();
      renderShips();
      renderPlanets();
      renderAliens();
    }
  });
  wrapper.append(input, toggle);
  return wrapper;
}

function hasEntry(key) {
  return twaState.entryMap.has(key);
}

function inferredCatalogMode() {
  const twcfigGold = readTwcfigMappedValue(twcfigField("gold_mode", "bool"), "bool");
  if (twcfigGold !== null) return twcfigGold ? "gold" : "classic";
  const gameStatGold = readGameStatBool("Bigbang Settings", "Gold Enabled");
  if (gameStatGold !== null) return gameStatGold ? "gold" : "classic";
  if (Object.hasOwn(twaState.summaryValues, "gold_mode")) {
    return twaState.summaryValues.gold_mode ? "gold" : "classic";
  }
  return hasEntry("GOLD\\SHIPD.DAT") || hasEntry("GOLD\\PLAND.DAT") || hasEntry("GOLD\\XNONS.LST") || hasEntry("GOLD\\XNOND.DAT")
    ? "gold"
    : "classic";
}

function effectiveCatalogMode() {
  return twaState.catalogMode === "auto" ? inferredCatalogMode() : twaState.catalogMode;
}

function renderCatalogMode() {
  const select = $("catalogMode");
  select.value = twaState.catalogMode;
  const mode = effectiveCatalogMode();
  const goldPresent = hasEntry("GOLD\\SHIPD.DAT") || hasEntry("GOLD\\PLAND.DAT") || hasEntry("GOLD\\XNONS.LST");
  const classicPresent = hasEntry("SHIPD.DAT") || hasEntry("PLAND.DAT") || hasEntry("ALIENS.DAT") || hasEntry("FERRENGI.DAT");
  const twcfigMode = readTwcfigMappedValue(twcfigField("gold_mode", "bool"), "bool");
  const gameStatMode = readGameStatBool("Bigbang Settings", "Gold Enabled");
  const reportMode = twcfigMode !== null
    ? `; TWCFIG says Gold mode is ${twcfigMode ? "true" : "false"}${gameStatMode !== null ? `; GAMESTAT says ${gameStatMode ? "true" : "false"}` : ""}`
    : gameStatMode !== null
    ? `; GAMESTAT says Gold mode is ${gameStatMode ? "true" : "false"}`
    : Object.hasOwn(twaState.summaryValues, "gold_mode")
    ? `; report says Gold mode is ${twaState.summaryValues.gold_mode ? "true" : "false"}`
    : "";
  $("catalogModeSummary").textContent = twaState.entries.length
    ? `Previewing ${title(mode)} mode for ships, planets, and aliens${reportMode}. Gold files: ${goldPresent ? "present" : "absent"}; classic files: ${classicPresent ? "present" : "absent"}. Active classic ship and planet definitions are included when Gold mode is effective.`
    : "No catalog mode evidence loaded.";
}

function gameStatEntry() {
  return twaState.entryMap.get("GAMESTAT.LST") || null;
}

function parseGameStat(text) {
  const newline = text.includes("\r\n") ? "\r\n" : "\n";
  const lines = text.split(/\r?\n/);
  const sections = [];
  let current = null;
  lines.forEach((line, index) => {
    const sectionMatch = /^\[([^\]]+)\]\s*$/.exec(line);
    if (sectionMatch) {
      current = { name: sectionMatch[1], rows: [] };
      sections.push(current);
      return;
    }
    const equals = line.indexOf("=");
    if (equals >= 0 && current) {
      current.rows.push({
        index,
        key: line.slice(0, equals).trim(),
        value: line.slice(equals + 1).trim()
      });
    }
  });
  return { newline, lines, sections };
}

function readGameStatBool(sectionName, keyName) {
  const entry = gameStatEntry();
  if (!entry) return null;
  const parsed = parseGameStat(decoder.decode(entry.data));
  const section = parsed.sections.find(item => item.name.toLowerCase() === sectionName.toLowerCase());
  const row = section?.rows.find(item => item.key.toLowerCase() === keyName.toLowerCase());
  if (!row) return null;
  if (/^true$/i.test(row.value)) return true;
  if (/^false$/i.test(row.value)) return false;
  return null;
}

function renderGameStat() {
  const root = $("gameStatEditor");
  root.replaceChildren();
  const entry = gameStatEntry();
  if (!entry) {
    $("gameStatSummary").textContent = "GAMESTAT.LST not found in this archive";
    return;
  }
  const parsed = parseGameStat(decoder.decode(entry.data));
  const rowCount = parsed.sections.reduce((sum, section) => sum + section.rows.length, 0);
  const gold = readGameStatBool("Bigbang Settings", "Gold Enabled");
  $("gameStatSummary").textContent = `${parsed.sections.length} sections · ${rowCount} values${gold !== null ? ` · Gold Enabled=${gold}` : ""}`;
  root.append(renderGameStatSyncPanel(parsed));
  for (const sectionInfo of parsed.sections) {
    if (!sectionInfo.rows.length) continue;
    const section = document.createElement("section");
    section.className = "editor-band";
    section.innerHTML = `<h3>${escapeHtml(sectionInfo.name)}</h3>`;
    const grid = document.createElement("div");
    grid.className = "form-grid three-column gamestat-grid";
    for (const row of sectionInfo.rows) {
      grid.append(gameStatInput(sectionInfo.name, row));
    }
    section.append(grid);
    root.append(section);
  }
}

function renderGameStatSyncPanel(parsed) {
  const comparisons = compareGameStatToTwcfig(parsed);
  const mismatches = comparisons.filter(item => item.status === "mismatch");
  const skipped = comparisons.filter(item => item.status === "skipped");
  const notReported = comparisons.filter(item => item.status === "not_reported");
  const panel = document.createElement("section");
  panel.className = "editor-band mode-band report-band sync-panel";
  const intro = document.createElement("div");
  intro.innerHTML = `<h3>TWCFIG Sync</h3><p>${comparisons.length} mapped rows · ${mismatches.length} pending binary updates · ${skipped.length} skipped by bounds or parse rules · ${notReported.length} not reported by GAMESTAT in this mode.</p>`;
  const actions = document.createElement("div");
  actions.className = "sync-actions";
  const button = document.createElement("button");
  button.type = "button";
  button.className = "secondary";
  button.textContent = "Apply mapped values to TWCFIG";
  button.disabled = !mismatches.length;
  button.addEventListener("click", () => applyGameStatToTwcfig(parsed));
  actions.append(button);
  panel.append(intro, actions);
  if (comparisons.length) {
    const preview = comparisons
      .filter(item => item.status !== "match")
      .slice(0, 18)
      .map(item => [item.section, item.key, item.twcfigLabel, item.sourceText, item.targetText, title(item.status)]);
    if (preview.length) panel.append(tableFrame(table(["Section", "GAMESTAT row", "TWCFIG field", "GAMESTAT", "TWCFIG", "Status"], preview)));
  }
  return panel;
}

function gameStatInput(sectionName, row) {
  const numeric = parseGameStatNumeric(row.value);
  const wrapper = document.createElement("label");
  wrapper.innerHTML = `<span>${escapeHtml(row.key)}</span>`;
  if (/^(true|false)$/i.test(row.value)) {
    wrapper.className = "toggle-label compact-toggle";
    const input = document.createElement("input");
    input.type = "checkbox";
    input.checked = /^true$/i.test(row.value);
    const toggle = document.createElement("span");
    toggle.className = "toggle";
    toggle.setAttribute("aria-hidden", "true");
    input.addEventListener("change", () => {
      commitGameStatEdit(row.index, sectionName, row.key, input.checked ? "True" : "False");
    });
    wrapper.append(input, toggle);
    return wrapper;
  }
  if (numeric) {
    const [min, max] = gameStatNumericLimits(sectionName, row.key);
    const input = document.createElement("input");
    input.type = "number";
    input.min = String(min);
    input.max = String(max);
    input.step = "1";
    input.value = String(Math.min(max, Math.max(min, numeric.value)));
    input.addEventListener("change", () => {
      const value = Math.min(max, Math.max(min, Math.trunc(Number(input.value) || 0)));
      input.value = String(value);
      commitGameStatEdit(row.index, sectionName, row.key, formatGameStatNumeric(value, numeric));
    });
    wrapper.append(input);
    return wrapper;
  }
  const input = document.createElement("input");
  input.type = "text";
  input.value = row.value;
  input.addEventListener("change", () => {
    commitGameStatEdit(row.index, sectionName, row.key, input.value.trim());
  });
  wrapper.append(input);
  return wrapper;
}

function parseGameStatNumeric(value) {
  const match = /^([0-9][0-9,]*)(.*)$/.exec(String(value).trim());
  if (!match) return null;
  const suffix = match[2] || "";
  if (suffix && !/^(%|\s*(Days?|Turns?|Sec|Min|ms|cr|units?)\b|\s*$)/i.test(suffix)) return null;
  return {
    value: Number(match[1].replaceAll(",", "")),
    suffix,
    comma: match[1].includes(",")
  };
}

function gameStatNumericLimits(sectionName, keyName) {
  return GAMESTAT_NUMERIC_LIMITS.get(`${sectionName}\0${keyName}`) || [0, 4294967295];
}

function formatGameStatNumeric(value, parsed) {
  const number = parsed.comma ? Number(value).toLocaleString() : String(value);
  return `${number}${parsed.suffix}`;
}

function commitGameStatEdit(lineIndex, sectionName, keyName, value) {
  updateGameStatValue(lineIndex, sectionName, keyName, value);
  markDirty();
  renderArchiveList();
  renderGameStat();
  if (sectionName === "Bigbang Settings" && keyName === "Gold Enabled") {
    renderCatalogMode();
    renderShips();
    renderPlanets();
    renderAliens();
  }
}

function compareGameStatToTwcfig(parsed = null) {
  const entry = twcfigEntry();
  if (!entry) return [];
  const gameStat = parsed || parseGameStat(decoder.decode(gameStatEntry()?.data || new Uint8Array()));
  const rows = new Map();
  for (const section of gameStat.sections) {
    for (const row of section.rows) rows.set(`${section.name}\0${row.key}`, { section: section.name, ...row });
  }
  const comparisons = [];
  for (const [sectionName, keyName, twcfigKey, type] of GAMESTAT_TWCFIG_MAP) {
    const row = rows.get(`${sectionName}\0${keyName}`);
    const field = twcfigField(twcfigKey, type);
    if (!row || !field) continue;
    const source = parseGameStatMappedValue(row.value, type);
    const target = readTwcfigMappedValue(field, type);
    if (type === "reportedBool" && source === null && /^N\/A$/i.test(String(row.value).trim())) {
      comparisons.push({
        section: sectionName,
        key: keyName,
        twcfigKey,
        twcfigLabel: field[2],
        type,
        field,
        source,
        target,
        sourceText: row.value,
        targetText: `${formatMappedValue(target, type)} stored`,
        status: "not_reported"
      });
      continue;
    }
    const [min, max] = twcfigFieldLimits(field, type);
    const skipped = source === null || source < min || source > max;
    comparisons.push({
      section: sectionName,
      key: keyName,
      twcfigKey,
      twcfigLabel: field[2],
      type,
      field,
      source,
      target,
      sourceText: row.value,
      targetText: formatMappedValue(target, type),
      status: skipped ? "skipped" : source === target ? "match" : "mismatch"
    });
  }
  return comparisons;
}

function parseGameStatMappedValue(value, type) {
  if (type === "bool" || type === "reportedBool") {
    if (/^true$/i.test(value)) return true;
    if (/^false$/i.test(value)) return false;
    return null;
  }
  if (type === "podlessCapturePolicy") {
    return ({ always: 0, never: 1, unoccupied: 2 })[String(value).trim().toLowerCase()] ?? null;
  }
  if (type === "tournamentLockoutMode") {
    const normalized = String(value).trim().toLowerCase().replaceAll("and", "+");
    if (normalized === "pods + deaths") return 0;
    if (normalized === "deaths only") return 1;
    if (normalized === "none") return 2;
    return null;
  }
  const normalized = String(value).trim().toLowerCase();
  if (type === "alienSleepMode") {
    return ({ active: false, sleeping: true })[normalized] ?? null;
  }
  if (type === "reportUpdateMode") {
    return ({ "on demand": 0, "at extern": 1, hourly: 2, "half-daily": 3 })[normalized] ?? null;
  }
  if (type === "highScoreDisplayType") {
    return ({ values: 0, titles: 1 })[normalized] ?? null;
  }
  if (type === "rankingsDisplayType") {
    return ({ "values + titles": 0, "values and titles": 0, titles: 1 })[normalized] ?? null;
  }
  if (type === "logBlackoutMode") {
    return ({ none: 0, "1 minute": 1, "1 hour": 2, "no log": 3 })[normalized] ?? null;
  }
  const numeric = parseGameStatNumeric(value);
  return numeric ? numeric.value : null;
}

function twcfigField(key, type) {
  if (type === "bool" || type === "reportedBool" || type === "alienSleepMode") return TWCFIG_BITS.find(item => item[1] === key) || null;
  if (type === "factor30") return TWCFIG_FACTORS.find(item => item[1] === key) || null;
  if (type === "real48" || type === "float64Default500000") return TWCFIG_SPECIAL_NUMERIC.find(item => item[1] === key) || null;
  return TWCFIG_NUMERIC.find(item => item[1] === key) || null;
}

function readTwcfigMappedValue(field, type) {
  const entry = twcfigEntry();
  if (!entry || !field) return null;
  if (type === "bool" || type === "reportedBool" || type === "alienSleepMode") return readBit(entry.data, field[3], field[4], field[5]);
  if (type === "factor30") return readFactorPercent(entry.data, field[3], field[4], field[7]);
  if (type === "turnAccumulationDays") return readUInt(entry.data, field[3], field[4]) + 1;
  if (type === "real48" || type === "float64Default500000") return readSpecialTwcfigNumber(entry.data, field[3], type);
  return readUInt(entry.data, field[3], field[4]);
}

function writeTwcfigMappedValue(field, type, value) {
  const entry = twcfigEntry();
  if (!entry || !field) return;
  if (type === "bool" || type === "reportedBool" || type === "alienSleepMode") writeBit(entry.data, field[3], field[4], field[5], value);
  else if (type === "factor30") writeUInt(entry.data, field[3], field[4], Math.round((value * field[7]) / 100));
  else if (type === "turnAccumulationDays") writeUInt(entry.data, field[3], field[4], value - 1);
  else if (type === "real48" || type === "float64Default500000") writeSpecialTwcfigNumber(entry.data, field[3], type, value);
  else writeUInt(entry.data, field[3], field[4], value);
}

function twcfigFieldLimits(field, type) {
  if (type === "bool" || type === "reportedBool" || type === "alienSleepMode") return [false, true];
  if (type === "turnAccumulationDays") return [field[5] + 1, field[6] + 1];
  return [field[5], field[6]];
}

function formatMappedValue(value, type) {
  if (type === "bool" || type === "reportedBool") return value ? "True" : "False";
  if (type === "factor30") return `${Number(value).toLocaleString()}%`;
  if (type === "podlessCapturePolicy") return ["Always", "Never", "Unoccupied"][value] || "Unknown";
  if (type === "tournamentLockoutMode") return ["Pods + Deaths", "Deaths Only", "None"][value] || "Unknown";
  if (type === "alienSleepMode") return value ? "Sleeping" : "Active";
  if (type === "reportUpdateMode") return ["On demand", "At EXTERN", "Hourly", "Half-daily"][value] || "Unknown";
  if (type === "highScoreDisplayType") return ["Values", "Titles"][value] || "Unknown";
  if (type === "rankingsDisplayType") return ["Values + Titles", "Titles"][value] || "Unknown";
  if (type === "logBlackoutMode") return ["None", "1 minute", "1 hour", "No Log"][value] || "Unknown";
  return Number(value).toLocaleString();
}

function applyGameStatToTwcfig(parsed = null) {
  const comparisons = compareGameStatToTwcfig(parsed).filter(item => item.status === "mismatch");
  for (const item of comparisons) {
    writeTwcfigMappedValue(item.field, item.type, item.source);
  }
  markDirty();
  renderArchiveList();
  renderSettings();
  renderGameStat();
  renderPorts();
  renderBigBangControls();
  showToast(`Applied ${comparisons.length} mapped GAMESTAT values to TWCFIG.DAT`);
}

function updateGameStatValue(lineIndex, sectionName, keyName, value) {
  const entry = gameStatEntry();
  if (!entry) return;
  const parsed = parseGameStat(decoder.decode(entry.data));
  let targetIndex = lineIndex;
  const existing = parsed.lines[targetIndex] || "";
  if (!existing.toLowerCase().startsWith(`${keyName.toLowerCase()}=`)) {
    const section = parsed.sections.find(item => item.name.toLowerCase() === sectionName.toLowerCase());
    targetIndex = section?.rows.find(item => item.key.toLowerCase() === keyName.toLowerCase())?.index ?? lineIndex;
  }
  parsed.lines[targetIndex] = `${keyName}=${value}`;
  entry.data = encoder.encode(parsed.lines.join(parsed.newline));
}

function catalogEntry(family, fileName) {
  const key = family === "gold" ? `GOLD\\${fileName}` : fileName;
  return twaState.entryMap.get(key) || null;
}

function decodeShipFamily(family) {
  const entry = catalogEntry(family, "SHIPD.DAT");
  if (!entry || entry.data.length % SHIP_SIZE !== 0) return { source: entry?.key || "", records: [] };
  const records = [];
  for (let id = 0; id < entry.data.length / SHIP_SIZE; id++) {
    const record = entry.data.subarray(id * SHIP_SIZE, (id + 1) * SHIP_SIZE);
    const active = readBit(record, 0x03, 0, false);
    const available = readBit(record, 0x159, 0, false);
    records.push({
      id,
      key: `${family}:${id}`,
      familyKey: family,
      record,
      name: cleanMarkup(readPascal(record, 0x0a, 0x0b)),
      maker: cleanMarkup(readPascal(record, 0x89, 0x8a)),
      active,
      available,
      importable: active && available,
      maxHolds: readUInt(record, 0x12a, 1),
      turns: readUInt(record, 0x12c, 1),
      maxFigs: readUInt(record, 0x12d, 4),
      offOdds: readUInt(record, 0x135, 1) / 10,
      defOdds: readUInt(record, 0x136, 1) / 10,
      family: title(family),
      role: "Catalog record"
    });
  }
  return { source: entry.key, records };
}

function effectiveShipCatalog() {
  const mode = effectiveCatalogMode();
  const primary = decodeShipFamily(mode);
  const fallbackFamily = mode === "gold" ? "classic" : "gold";
  const fallback = primary.records.length ? null : decodeShipFamily(fallbackFamily);
  const usedFamily = primary.records.length ? mode : fallback?.records.length ? fallbackFamily : mode;
  const source = primary.records.length ? primary.source : fallback?.source || "";
  const records = (primary.records.length ? primary.records : fallback?.records || [])
    .map(record => ({ ...record, role: `${title(usedFamily)} catalog${usedFamily === mode ? "" : " fallback"}` }));
  if (mode === "gold") {
    const classic = decodeShipFamily("classic");
    for (const record of classic.records.filter(item => item.importable)) {
      records.push({ ...record, role: "Active classic add-on" });
    }
  }
  return {
    mode,
    usedFamily,
    source,
    records,
    gold: decodeShipFamily("gold"),
    classic: decodeShipFamily("classic")
  };
}

function renderShips() {
  const catalog = effectiveShipCatalog();
  const root = $("shipCatalog");
  root.replaceChildren();
  const importable = catalog.records.filter(record => record.importable);
  const fallbackText = catalog.usedFamily === catalog.mode ? "" : ` · using ${title(catalog.usedFamily)} fallback`;
  $("shipSummary").textContent = catalog.records.length
    ? `${title(catalog.mode)} effective${fallbackText} · ${importable.length} active+available / ${catalog.records.length} shown · Gold ${catalog.gold.records.length} records · Classic ${catalog.classic.records.length} records`
    : "SHIPD.DAT not found";
  if (!catalog.records.length) return;
  root.append(tableFrame(editableTable(
    ["Family", "ID", "Name", "Maker", "Role", "Active", "Available", "Holds", "Turns", "Figs", "Off", "Def"],
    catalog.records.map(record => [
      record.family,
      record.id,
      catalogTextInput(record.record, 0x0a, 0x0b, 126, record.name),
      catalogTextInput(record.record, 0x89, 0x8a, 144, record.maker),
      record.role,
      catalogBitInput(record.record, 0x03, 0, false, record.active, renderShips),
      catalogBitInput(record.record, 0x159, 0, false, record.available, renderShips),
      catalogNumberInput(record.record, 0x12a, 1, 0, 255, record.maxHolds),
      catalogNumberInput(record.record, 0x12c, 1, 0, 255, record.turns),
      catalogNumberInput(record.record, 0x12d, 4, 0, 4294967295, record.maxFigs),
      catalogNumberInput(record.record, 0x135, 1, 0, 25.5, record.offOdds, 10),
      catalogNumberInput(record.record, 0x136, 1, 0, 25.5, record.defOdds, 10)
    ])
  )));
  root.append(renderShipDetail(catalog.records));
}

function decodePlanetFamily(family) {
  const entry = catalogEntry(family, "PLAND.DAT");
  if (!entry || entry.data.length % PLANET_SIZE !== 0) return { source: entry?.key || "", records: [] };
  const records = [];
  for (let id = 0; id < entry.data.length / PLANET_SIZE; id++) {
    const record = entry.data.subarray(id * PLANET_SIZE, (id + 1) * PLANET_SIZE);
    const active = readBit(record, 0x03, 0, false);
    const deleted = readBit(record, 0x02, 0, false);
    records.push({
      id,
      key: `${family}:${id}`,
      familyKey: family,
      record,
      name: cleanMarkup(readPascal(record, 0x04, 0x05)),
      classLtr: record[0x83] ? String.fromCharCode(record[0x83]) : "",
      subclass: readPascal(record, 0x84, 0x85),
      ansiFile: readPascal(record, 0x8b, 0x8c),
      textFile: readPascal(record, 0x94, 0x95),
      active,
      deleted,
      importable: active && !deleted,
      habitability: readUInt(record, 0x10f, 1),
      hazard: readUInt(record, 0x10e, 1),
      maxFigs: readUInt(record, 0x09d, 4),
      maxShields: readUInt(record, 0x0a1, 4),
      family: title(family),
      role: "Catalog record"
    });
  }
  return { source: entry.key, records };
}

function effectivePlanetCatalog() {
  const mode = effectiveCatalogMode();
  const primary = decodePlanetFamily(mode);
  const fallbackFamily = mode === "gold" ? "classic" : "gold";
  const fallback = primary.records.length ? null : decodePlanetFamily(fallbackFamily);
  const usedFamily = primary.records.length ? mode : fallback?.records.length ? fallbackFamily : mode;
  return {
    mode,
    usedFamily,
    source: primary.records.length ? primary.source : fallback?.source || "",
    records: planetRecordsForMode(mode, primary, fallback, usedFamily),
    gold: decodePlanetFamily("gold"),
    classic: decodePlanetFamily("classic")
  };
}

function planetRecordsForMode(mode, primary, fallback, usedFamily) {
  const records = (primary.records.length ? primary.records : fallback?.records || [])
    .map(record => ({ ...record, role: `${title(usedFamily)} catalog${usedFamily === mode ? "" : " fallback"}` }));
  if (mode === "gold") {
    const classic = decodePlanetFamily("classic");
    for (const record of classic.records.filter(item => item.importable)) {
      records.push({ ...record, role: "Active classic add-on" });
    }
  }
  return records;
}

function renderPlanets() {
  const catalog = effectivePlanetCatalog();
  const root = $("planetCatalog");
  root.replaceChildren();
  const importable = catalog.records.filter(record => record.importable);
  const fallbackText = catalog.usedFamily === catalog.mode ? "" : ` · using ${title(catalog.usedFamily)} fallback`;
  $("planetSummary").textContent = catalog.records.length
    ? `${title(catalog.mode)} effective${fallbackText} · ${importable.length} active / ${catalog.records.length} shown · Gold ${catalog.gold.records.length} records · Classic ${catalog.classic.records.length} records`
    : "PLAND.DAT not found";
  if (!catalog.records.length) return;
  root.append(tableFrame(editableTable(
    ["Family", "ID", "Name", "Class", "Subclass", "Role", "Active", "Deleted", "Habitability", "Hazard", "Figs", "Shields"],
    catalog.records.map(record => [
      record.family,
      record.id,
      catalogTextInput(record.record, 0x04, 0x05, 126, record.name),
      catalogByteTextInput(record.record, 0x83, record.classLtr, 1),
      catalogTextInput(record.record, 0x84, 0x85, 6, record.subclass),
      record.role,
      catalogBitInput(record.record, 0x03, 0, false, record.active, renderPlanets),
      catalogBitInput(record.record, 0x02, 0, false, record.deleted, renderPlanets),
      catalogNumberInput(record.record, 0x10f, 1, 0, 255, record.habitability),
      catalogNumberInput(record.record, 0x10e, 1, 0, 255, record.hazard),
      catalogNumberInput(record.record, 0x09d, 4, 0, 4294967295, record.maxFigs),
      catalogNumberInput(record.record, 0x0a1, 4, 0, 4294967295, record.maxShields)
    ])
  )));
  root.append(renderPlanetDetail(catalog.records));
}

function renderLiveState() {
  const root = $("liveStateEditor");
  if (!root) return;
  root.replaceChildren();
  const shipEntry = twaState.entryMap.get("TWSHIP.DAT") || null;
  const planetEntry = twaState.entryMap.get("TWPLAN.DAT") || null;
  if (!shipEntry && !planetEntry) {
    $("liveStateSummary").textContent = "TWSHIP.DAT/TWPLAN.DAT not found";
    return;
  }
  const shipSize = twaRecordSize("TWSHIP.DAT");
  const planetSize = twaRecordSize("TWPLAN.DAT");
  const shipStats = liveRecordStats(shipEntry, shipSize, 1);
  const planetStats = liveRecordStats(planetEntry, planetSize, 3);
  $("liveStateSummary").textContent = `Ships: ${shipStats.summary}; Planets: ${planetStats.summary}`;
  root.append(renderLiveRecordPanel("Ships", "TWSHIP.DAT", shipSize, 1, "selectedLiveShipId"));
  root.append(renderLiveRecordPanel("Planets", "TWPLAN.DAT", planetSize, 3, "selectedLivePlanetId"));
}

function liveRecordStats(entry, recordSize, protectedRecords) {
  if (!entry) return { summary: "missing", nonzeroRows: [] };
  if (entry.data.length % recordSize !== 0) {
    return { summary: `${entry.data.length.toLocaleString()} bytes; not aligned`, nonzeroRows: [] };
  }
  const records = entry.data.length / recordSize;
  const nonzeroRows = [];
  let nonzeroRecords = 0;
  for (let recordId = protectedRecords; recordId < records; recordId++) {
    const record = liveRecord(entry, recordSize, recordId);
    const stats = binaryTableStats(record);
    if (stats.nonzero) {
      nonzeroRecords++;
      if (nonzeroRows.length < 120) {
        nonzeroRows.push([
          recordId,
          stats.nonzero.toLocaleString(),
          stats.firstNonzero === -1 ? "" : `0x${stats.firstNonzero.toString(16)}`,
          formatHexBytes(record.subarray(0, Math.min(16, record.length)))
        ]);
      }
    }
  }
  return {
    summary: `${records.toLocaleString()} records · ${Math.max(0, records - protectedRecords).toLocaleString()} clearable · ${nonzeroRecords.toLocaleString()} nonzero clearable`,
    nonzeroRows
  };
}

function renderLiveRecordPanel(titleText, key, recordSize, protectedRecords, selectedKey, headingSuffix = "Live Records") {
  const entry = twaState.entryMap.get(key) || null;
  const panel = document.createElement("section");
  panel.className = "catalog-detail";
  if (!entry) {
    panel.textContent = `${key} not found`;
    return panel;
  }
  if (entry.data.length % recordSize !== 0) {
    panel.textContent = `${key} is ${entry.data.length.toLocaleString()} bytes and is not aligned to ${recordSize}-byte records. Use the Raw tab for byte-level inspection.`;
    return panel;
  }

  const records = entry.data.length / recordSize;
  twaState[selectedKey] = Math.min(records - 1, Math.max(0, Math.trunc(Number(twaState[selectedKey]) || 0)));
  const recordId = twaState[selectedKey];
  const record = liveRecord(entry, recordSize, recordId);
  const recordStats = binaryTableStats(record);

  const header = document.createElement("div");
  header.className = "catalog-detail-header";
  const titleBlock = document.createElement("div");
  titleBlock.innerHTML = `<h3>${escapeHtml(titleText)} ${escapeHtml(headingSuffix)}</h3><span>${escapeHtml(key)} · ${records.toLocaleString()} records · record ${recordId.toLocaleString()} has ${recordStats.nonzero.toLocaleString()} nonzero bytes</span>`;
  const selector = document.createElement("input");
  selector.type = "number";
  selector.min = "0";
  selector.max = String(records - 1);
  selector.step = "1";
  selector.value = String(recordId);
  selector.addEventListener("change", () => {
    twaState[selectedKey] = Math.min(records - 1, Math.max(0, Math.trunc(Number(selector.value) || 0)));
    renderLiveState();
  });
  header.append(titleBlock, detailInput("Record ID", selector));
  panel.append(header);

  const meta = document.createElement("div");
  meta.className = "detail-grid identity-grid";
  const status = document.createElement("input");
  status.readOnly = true;
  status.value = recordId < protectedRecords ? "Protected by Big Bang clear" : "Clearable live record";
  const ascii = document.createElement("input");
  ascii.readOnly = true;
  ascii.value = asciiPreview(record);
  meta.append(detailInput("Reset status", status), detailInput("ASCII preview", ascii));
  panel.append(meta);

  const hexInput = document.createElement("textarea");
  hexInput.className = "raw-hex-input";
  hexInput.value = formatHexBytes(record);
  panel.append(detailInput(`Record ${recordId.toLocaleString()} hex`, hexInput));

  const actions = document.createElement("div");
  actions.className = "inline-actions raw-actions";
  const apply = document.createElement("button");
  apply.type = "button";
  apply.className = "secondary";
  apply.textContent = "Apply record bytes";
  apply.addEventListener("click", () => {
    try {
      const bytes = parseHexBytes(hexInput.value);
      if (bytes.length !== recordSize) throw new Error(`${key} records must stay exactly ${recordSize} bytes`);
      liveRecord(entry, recordSize, recordId).set(bytes);
      markDirty();
      renderArchiveList();
      renderLiveState();
      renderBigBangControls();
      showToast(`Updated ${key} record ${recordId}`);
    } catch (error) {
      showToast(error.message, true);
    }
  });
  const clear = document.createElement("button");
  clear.type = "button";
  clear.className = "secondary";
  clear.textContent = "Clear record";
  clear.disabled = recordId < protectedRecords;
  clear.addEventListener("click", () => {
    liveRecord(entry, recordSize, recordId).fill(0);
    markDirty();
    renderArchiveList();
    renderLiveState();
    renderBigBangControls();
    showToast(`Cleared ${key} record ${recordId}`);
  });
  actions.append(apply, clear);
  panel.append(actions);

  const stats = liveRecordStats(entry, recordSize, protectedRecords);
  if (stats.nonzeroRows.length) {
    panel.append(tableFrame(table(["Record", "Nonzero bytes", "First nonzero", "Leading bytes"], stats.nonzeroRows)));
  }
  return panel;
}

function liveRecord(entry, recordSize, recordId) {
  return entry.data.subarray(recordId * recordSize, (recordId + 1) * recordSize);
}

function renderPlayerCorpState() {
  const root = $("playerCorpEditor");
  if (!root) return;
  root.replaceChildren();
  const corpEntry = twaState.entryMap.get("TWCORP.DAT") || null;
  const userEntry = twaState.entryMap.get("TWUSER.DAT") || null;
  const smfEntry = twaState.entryMap.get("TWSMF.DAT") || null;
  const mailEntry = twaState.entryMap.get("TWMAIL.DAT") || null;
  if (!corpEntry && !userEntry && !smfEntry && !mailEntry) {
    $("playerCorpSummary").textContent = "TWUSER/TWCORP state files not found";
    return;
  }

  const corpSize = twaRecordSize("TWCORP.DAT");
  const corpStats = liveRecordStats(corpEntry, corpSize, 0);
  const stateRows = statePayloadEntries().map(entry => {
    const stats = binaryTableStats(entry.data);
    return `${entry.key}: ${entry.data.length.toLocaleString()} bytes, ${stats.nonzero.toLocaleString()} nonzero`;
  });
  $("playerCorpSummary").textContent = `Corps: ${corpStats.summary}; ${stateRows.join("; ") || "no raw player payloads"}`;
  root.append(renderLiveRecordPanel("Corporation", "TWCORP.DAT", corpSize, 0, "selectedCorpRecordId", "Records"));
  root.append(renderPlayerStateRawPanel());
}

function statePayloadEntries() {
  return ["TWUSER.DAT", "TWSMF.DAT", "TWMAIL.DAT"]
    .map(key => twaState.entryMap.get(key) || null)
    .filter(Boolean);
}

function selectedPlayerStateEntry() {
  const entries = statePayloadEntries();
  if (!entries.length) return null;
  let entry = entries.find(item => item.key === twaState.selectedPlayerStateKey) || null;
  if (!entry) {
    entry = entries[0];
    twaState.selectedPlayerStateKey = entry.key;
  }
  return entry;
}

function renderPlayerStateRawPanel() {
  const panel = document.createElement("section");
  panel.className = "catalog-detail";
  const entry = selectedPlayerStateEntry();
  if (!entry) {
    panel.textContent = "TWUSER.DAT, TWSMF.DAT, and TWMAIL.DAT are not present in this archive.";
    return panel;
  }

  twaState.playerStateRawLength = Math.min(256, Math.max(1, Math.trunc(Number(twaState.playerStateRawLength) || 128)));
  twaState.playerStateRawOffset = Math.min(Math.max(0, Math.trunc(Number(twaState.playerStateRawOffset) || 0)), Math.max(0, entry.data.length - 1));
  const end = Math.min(entry.data.length, twaState.playerStateRawOffset + twaState.playerStateRawLength);
  const stats = binaryTableStats(entry.data);

  const header = document.createElement("div");
  header.className = "catalog-detail-header";
  const titleBlock = document.createElement("div");
  titleBlock.innerHTML = `<h3>Player State Payload</h3><span>${escapeHtml(entry.key)} · ${entry.data.length.toLocaleString()} bytes · ${stats.nonzero.toLocaleString()} nonzero bytes</span>`;
  const entrySelect = document.createElement("select");
  for (const candidate of statePayloadEntries()) {
    const option = document.createElement("option");
    option.value = candidate.key;
    option.textContent = `${candidate.key} (${candidate.data.length.toLocaleString()} bytes)`;
    entrySelect.append(option);
  }
  entrySelect.value = entry.key;
  entrySelect.addEventListener("change", () => {
    twaState.selectedPlayerStateKey = entrySelect.value;
    twaState.playerStateRawOffset = 0;
    renderPlayerCorpState();
  });
  header.append(titleBlock, detailInput("Payload", entrySelect));
  panel.append(header);

  const controls = document.createElement("div");
  controls.className = "detail-grid identity-grid";
  const offsetInput = document.createElement("input");
  offsetInput.type = "number";
  offsetInput.min = "0";
  offsetInput.max = String(Math.max(0, entry.data.length - 1));
  offsetInput.step = "1";
  offsetInput.value = String(twaState.playerStateRawOffset);
  offsetInput.addEventListener("change", () => {
    twaState.playerStateRawOffset = Math.min(Math.max(0, Math.trunc(Number(offsetInput.value) || 0)), Math.max(0, entry.data.length - 1));
    renderPlayerCorpState();
  });
  const lengthInput = document.createElement("input");
  lengthInput.type = "number";
  lengthInput.min = "1";
  lengthInput.max = "256";
  lengthInput.step = "1";
  lengthInput.value = String(twaState.playerStateRawLength);
  lengthInput.addEventListener("change", () => {
    twaState.playerStateRawLength = Math.min(256, Math.max(1, Math.trunc(Number(lengthInput.value) || 128)));
    renderPlayerCorpState();
  });
  const ascii = document.createElement("input");
  ascii.readOnly = true;
  ascii.value = asciiPreview(entry.data.subarray(twaState.playerStateRawOffset, end));
  controls.append(
    detailInput("Offset", offsetInput),
    detailInput("Length", lengthInput),
    detailInput("ASCII preview", ascii)
  );
  panel.append(controls);

  const hexInput = document.createElement("textarea");
  hexInput.className = "raw-hex-input";
  hexInput.value = formatHexBytes(entry.data.subarray(twaState.playerStateRawOffset, end));
  panel.append(detailInput("Hex bytes", hexInput));

  const actions = document.createElement("div");
  actions.className = "inline-actions raw-actions";
  const apply = document.createElement("button");
  apply.type = "button";
  apply.className = "secondary";
  apply.textContent = "Apply bytes";
  apply.addEventListener("click", () => {
    try {
      const bytes = parseHexBytes(hexInput.value);
      applyRawBytes(entry, twaState.playerStateRawOffset, bytes);
      renderArchiveList();
      renderPlayerCorpState();
      showToast(`Updated ${bytes.length} bytes in ${entry.key}`);
    } catch (error) {
      showToast(error.message, true);
    }
  });
  actions.append(apply);
  panel.append(actions);
  return panel;
}

function portTableEntry() {
  const entry = twaState.entryMap.get("TWPORT.DAT") || null;
  if (!entry || entry.data.length < twaRecordSize("TWPORT.DAT") * 2) return null;
  return entry;
}

function portPhysicalRecordCount(entry) {
  const recordSize = twaRecordSize("TWPORT.DAT");
  const wholeRecords = Math.floor(entry.data.length / recordSize);
  const configuredRecords = readTwcfigUInt("max_ports", 0) + 1;
  return configuredRecords > 1 && wholeRecords >= configuredRecords
    ? configuredRecords
    : wholeRecords;
}

function configuredMaxPortId(entry) {
  const physicalRecords = portPhysicalRecordCount(entry);
  return Math.max(0, Math.min(readTwcfigUInt("max_ports", physicalRecords - 1), physicalRecords - 1));
}

function portRecord(entry, portId) {
  const recordSize = twaRecordSize("TWPORT.DAT");
  const start = portId * recordSize;
  return entry.data.subarray(start, start + recordSize);
}

function readPortName(record) {
  const length = Math.min(record[TWPORT_NAME_LENGTH_OFFSET], TWPORT_NAME_MAX);
  return decoder.decode(record.subarray(TWPORT_NAME_OFFSET, TWPORT_NAME_OFFSET + length));
}

function decodePort(entry, portId) {
  const record = portRecord(entry, portId);
  const tailValues = TWPORT_TAIL_FIELDS.map(field => readUInt(record, field[3], field[4]));
  return {
    id: portId,
    record,
    name: readPortName(record),
    classMode: readUInt(record, 0x43, 1),
    headerHex: [0x00, 0x01, 0x3f, 0x40, 0x41, 0x42, 0x43]
      .map(offset => byteHex(record[offset]))
      .join(" "),
    tailValues
  };
}

function byteHex(value) {
  return `0x${Number(value).toString(16).padStart(2, "0")}`;
}

function renderPorts() {
  const root = $("portCatalog");
  root.replaceChildren();
  const entry = portTableEntry();
  if (!entry) {
    $("portSummary").textContent = twaState.entryMap.has("TWPORT.DAT")
      ? "TWPORT.DAT is too small for 92-byte records"
      : "TWPORT.DAT not found";
    return;
  }

  const physicalRecords = portPhysicalRecordCount(entry);
  const trailingBytes = entry.data.length - physicalRecords * twaRecordSize("TWPORT.DAT");
  const maxPortId = configuredMaxPortId(entry);
  if (maxPortId < 1) {
    $("portSummary").textContent = `${physicalRecords.toLocaleString()} whole physical records · ${trailingBytes} trailing bytes · no configured ports`;
    root.append(emptyDetail("No configured port records are available."));
    return;
  }

  twaState.selectedPortId = Math.min(maxPortId, Math.max(1, Math.trunc(Number(twaState.selectedPortId) || 1)));
  const preview = [];
  let namedOrValued = 0;
  for (let portId = 1; portId <= maxPortId; portId++) {
    const decoded = decodePort(entry, portId);
    const hasTailValue = decoded.tailValues.some(value => value !== 0);
    if (decoded.name || decoded.classMode || hasTailValue) {
      namedOrValued++;
      if (preview.length < 200) preview.push(decoded);
    }
  }

  $("portSummary").textContent = `${maxPortId.toLocaleString()} configured ports · ${physicalRecords.toLocaleString()} whole physical records · ${trailingBytes} trailing bytes preserved · ${namedOrValued.toLocaleString()} named/valued`;
  root.append(tableFrame(table(
    ["ID", "Name", "Class/mode", "Header bytes", "Tail slots"],
    preview.map(record => [
      record.id,
      record.name || "(unnamed)",
      record.classMode,
      record.headerHex,
      record.tailValues.join(", ")
    ])
  )));
  root.append(renderPortDetail(entry, maxPortId));
}

function openingMessageEntry() {
  return twaState.entryMap.get("TWOPENG.DAT") || null;
}

function readOpeningMessage(entry) {
  const limit = Math.min(TWOPENG_MESSAGE_MAX, entry.data.length);
  let end = 0;
  while (end < limit && entry.data[end] !== 0) end++;
  return decoder.decode(entry.data.subarray(0, end));
}

function writeOpeningMessage(entry, value) {
  const fieldLength = Math.min(TWOPENG_MESSAGE_MAX, entry.data.length);
  const bytes = encodeSingleByteText(value, fieldLength);
  const limit = Math.min(fieldLength + 1, entry.data.length);
  entry.data.fill(0, 0, limit);
  entry.data.set(bytes, 0);
}

function renderTextPayloads() {
  const root = $("textEditor");
  root.replaceChildren();
  const opening = openingMessageEntry();
  if (!opening) {
    $("textSummary").textContent = "TWOPENG.DAT not found";
    return;
  }

  $("textSummary").textContent = `TWOPENG.DAT ${opening.data.length.toLocaleString()} bytes`;
  const section = document.createElement("section");
  section.className = "catalog-detail";
  const header = document.createElement("div");
  header.className = "catalog-detail-header";
  const titleBlock = document.createElement("div");
  const fieldLength = Math.min(TWOPENG_MESSAGE_MAX, opening.data.length);
  titleBlock.innerHTML = `<h3>Opening Message</h3><span>${fieldLength.toLocaleString()} byte message field; bytes ${TWOPENG_TAIL_OFFSET.toLocaleString()}+ preserved when present</span>`;
  const byteCount = document.createElement("input");
  byteCount.readOnly = true;
  byteCount.value = `${encodeSingleByteText(readOpeningMessage(opening)).length} / ${fieldLength}`;
  header.append(titleBlock, detailInput("Bytes used", byteCount));
  section.append(header);

  const textarea = document.createElement("textarea");
  textarea.className = "text-payload-input";
  textarea.maxLength = fieldLength;
  textarea.value = readOpeningMessage(opening);
  textarea.addEventListener("input", () => {
    byteCount.value = `${encodeSingleByteText(textarea.value).length} / ${fieldLength}`;
  });
  textarea.addEventListener("change", () => {
    writeOpeningMessage(opening, textarea.value);
    markDirty();
    renderArchiveList();
  });
  section.append(detailInput("Message", textarea));

  const tail = document.createElement("div");
  tail.className = "detail-group";
  tail.innerHTML = "<h4>Preserved Tail</h4>";
  const tailGrid = document.createElement("div");
  tailGrid.className = "detail-grid";
  const timestamp = document.createElement("input");
  timestamp.readOnly = true;
  timestamp.value = decoder.decode(opening.data.subarray(Math.min(TWOPENG_TAIL_OFFSET, opening.data.length))).replace(/\u000b/g, "").replace(/\u0008/g, " ").trim();
  const rawTail = document.createElement("input");
  rawTail.readOnly = true;
  rawTail.value = Array.from(opening.data.subarray(Math.min(TWOPENG_TAIL_OFFSET, opening.data.length))).map(byteHex).join(" ");
  tailGrid.append(
    detailInput("Decoded tail", timestamp),
    detailInput("Raw tail bytes", rawTail)
  );
  tail.append(tailGrid);
  section.append(tail);
  root.append(section);
}

function runtimeStatsEntry() {
  return twaState.entryMap.get("TWSTATS.DAT") || null;
}

function parseRuntimeStats(entry) {
  const text = decoder.decode(entry.data);
  const newline = text.includes("\r\n") ? "\r\n" : "\n";
  return { newline, lines: text.split(/\r?\n/) };
}

function renderRuntimeStats() {
  const root = $("runtimeEditor");
  if (!root) return;
  root.replaceChildren();
  const entry = runtimeStatsEntry();
  if (!entry) {
    $("runtimeSummary").textContent = "TWSTATS.DAT not found";
    return;
  }
  const parsed = parseRuntimeStats(entry);
  const rows = parsed.lines
    .map((line, index) => ({ line, index }))
    .filter(item => item.line.length || item.index < parsed.lines.length - 1);
  const numericRows = rows.filter(item => isRuntimeStatNumericLine(item.line));
  const nonzeroRows = numericRows.filter(item => Number(item.line.trim()) !== 0);
  $("runtimeSummary").textContent = `${entry.data.length.toLocaleString()} bytes · ${numericRows.length.toLocaleString()} numeric counters · ${nonzeroRows.length.toLocaleString()} nonzero`;

  const panel = document.createElement("section");
  panel.className = "catalog-detail";
  const header = document.createElement("div");
  header.className = "catalog-detail-header";
  const titleBlock = document.createElement("div");
  titleBlock.innerHTML = "<h3>TWSTATS.DAT</h3><span>Header lines are editable text; numeric lines are validated before saving.</span>";
  header.append(titleBlock);
  panel.append(header);
  panel.append(tableFrame(editableTable(
    ["Line", "Role", "Value"],
    rows.map(item => [
      item.index + 1,
      runtimeStatLineRole(item.index, item.line),
      runtimeStatInput(parsed, item.index)
    ])
  )));
  root.append(panel);
}

function runtimeStatLineRole(index, line) {
  if (index === 0) return "Header value";
  if (index === 1) return "Timestamp";
  return isRuntimeStatNumericLine(line) ? `Counter ${index - 1}` : "Text";
}

function runtimeStatInput(parsed, lineIndex) {
  const input = document.createElement("input");
  input.type = "text";
  input.className = "catalog-input text";
  input.value = parsed.lines[lineIndex];
  input.addEventListener("change", () => {
    const oldValue = parsed.lines[lineIndex] || "";
    const value = input.value.trim();
    if (lineIndex >= 2 && isRuntimeStatNumericLine(oldValue) && !isRuntimeStatNumericLine(value)) {
      input.value = oldValue;
      showToast("Runtime counter lines must remain numeric.", true);
      return;
    }
    updateRuntimeStatLine(lineIndex, value);
    markDirty();
    renderArchiveList();
    renderRuntimeStats();
    renderBigBangControls();
  });
  return input;
}

function updateRuntimeStatLine(lineIndex, value) {
  const entry = runtimeStatsEntry();
  if (!entry) return;
  const parsed = parseRuntimeStats(entry);
  parsed.lines[lineIndex] = value;
  entry.data = encoder.encode(parsed.lines.join(parsed.newline));
}

function isRuntimeStatNumericLine(line) {
  return /^\s*[+-]?(?:\d+(?:\.\d+)?|\.\d+)(?:E[+-]?\d+)?\s*$/i.test(String(line));
}

function renderPortDetail(entry, maxPortId) {
  const selected = decodePort(entry, twaState.selectedPortId);
  const panel = document.createElement("section");
  panel.className = "catalog-detail";

  const header = document.createElement("div");
  header.className = "catalog-detail-header";
  const titleBlock = document.createElement("div");
  titleBlock.innerHTML = `<h3>Port Record</h3><span>TWPORT.DAT record ${selected.id} of ${maxPortId.toLocaleString()} configured ports</span>`;
  const portInput = document.createElement("input");
  portInput.type = "number";
  portInput.min = "1";
  portInput.max = String(maxPortId);
  portInput.step = "1";
  portInput.value = String(selected.id);
  portInput.addEventListener("change", () => {
    twaState.selectedPortId = Math.min(maxPortId, Math.max(1, Math.trunc(Number(portInput.value) || 1)));
    renderPorts();
  });
  header.append(titleBlock, detailInput("Port ID", portInput));
  panel.append(header);

  const identity = document.createElement("div");
  identity.className = "detail-grid identity-grid";
  identity.append(
    detailInput("Name", catalogTextInput(selected.record, TWPORT_NAME_LENGTH_OFFSET, TWPORT_NAME_OFFSET, TWPORT_NAME_MAX, selected.name)),
    detailInput("Name length", catalogNumberInput(selected.record, TWPORT_NAME_LENGTH_OFFSET, 1, 0, TWPORT_NAME_MAX, selected.record[TWPORT_NAME_LENGTH_OFFSET])),
    detailInput("Class/mode byte", catalogNumberInput(selected.record, 0x43, 1, 0, 255, selected.classMode))
  );
  panel.append(identity);

  const headerGroup = document.createElement("div");
  headerGroup.className = "detail-group";
  headerGroup.innerHTML = "<h4>Header Bytes</h4>";
  const headerGrid = document.createElement("div");
  headerGrid.className = "detail-grid";
  for (const [, , label, offset, size, min, max] of TWPORT_HEADER_FIELDS) {
    headerGrid.append(detailInput(label, catalogNumberInput(selected.record, offset, size, min, max, readUInt(selected.record, offset, size))));
  }
  headerGroup.append(headerGrid);
  panel.append(headerGroup);

  const tailGroup = document.createElement("div");
  tailGroup.className = "detail-group";
  tailGroup.innerHTML = "<h4>Raw Product/Value Tail</h4>";
  const tailGrid = document.createElement("div");
  tailGrid.className = "detail-grid";
  for (const [, , label, offset, size, min, max] of TWPORT_TAIL_FIELDS) {
    tailGrid.append(detailInput(label, catalogNumberInput(selected.record, offset, size, min, max, readUInt(selected.record, offset, size))));
  }
  tailGroup.append(tailGrid);
  panel.append(tailGroup);
  return panel;
}

function mapEntry() {
  return twaState.entryMap.get("TWMAP.DAT") || null;
}

function sectorEntry() {
  return twaState.entryMap.get("TWSECT.DAT") || null;
}

function universeSectorLimit() {
  const configured = readTwcfigUInt("sector_count", 0);
  const sectorSize = twaRecordSize("TWSECT.DAT");
  const mapRecords = mapEntry()?.data.length % TWMAP_SIZE === 0 ? mapEntry().data.length / TWMAP_SIZE : 0;
  const sectorRecords = sectorEntry()?.data.length % sectorSize === 0 ? (sectorEntry().data.length / sectorSize) - 1 : 0;
  const candidates = [configured, mapRecords || configured, sectorRecords || configured].filter(value => value > 0);
  return candidates.length ? Math.max(0, Math.min(...candidates)) : 0;
}

function sectorRecord(sectorId) {
  const entry = sectorEntry();
  const sectorSize = twaRecordSize("TWSECT.DAT");
  if (!entry || entry.data.length % sectorSize !== 0) return null;
  const offset = sectorId * sectorSize;
  if (offset + sectorSize > entry.data.length) return null;
  return entry.data.subarray(offset, offset + sectorSize);
}

function mapWarpOffset(sectorId, slot) {
  return (sectorId - 1) * TWMAP_SIZE + slot * 2;
}

function readSectorWarps(sectorId) {
  const map = mapEntry();
  const sector = sectorRecord(sectorId);
  const mapWarps = [];
  const sectorWarps = [];
  for (let slot = 0; slot < 6; slot++) {
    const offset = mapWarpOffset(sectorId, slot);
    mapWarps.push(map && offset + 2 <= map.data.length ? readUInt(map.data, offset, 2) : 0);
    sectorWarps.push(sector ? readUInt(sector, SECTOR_WARP_OFFSET + slot * 2, 2) : 0);
  }
  return { mapWarps, sectorWarps };
}

function readSectorText(record, lengthOffset, textOffset, maxLength) {
  if (!record) return "";
  const length = Math.min(record[lengthOffset], maxLength);
  return decoder.decode(record.subarray(textOffset, textOffset + length));
}

function writeSectorText(record, lengthOffset, textOffset, maxLength, value) {
  const bytes = encodeSingleByteText(value, maxLength);
  record.fill(0, textOffset, textOffset + maxLength);
  record[lengthOffset] = bytes.length;
  record.set(bytes, textOffset);
}

function setSectorWarp(sectorId, slot, target) {
  const map = mapEntry();
  const sector = sectorRecord(sectorId);
  const offset = mapWarpOffset(sectorId, slot);
  if (map && offset + 2 <= map.data.length) writeUInt(map.data, offset, 2, target);
  if (sector) writeUInt(sector, SECTOR_WARP_OFFSET + slot * 2, 2, target);
  markDirty();
}

function renderUniverse() {
  const root = $("universeEditor");
  if (!root) return;
  root.replaceChildren();
  const map = mapEntry();
  const sectorTable = sectorEntry();
  const limit = universeSectorLimit();
  if (!limit) {
    $("universeSummary").textContent = map || sectorTable
      ? "Universe tables are present but not aligned to known record sizes"
      : "TWMAP.DAT/TWSECT.DAT not found";
    return;
  }

  const topology = currentMapTopologyStats();
  const mismatchCount = countWarpShellMismatches(limit);
  $("universeSummary").textContent = `${limit.toLocaleString()} editable sectors · ${topology.summary}${mismatchCount ? ` · ${mismatchCount.toLocaleString()} TWMAP/TWSECT warp mismatches` : ""}`;
  twaState.selectedSectorId = Math.min(limit, Math.max(1, Math.trunc(Number(twaState.selectedSectorId) || 1)));
  root.append(renderSectorDetail(limit));
}

function countWarpShellMismatches(limit) {
  const map = mapEntry();
  const sectors = sectorEntry();
  if (!map || !sectors || map.data.length % TWMAP_SIZE !== 0 || sectors.data.length % twaRecordSize("TWSECT.DAT") !== 0) return 0;
  let mismatches = 0;
  for (let sectorId = 1; sectorId <= limit; sectorId++) {
    const sector = sectorRecord(sectorId);
    for (let slot = 0; slot < 6; slot++) {
      const mapValue = readUInt(map.data, mapWarpOffset(sectorId, slot), 2);
      const sectorValue = readUInt(sector, SECTOR_WARP_OFFSET + slot * 2, 2);
      if (mapValue !== sectorValue) mismatches++;
    }
  }
  return mismatches;
}

function renderSectorDetail(limit) {
  const sectorId = twaState.selectedSectorId;
  const sector = sectorRecord(sectorId);
  const { mapWarps, sectorWarps } = readSectorWarps(sectorId);
  const panel = document.createElement("section");
  panel.className = "catalog-detail";

  const header = document.createElement("div");
  header.className = "catalog-detail-header";
  const titleBlock = document.createElement("div");
  titleBlock.innerHTML = `<h3>Sector ${sectorId.toLocaleString()}</h3><span>${mapWarps.filter(Boolean).length} warp exits · ${sector ? "TWSECT record present" : "TWSECT record missing"}</span>`;
  const sectorInput = document.createElement("input");
  sectorInput.type = "number";
  sectorInput.min = "1";
  sectorInput.max = String(limit);
  sectorInput.step = "1";
  sectorInput.value = String(sectorId);
  sectorInput.addEventListener("change", () => {
    twaState.selectedSectorId = Math.min(limit, Math.max(1, Math.trunc(Number(sectorInput.value) || 1)));
    renderUniverse();
  });
  header.append(titleBlock, detailInput("Sector ID", sectorInput));
  panel.append(header);

  const textGrid = document.createElement("div");
  textGrid.className = "detail-grid identity-grid";
  textGrid.append(
    detailInput("Sector name", sectorTextInput(sector, SECTOR_NAME_LENGTH_OFFSET, SECTOR_NAME_OFFSET, SECTOR_NAME_MAX)),
    detailInput("Beacon", sectorTextInput(sector, SECTOR_BEACON_LENGTH_OFFSET, SECTOR_BEACON_OFFSET, SECTOR_BEACON_MAX)),
    detailInput("Header byte 0", sectorByteInput(sector, 0)),
    detailInput("Header byte 1", sectorByteInput(sector, 1))
  );
  panel.append(textGrid);

  const warpGroup = document.createElement("div");
  warpGroup.className = "detail-group";
  warpGroup.innerHTML = "<h4>Warp Exits</h4>";
  const warpGrid = document.createElement("div");
  warpGrid.className = "detail-grid";
  for (let slot = 0; slot < 6; slot++) {
    warpGrid.append(detailInput(`Warp ${slot + 1}`, sectorWarpInput(sectorId, slot, limit, mapWarps[slot], sectorWarps[slot])));
  }
  warpGroup.append(warpGrid);
  panel.append(warpGroup);

  const rows = mapWarps
    .map((target, index) => [String(index + 1), target || "", sectorWarps[index] || "", target === sectorWarps[index] ? "OK" : "Mismatch"])
    .filter(row => row[1] || row[2]);
  if (rows.length) panel.append(tableFrame(table(["Slot", "TWMAP", "TWSECT", "Status"], rows)));
  return panel;
}

function sectorTextInput(record, lengthOffset, textOffset, maxLength) {
  const input = document.createElement("input");
  input.type = "text";
  input.maxLength = maxLength;
  input.disabled = !record;
  input.value = readSectorText(record, lengthOffset, textOffset, maxLength);
  input.addEventListener("change", () => {
    if (!record) return;
    writeSectorText(record, lengthOffset, textOffset, maxLength, input.value);
    markDirty();
    renderArchiveList();
    renderUniverse();
  });
  return input;
}

function sectorByteInput(record, offset) {
  const input = document.createElement("input");
  input.type = "number";
  input.min = "0";
  input.max = "255";
  input.step = "1";
  input.disabled = !record;
  input.value = record ? String(record[offset]) : "0";
  input.addEventListener("change", () => {
    if (!record) return;
    record[offset] = Math.min(255, Math.max(0, Math.trunc(Number(input.value) || 0)));
    markDirty();
    renderArchiveList();
    renderUniverse();
  });
  return input;
}

function sectorWarpInput(sectorId, slot, limit, mapValue, sectorValue) {
  const input = document.createElement("input");
  input.type = "number";
  input.min = "0";
  input.max = String(limit);
  input.step = "1";
  input.value = String(mapValue || sectorValue || 0);
  input.title = mapValue === sectorValue ? "" : `TWSECT currently has ${sectorValue}`;
  input.addEventListener("change", () => {
    const target = Math.min(limit, Math.max(0, Math.trunc(Number(input.value) || 0)));
    input.value = String(target);
    setSectorWarp(sectorId, slot, target);
    renderArchiveList();
    renderUniverse();
    renderBigBangControls();
  });
  return input;
}

function renderShipDetail(records) {
  const selected = selectedCatalogRecord(records, "selectedShipKey");
  if (!selected) return emptyDetail("No ship record selected");
  const panel = detailPanel(
    "Ship Definition",
    selected,
    "selectedShipKey",
    records,
    renderShips,
    [
      detailInput("Name", catalogTextInput(selected.record, 0x0a, 0x0b, 126, selected.name)),
      detailInput("Maker", catalogTextInput(selected.record, 0x89, 0x8a, 144, selected.maker))
    ]
  );
  appendCatalogFields(panel, selected, SHIP_CATALOG_NUMERIC, SHIP_CATALOG_BITS, renderShips);
  return panel;
}

function renderPlanetDetail(records) {
  const selected = selectedCatalogRecord(records, "selectedPlanetKey");
  if (!selected) return emptyDetail("No planet record selected");
  const panel = detailPanel(
    "Planet Definition",
    selected,
    "selectedPlanetKey",
    records,
    renderPlanets,
    [
      detailInput("Name", catalogTextInput(selected.record, 0x04, 0x05, 126, selected.name)),
      detailInput("Class", catalogByteTextInput(selected.record, 0x83, selected.classLtr, 1)),
      detailInput("Subclass", catalogTextInput(selected.record, 0x84, 0x85, 6, selected.subclass)),
      detailInput("ANSI file", catalogTextInput(selected.record, 0x8b, 0x8c, 8, selected.ansiFile)),
      detailInput("Text file", catalogTextInput(selected.record, 0x94, 0x95, 8, selected.textFile))
    ]
  );
  appendCatalogFields(panel, selected, PLANET_CATALOG_NUMERIC, PLANET_CATALOG_BITS, renderPlanets);
  return panel;
}

function selectedCatalogRecord(records, keyName) {
  let selected = records.find(record => record.key === twaState[keyName]);
  if (!selected) {
    selected = records[0] || null;
    twaState[keyName] = selected?.key || "";
  }
  return selected;
}

function detailPanel(heading, selected, keyName, records, rerender, leadControls) {
  const panel = document.createElement("section");
  panel.className = "catalog-detail";
  const header = document.createElement("div");
  header.className = "catalog-detail-header";
  const titleBlock = document.createElement("div");
  titleBlock.innerHTML = `<h3>${escapeHtml(heading)}</h3><span>${escapeHtml(selected.family)} record ${selected.id} · ${escapeHtml(selected.role || "Catalog record")}</span>`;
  const selector = document.createElement("select");
  selector.className = "catalog-record-select";
  for (const record of records) {
    const option = document.createElement("option");
    option.value = record.key;
    option.textContent = `${record.family} ${record.id}: ${record.name || record.RaceID || record.plural || record.classLtr || "(unnamed)"}`;
    selector.append(option);
  }
  selector.value = selected.key;
  selector.addEventListener("change", () => {
    twaState[keyName] = selector.value;
    rerender();
  });
  header.append(titleBlock, detailInput("Record", selector));
  const lead = document.createElement("div");
  lead.className = "detail-grid identity-grid";
  for (const control of leadControls) lead.append(control);
  panel.append(header, lead);
  return panel;
}

function appendCatalogFields(panel, selected, numericFields, bitFields, rerender) {
  const grouped = new Map();
  for (const field of numericFields) addField(grouped, field[0], field);
  for (const field of bitFields) addField(grouped, field[0], field);
  for (const [group, fields] of grouped) {
    const section = document.createElement("div");
    section.className = "detail-group";
    section.innerHTML = `<h4>${escapeHtml(title(group))}</h4>`;
    const grid = document.createElement("div");
    grid.className = "detail-grid";
    for (const field of fields) {
      if (field.length === 8) {
        const [, , label, offset, size, min, max, scale] = field;
        const value = readUInt(selected.record, offset, size) / scale;
        grid.append(detailInput(label, catalogNumberInput(selected.record, offset, size, min, max, value, scale)));
      } else {
        const [, key, label, offset, bit, inverted] = field;
        const checked = readBit(selected.record, offset, bit, inverted);
        const affectsVisibility = key === "active" || key === "available" || key === "deleted";
        grid.append(detailToggle(label, catalogBitInput(selected.record, offset, bit, inverted, checked, affectsVisibility ? rerender : null)));
      }
    }
    section.append(grid);
    panel.append(section);
  }
}

function emptyDetail(message) {
  const panel = document.createElement("section");
  panel.className = "catalog-detail";
  panel.textContent = message;
  return panel;
}

function detailInput(label, input) {
  const wrapper = document.createElement("label");
  wrapper.className = "detail-input";
  wrapper.innerHTML = `<span>${escapeHtml(label)}</span>`;
  wrapper.append(input);
  return wrapper;
}

function detailToggle(label, input) {
  const wrapper = document.createElement("label");
  wrapper.className = "detail-toggle";
  wrapper.innerHTML = `<span>${escapeHtml(label)}</span>`;
  wrapper.append(input);
  return wrapper;
}

function decodeAlienSummaryFamily(family) {
  const entry = catalogEntry(family, "XNONS.LST");
  if (!entry) return { source: "", records: [] };
  const text = decoder.decode(entry.data);
  const records = [];
  let current = null;
  for (const rawLine of text.split(/\r?\n/)) {
    const line = rawLine.trim();
    if (!line) continue;
    const equals = line.indexOf("=");
    if (equals < 0) continue;
    const key = line.slice(0, equals);
    const value = line.slice(equals + 1);
    if (key === "RacePlural") {
      current = {
        id: records.length,
        key: `${family}:${records.length}`,
        family: title(family),
        familyKey: family,
        role: "Summary record",
        plural: value,
        RacePlural: value
      };
      records.push(current);
    } else if (current) {
      current[key] = value;
    }
  }
  return { source: entry.key, records };
}

function writeAlienSummaryFamily(family, records) {
  const entry = catalogEntry(family, "XNONS.LST");
  if (!entry) return;
  const sorted = records.slice().sort((left, right) => left.id - right.id);
  const lines = [];
  for (const record of sorted) {
    for (const key of ALIEN_SUMMARY_ORDER) {
      lines.push(`${key}=${record[key] ?? defaultAlienSummaryValue(key)}`);
    }
  }
  entry.data = encoder.encode(`${lines.join("\r\n")}\r\n`);
}

function defaultAlienSummaryValue(key) {
  if (key === "RacePlural" || key === "RaceID") return "";
  if (key.startsWith("Flag")) return "F";
  return "0";
}

function updateAlienSummary(record, key, value) {
  const family = decodeAlienSummaryFamily(record.familyKey);
  const target = family.records.find(item => item.id === record.id);
  if (!target) return;
  target[key] = value;
  if (key === "RacePlural") target.plural = value;
  writeAlienSummaryFamily(record.familyKey, family.records);
  markDirty();
}

function decodeAlienDefinitionFamily(family) {
  const entry = catalogEntry(family, "XNOND.DAT");
  if (!entry || entry.data.length % ALIEN_DEF_SIZE !== 0) return { source: entry?.key || "", records: [] };
  const records = [];
  for (let id = 0; id < entry.data.length / ALIEN_DEF_SIZE; id++) {
    const record = entry.data.subarray(id * ALIEN_DEF_SIZE, (id + 1) * ALIEN_DEF_SIZE);
    records.push({
      id,
      familyKey: family,
      family: title(family),
      record,
      raceId: readPascal(record, 0x06, 0x07),
      singular: readPascal(record, 0x20, 0x21),
      plural: readPascal(record, 0x3a, 0x3b),
      shipRaceId: readPascal(record, 0x54, 0x55),
      shipFile: readPascal(record, 0x5d, 0x5e),
      nameFile: readPascal(record, 0x8a, 0x8b),
      homeworldName: readPascal(record, 0x1ec, 0x1ed)
    });
  }
  return { source: entry.key, records };
}

function effectiveAlienCatalog() {
  const mode = effectiveCatalogMode();
  const primary = decodeAlienSummaryFamily(mode);
  const fallbackFamily = mode === "gold" ? "classic" : "gold";
  const fallback = primary.records.length ? null : decodeAlienSummaryFamily(fallbackFamily);
  const usedFamily = primary.records.length ? mode : fallback?.records.length ? fallbackFamily : mode;
  return {
    mode,
    usedFamily,
    source: primary.records.length ? primary.source : fallback?.source || "",
    records: primary.records.length ? primary.records : fallback?.records || [],
    goldDefinition: catalogEntry("gold", "XNOND.DAT"),
    definitions: decodeAlienDefinitionFamily(usedFamily),
    goldLiveState: catalogEntry("gold", "XNON.DAT"),
    classicAliens: twaState.entryMap.get("ALIENS.DAT") || null,
    classicFerrengi: twaState.entryMap.get("FERRENGI.DAT") || null
  };
}

function yesNoFlag(value) {
  return value === "T" ? "Yes" : value === "F" ? "No" : value || "";
}

function renderAliens() {
  const catalog = effectiveAlienCatalog();
  const root = $("alienCatalog");
  root.replaceChildren();
  const fallbackText = catalog.usedFamily === catalog.mode ? "" : ` · using ${title(catalog.usedFamily)} fallback`;
  $("alienSummary").textContent = catalog.records.length
    ? `${title(catalog.mode)} effective${fallbackText} · ${catalog.records.length} race summaries from ${catalog.source}`
    : `No decoded race summary · Gold XNOND ${catalog.goldDefinition ? "present" : "absent"} · classic ALIENS ${catalog.classicAliens ? "present" : "absent"}`;
  if (!catalog.records.length) {
    const classicTables = renderClassicAlienTables(catalog);
    if (classicTables) root.append(classicTables);
    return;
  }
  root.append(tableFrame(editableTable(
    ["Family", "Race ID", "Plural", "Start", "Max", "Start Day", "Max Day", "Rank", "Protective", "Fleets", "FedShy", "Anomalous", "Aggressive", "Regen"],
    catalog.records.map(record => {
      const definition = catalog.definitions.records.find(candidate => candidate.id === record.id);
      const behaviorFlag = (offset, bit, legacyField) => definition
        ? catalogBitInput(
            definition.record,
            offset,
            bit,
            false,
            readBit(definition.record, offset, bit, false))
        : alienFlagInput(record, legacyField);
      return [
        record.family,
        alienTextInput(record, "RaceID", record.RaceID || "", 64, true),
        alienTextInput(record, "RacePlural", record.RacePlural || record.plural || "", 64, false),
        alienNumberInput(record, "StartNumber", 0, 65535),
        alienNumberInput(record, "MaxNumber", 0, 65535),
        alienNumberInput(record, "StartDay", 0, 65535),
        alienNumberInput(record, "MaxDay", 0, 65535),
        behaviorFlag(0x09c, 0, "FlagShowRank"),
        behaviorFlag(0x09c, 3, "FlagProtective"),
        behaviorFlag(0x09c, 4, "FlagBanding"),
        behaviorFlag(0x09c, 5, "FlagFedShy"),
        behaviorFlag(0x09c, 6, "FlagAnomalous"),
        behaviorFlag(0x09d, 1, "FlagGrudge"),
        behaviorFlag(0x09d, 0, "FlagRegen")
      ];
    })
  )));
  root.append(renderAlienDetail(catalog.records, catalog.definitions));
  root.append(renderClassicAlienTables(catalog));
}

function renderClassicAlienTables(catalog) {
  const files = [
    ["ALIENS.DAT", catalog.classicAliens],
    ["FERRENGI.DAT", catalog.classicFerrengi]
  ].filter(([, entry]) => entry);
  if (!files.length) return null;

  const panel = document.createElement("section");
  panel.className = "catalog-detail";
  const header = document.createElement("div");
  header.className = "catalog-detail-header";
  const titleBlock = document.createElement("div");
  titleBlock.innerHTML = "<h3>Classic Alien Tables</h3><span>Original ALIENS.DAT/FERRENGI.DAT live-state tables retained for non-Gold compatibility.</span>";
  panel.append(header);
  header.append(titleBlock);

  const rows = files.map(([name, entry]) => {
    const stats = binaryTableStats(entry.data);
    return [
      name,
      entry.data.length.toLocaleString(),
      stats.nonzero.toLocaleString(),
      stats.firstNonzero === -1 ? "all zero" : `0x${stats.firstNonzero.toString(16)}`,
      stats.nonzero === 0 ? "Inert in this archive" : "Contains live-state bytes"
    ];
  });
  panel.append(tableFrame(table(["File", "Bytes", "Nonzero bytes", "First nonzero", "Import note"], rows)));
  const note = document.createElement("p");
  note.className = "panel-note inline-note";
  note.textContent = "The available Gold-edit corpus keeps these classic tables zeroed. Field-level editing still needs a non-Gold sample with active classic aliens or Ferrengi.";
  panel.append(note);
  return panel;
}

function binaryTableStats(data) {
  let nonzero = 0;
  let firstNonzero = -1;
  for (let index = 0; index < data.length; index++) {
    if (data[index] !== 0) {
      nonzero++;
      if (firstNonzero === -1) firstNonzero = index;
    }
  }
  return { nonzero, firstNonzero };
}

function renderAlienDetail(records, definitions) {
  const selected = selectedCatalogRecord(records, "selectedAlienKey");
  if (!selected) return emptyDetail("No alien race selected");
  const definition = definitions.records.find(record => record.id === selected.id) || null;
  const panel = detailPanel(
    "Alien Race Summary",
    selected,
    "selectedAlienKey",
    records,
    renderAliens,
    [
      detailInput("Race ID", alienTextInput(selected, "RaceID", selected.RaceID || "", 64, true)),
      detailInput("Plural name", alienTextInput(selected, "RacePlural", selected.RacePlural || selected.plural || "", 64, false))
    ]
  );
  const grouped = new Map();
  for (const field of ALIEN_SUMMARY_NUMERIC) addField(grouped, field[0], field);
  for (const field of ALIEN_SUMMARY_FLAGS) addField(grouped, field[0], field);
  for (const [group, fields] of grouped) {
    const section = document.createElement("div");
    section.className = "detail-group";
    section.innerHTML = `<h4>${escapeHtml(title(group))}</h4>`;
    const grid = document.createElement("div");
    grid.className = "detail-grid";
    for (const field of fields) {
      if (field.length === 5) {
        const [, key, label, min, max] = field;
        grid.append(detailInput(label, alienNumberInput(selected, key, min, max)));
      } else {
        const [, key, label] = field;
        grid.append(detailToggle(label, alienFlagInput(selected, key)));
      }
    }
    section.append(grid);
    panel.append(section);
  }
  if (definition) appendAlienDefinitionFields(panel, definition, definitions.source);
  else {
    const note = document.createElement("p");
    note.className = "panel-note inline-note";
    note.textContent = "No matching XNOND.DAT definition record is available for this selected race.";
    panel.append(note);
  }
  return panel;
}

function appendAlienDefinitionFields(panel, definition, source) {
  const identity = document.createElement("div");
  identity.className = "detail-group";
  identity.innerHTML = `<h4>Definition Record (${escapeHtml(source)})</h4>`;
  const identityGrid = document.createElement("div");
  identityGrid.className = "detail-grid identity-grid";
  identityGrid.append(
    detailInput("Singular name", catalogTextInput(definition.record, 0x20, 0x21, 25, definition.singular)),
    detailInput("Definition race ID", catalogTextInput(definition.record, 0x06, 0x07, 25, definition.raceId)),
    detailInput("Definition plural", catalogTextInput(definition.record, 0x3a, 0x3b, 25, definition.plural)),
    detailInput("Ship race ID", catalogTextInput(definition.record, 0x54, 0x55, 8, definition.shipRaceId)),
    detailInput("Ship file", catalogTextInput(definition.record, 0x5d, 0x5e, 8, definition.shipFile)),
    detailInput("Alien name file", catalogTextInput(definition.record, 0x8a, 0x8b, 8, definition.nameFile)),
    detailInput("Homeworld name", catalogTextInput(definition.record, 0x1ec, 0x1ed, 60, definition.homeworldName))
  );
  identity.append(identityGrid);
  panel.append(identity);

  const grouped = new Map();
  for (const field of ALIEN_DEF_NUMERIC) addField(grouped, field[0], field);
  for (const field of ALIEN_DEF_BITS) addField(grouped, field[0], field);
  for (const [group, fields] of grouped) {
    const section = document.createElement("div");
    section.className = "detail-group";
    section.innerHTML = `<h4>${escapeHtml(title(group))}</h4>`;
    const grid = document.createElement("div");
    grid.className = "detail-grid";
    for (const field of fields) {
      if (field.length === 8) {
        const [, , label, offset, size, min, max, signed] = field;
        const value = signed ? readInt(definition.record, offset, size) : readUInt(definition.record, offset, size);
        grid.append(detailInput(label, catalogNumberInput(definition.record, offset, size, min, max, value, 1, signed)));
      } else {
        const [, , label, offset, bit, inverted] = field;
        grid.append(detailToggle(label, catalogBitInput(definition.record, offset, bit, inverted, readBit(definition.record, offset, bit, inverted))));
      }
    }
    section.append(grid);
    panel.append(section);
  }
}

function alienTextInput(record, key, value, maxLength, uppercase) {
  const input = document.createElement("input");
  input.type = "text";
  input.maxLength = maxLength;
  input.value = value;
  input.className = "catalog-input text";
  input.addEventListener("change", () => {
    const normalized = uppercase ? input.value.trim().toUpperCase() : input.value.trim();
    input.value = normalized;
    updateAlienSummary(record, key, normalized);
  });
  return input;
}

function alienNumberInput(record, key, min, max) {
  const input = document.createElement("input");
  input.type = "number";
  input.min = String(min);
  input.max = String(max);
  input.step = "1";
  input.value = String(Math.min(max, Math.max(min, Number(record[key] || 0))));
  input.className = "catalog-input number";
  input.addEventListener("change", () => {
    const normalized = Math.min(max, Math.max(min, Math.trunc(Number(input.value) || 0)));
    input.value = String(normalized);
    updateAlienSummary(record, key, String(normalized));
  });
  return input;
}

function alienFlagInput(record, key) {
  const input = document.createElement("input");
  input.type = "checkbox";
  input.checked = record[key] === "T";
  input.className = "catalog-check";
  input.addEventListener("change", () => {
    updateAlienSummary(record, key, input.checked ? "T" : "F");
  });
  return input;
}

function tableFrame(tableElement) {
  const frame = document.createElement("div");
  frame.className = "catalog-table-scroll";
  frame.append(tableElement);
  return frame;
}

function editableTable(headers, rows) {
  const tableElement = document.createElement("table");
  tableElement.className = "catalog-table editable-catalog-table";
  const thead = document.createElement("thead");
  thead.innerHTML = `<tr>${headers.map(header => `<th>${escapeHtml(header)}</th>`).join("")}</tr>`;
  const tbody = document.createElement("tbody");
  for (const row of rows) {
    const tr = document.createElement("tr");
    for (const value of row) {
      const td = document.createElement("td");
      if (value instanceof Node) td.append(value);
      else td.textContent = String(value);
      tr.append(td);
    }
    tbody.append(tr);
  }
  tableElement.append(thead, tbody);
  return tableElement;
}

function catalogTextInput(record, lengthOffset, valueOffset, maxLength, value) {
  const input = document.createElement("input");
  input.type = "text";
  input.maxLength = maxLength;
  input.value = value;
  input.className = "catalog-input text";
  input.addEventListener("change", () => {
    writePascalString(record, lengthOffset, valueOffset, maxLength, input.value);
    markDirty();
  });
  return input;
}

function catalogByteTextInput(record, offset, value, maxLength) {
  const input = document.createElement("input");
  input.type = "text";
  input.maxLength = maxLength;
  input.value = value;
  input.className = "catalog-input short";
  input.addEventListener("change", () => {
    const text = input.value.slice(0, maxLength).toUpperCase();
    input.value = text;
    record[offset] = text.length ? text.charCodeAt(0) : 0;
    markDirty();
  });
  return input;
}

function catalogNumberInput(record, offset, size, min, max, value, scale = 1, signed = false) {
  const input = document.createElement("input");
  input.type = "number";
  input.min = String(min);
  input.max = String(max);
  input.step = scale === 1 ? "1" : String(1 / scale);
  input.value = String(value);
  input.className = "catalog-input number";
  input.addEventListener("change", () => {
    const normalized = Math.min(max, Math.max(min, Number(input.value)));
    input.value = String(normalized);
    const stored = Math.round(normalized * scale);
    if (signed) writeInt(record, offset, size, stored);
    else writeUInt(record, offset, size, stored);
    markDirty();
  });
  return input;
}

function catalogBitInput(record, offset, bit, inverted, checked, afterChange) {
  const input = document.createElement("input");
  input.type = "checkbox";
  input.checked = checked;
  input.className = "catalog-check";
  input.addEventListener("change", () => {
    writeBit(record, offset, bit, inverted, input.checked);
    markDirty();
    if (afterChange) afterChange();
  });
  return input;
}

function table(headers, rows) {
  const tableElement = document.createElement("table");
  tableElement.className = "catalog-table";
  const thead = document.createElement("thead");
  thead.innerHTML = `<tr>${headers.map(header => `<th>${escapeHtml(header)}</th>`).join("")}</tr>`;
  const tbody = document.createElement("tbody");
  for (const row of rows) {
    tbody.innerHTML += `<tr>${row.map(value => `<td>${escapeHtml(value)}</td>`).join("")}</tr>`;
  }
  tableElement.append(thead, tbody);
  return tableElement;
}

function twcfigEntry() {
  return twaState.entryMap.get("TWCFIG.DAT") || null;
}

function readTwcfigUInt(key, fallback = 0) {
  const entry = twcfigEntry();
  const field = TWCFIG_NUMERIC.find(item => item[1] === key);
  if (!entry || !field) return fallback;
  return readUInt(entry.data, field[3], field[4]);
}

function detectTwaLayoutProfile() {
  const capacities = {
    "TWSECT.DAT": readTwcfigUInt("sector_count", 0),
    "TWSHIP.DAT": readTwcfigUInt("max_ships", 0),
    "TWPLAN.DAT": readTwcfigUInt("max_planets", 0),
    "TWPORT.DAT": readTwcfigUInt("max_ports", 0)
  };
  let best = TWA_LAYOUT_PROFILES[0];
  let bestScore = -1;
  for (const profile of TWA_LAYOUT_PROFILES) {
    let score = 0;
    for (const [key, capacity] of Object.entries(capacities)) {
      const entry = twaState.entryMap.get(key);
      const recordSize = profile.sizes[key];
      if (!entry || !capacity || !recordSize) continue;
      const expectedBytes = (capacity + 1) * recordSize;
      if (entry.data.length === expectedBytes) {
        score += 8;
      } else if (key === "TWPORT.DAT" && entry.data.length > expectedBytes) {
        score += 4;
      } else if (entry.data.length % recordSize === 0) {
        score += 1;
      }
    }
    if (score > bestScore) {
      best = profile;
      bestScore = score;
    }
  }
  return best;
}

function activeTwaLayoutProfile() {
  return twaState.layoutProfile || TWA_LAYOUT_PROFILES[0];
}

function twaRecordSize(key) {
  return activeTwaLayoutProfile().sizes[key];
}

function expandFixedRecords(data, oldSize, newSize, recordCount) {
  const recordsBytes = recordCount * oldSize;
  if (recordCount < 0 || recordsBytes > data.length) {
    throw new Error(`Cannot expand ${recordCount.toLocaleString()} ${oldSize}-byte records from ${data.length.toLocaleString()} bytes`);
  }
  const trailer = data.subarray(recordsBytes);
  const output = new Uint8Array(recordCount * newSize + trailer.length);
  for (let record = 0; record < recordCount; record++) {
    output.set(
      data.subarray(record * oldSize, (record + 1) * oldSize),
      record * newSize);
  }
  output.set(trailer, recordCount * newSize);
  return output;
}

function renderBigBangControls() {
  renderBigBangPreview();
}

function renderBigBangPreview() {
  const root = $("bigBangPreview");
  if (!root) return;
  root.replaceChildren();
  if (!twaState.entries.length) {
    root.textContent = "Load a TWA archive to preview Big Bang reset impact.";
    return;
  }

  const shipStats = clearableRecordStats("TWSHIP.DAT", twaRecordSize("TWSHIP.DAT"), 1, configuredTableRecords("max_ships", 1));
  const planetStats = clearableRecordStats("TWPLAN.DAT", twaRecordSize("TWPLAN.DAT"), 3, configuredTableRecords("max_planets", 1));
  const portStats = clearablePortValueStats();
  const mapStats = currentMapTopologyStats();
  const rows = [
    ["Live ships", shipStats.summary, shipStats.impact],
    ["Live planets", planetStats.summary, planetStats.impact],
    ["Port values", portStats.summary, portStats.impact],
    ["Universe map", mapStats.summary, mapStats.impact],
    ["Runtime stats", runtimeStatsSummary(), "Numeric counters and GAMESTAT game age will be set to zero when selected"]
  ];

  const panel = document.createElement("section");
  panel.className = "catalog-detail";
  const header = document.createElement("div");
  header.className = "catalog-detail-header";
  const titleBlock = document.createElement("div");
  titleBlock.innerHTML = "<h3>Reset Impact Preview</h3><span>Counts below are computed from the currently loaded archive bytes.</span>";
  header.append(titleBlock);
  panel.append(header, tableFrame(table(["Area", "Current archive", "Big Bang action"], rows)));
  root.append(panel);
}

function clearableRecordStats(key, recordSize, skipRecords, configuredRecords = 0) {
  const entry = twaState.entryMap.get(key);
  if (!entry) return { summary: `${key} missing`, impact: "No records will be cleared" };
  if (entry.data.length % recordSize !== 0) {
    return { summary: `${entry.data.length.toLocaleString()} bytes; not aligned to ${recordSize}-byte records`, impact: "Clear is skipped by safety check" };
  }
  const records = entry.data.length / recordSize;
  const finalRecords = Math.max(records, configuredRecords);
  const start = Math.min(entry.data.length, skipRecords * recordSize);
  let nonzeroRecords = 0;
  let nonzeroBytes = 0;
  for (let offset = start; offset < entry.data.length; offset += recordSize) {
    let recordHasData = false;
    const end = Math.min(offset + recordSize, entry.data.length);
    for (let index = offset; index < end; index++) {
      if (entry.data[index]) {
        nonzeroBytes++;
        recordHasData = true;
      }
    }
    if (recordHasData) nonzeroRecords++;
  }
  const clearable = Math.max(0, finalRecords - skipRecords);
  const expansion = finalRecords > records ? `; expand to ${finalRecords.toLocaleString()} records first` : "";
  return {
    summary: `${records.toLocaleString()} records${expansion}; ${clearable.toLocaleString()} clearable; ${nonzeroRecords.toLocaleString()} clearable records contain data`,
    impact: `Zero bytes from record ${skipRecords.toLocaleString()} onward (${nonzeroBytes.toLocaleString()} nonzero bytes currently there)`
  };
}

function configuredTableRecords(twcfigKey, reservedRecords) {
  return Math.max(0, readTwcfigUInt(twcfigKey, 0) + reservedRecords);
}

function clearablePortValueStats() {
  const entry = twaState.entryMap.get("TWPORT.DAT");
  if (!entry) return { summary: "TWPORT.DAT missing", impact: "No port tails will be cleared" };
  const recordSize = twaRecordSize("TWPORT.DAT");
  const physicalRecords = portPhysicalRecordCount(entry);
  const maxPorts = readTwcfigUInt("max_ports", physicalRecords - 1);
  const finalRecords = Math.max(physicalRecords, maxPorts + 1);
  const recordLimit = Math.min(maxPorts, finalRecords - 1);
  let valuedPorts = 0;
  let nonzeroBytes = 0;
  const currentRecordLimit = Math.min(maxPorts, physicalRecords - 1);
  for (let portId = 1; portId <= currentRecordLimit; portId++) {
    const start = portId * recordSize + TWPORT_PRODUCT_TAIL_OFFSET;
    let hasValue = false;
    for (let index = start; index < start + (TWPORT_PRODUCT_TAIL_END - TWPORT_PRODUCT_TAIL_OFFSET); index++) {
      if (entry.data[index]) {
        nonzeroBytes++;
        hasValue = true;
      }
    }
    if (hasValue) valuedPorts++;
  }
  const expansion = finalRecords > physicalRecords ? `; expand to ${finalRecords.toLocaleString()} records first` : "";
  return {
    summary: `${recordLimit.toLocaleString()} configured port records${expansion}; ${valuedPorts.toLocaleString()} have nonzero product/value tail bytes`,
    impact: `Zero ${((TWPORT_PRODUCT_TAIL_END - TWPORT_PRODUCT_TAIL_OFFSET) * recordLimit).toLocaleString()} tail bytes; ${nonzeroBytes.toLocaleString()} are currently nonzero`
  };
}

function currentMapTopologyStats() {
  const map = twaState.entryMap.get("TWMAP.DAT");
  if (!map || map.data.length % TWMAP_SIZE !== 0) {
    return { summary: map ? `${map.data.length.toLocaleString()} bytes; not aligned to 12-byte records` : "TWMAP.DAT missing", impact: "Universe regeneration cannot rewrite a valid map" };
  }
  const records = map.data.length / TWMAP_SIZE;
  let directedWarps = 0;
  const edges = new Set();
  for (let sectorId = 1; sectorId <= records; sectorId++) {
    const offset = (sectorId - 1) * TWMAP_SIZE;
    for (let slot = 0; slot < 6; slot++) {
      const target = readUInt(map.data, offset + slot * 2, 2);
      if (target) {
        directedWarps++;
        edges.add(`${sectorId}:${target}`);
      }
    }
  }
  let reciprocal = 0;
  for (const edge of edges) {
    const [source, target] = edge.split(":");
    if (edges.has(`${target}:${source}`)) reciprocal++;
  }
  const average = records ? directedWarps / records : 0;
  return {
    summary: `${records.toLocaleString()} sectors; ${directedWarps.toLocaleString()} directed warps; avg ${average.toFixed(2)}`,
    impact: `Regenerate TWMAP/TWSECT/TWINDEX using configured densities; ${Math.max(0, directedWarps - reciprocal).toLocaleString()} current one-way directed warps`
  };
}

function runtimeStatsSummary() {
  const entry = twaState.entryMap.get("TWSTATS.DAT");
  if (!entry) return "TWSTATS.DAT missing";
  const lines = decoder.decode(entry.data).split(/\r?\n/);
  let numericLines = 0;
  let nonzeroLines = 0;
  for (let index = 2; index < lines.length; index++) {
    const line = lines[index];
    if (!isRuntimeStatNumericLine(line)) continue;
    numericLines++;
    if (Number(line.trim()) !== 0) nonzeroLines++;
  }
  return `${entry.data.length.toLocaleString()} bytes; ${nonzeroLines.toLocaleString()} nonzero / ${numericLines.toLocaleString()} numeric counter lines`;
}

function zeroRuntimeStats() {
  const entry = twaState.entryMap.get("TWSTATS.DAT");
  const results = [];
  if (entry) {
    const lines = decoder.decode(entry.data).split(/\r?\n/);
    let changed = 0;
    const updated = lines.map((line, index) => {
      if (index < 2 || !isRuntimeStatNumericLine(line)) {
        return line;
      }
      changed++;
      return "0".padStart(line.length, " ");
    });
    entry.data = encoder.encode(updated.join("\r\n"));
    results.push(`zeroed ${changed} TWSTATS numeric counters`);
  } else {
    results.push("TWSTATS.DAT missing");
  }
  const gameStatResult = zeroGameStatRuntimeStats();
  if (gameStatResult) results.push(gameStatResult);
  return results.join("; ");
}

function zeroGameStatRuntimeStats() {
  const entry = gameStatEntry();
  if (!entry) return "";
  const parsed = parseGameStat(decoder.decode(entry.data));
  let changed = 0;
  parsed.lines = parsed.lines.map(line => {
    if (/^Game Age=/i.test(line)) {
      changed++;
      return "Game Age=0 Days";
    }
    return line;
  });
  if (!changed) return "GAMESTAT.LST has no Game Age counter";
  entry.data = encoder.encode(parsed.lines.join(parsed.newline));
  return "zeroed GAMESTAT game age";
}

function clearLiveShips() {
  const entry = twaState.entryMap.get("TWSHIP.DAT");
  if (!entry) return "TWSHIP.DAT missing";
  const recordSize = twaRecordSize("TWSHIP.DAT");
  if (entry.data.length % recordSize !== 0) return `TWSHIP.DAT size is not a ${recordSize}-byte table`;
  const minimumRecords = configuredTableRecords("max_ships", 1);
  const expanded = ensureMinimumRecords(entry, recordSize, minimumRecords);
  const records = entry.data.length / recordSize;
  entry.data.fill(0, recordSize);
  return `${expanded}; cleared ${Math.max(0, records - 1)} live ship records`;
}

function clearLivePlanets() {
  const entry = twaState.entryMap.get("TWPLAN.DAT");
  if (!entry) return "TWPLAN.DAT missing";
  const recordSize = twaRecordSize("TWPLAN.DAT");
  if (entry.data.length % recordSize !== 0) return `TWPLAN.DAT size is not a ${recordSize}-byte table`;
  const minimumRecords = configuredTableRecords("max_planets", 1);
  const expanded = ensureMinimumRecords(entry, recordSize, minimumRecords);
  const records = entry.data.length / recordSize;
  entry.data.fill(0, recordSize * 3);
  return `${expanded}; cleared ${Math.max(0, records - 3)} live planet records after Terra/Ferrengal`;
}

function clearPortValues() {
  const entry = twaState.entryMap.get("TWPORT.DAT");
  if (!entry) return "TWPORT.DAT missing";
  const recordSize = twaRecordSize("TWPORT.DAT");
  const maxPorts = readTwcfigUInt("max_ports", Math.floor(entry.data.length / recordSize) - 1);
  const expanded = ensureMinimumRecords(entry, recordSize, maxPorts + 1, true);
  const recordLimit = Math.min(maxPorts, portPhysicalRecordCount(entry) - 1);
  for (let portId = 1; portId <= recordLimit; portId++) {
    const start = portId * recordSize;
    entry.data.fill(0, start + TWPORT_PRODUCT_TAIL_OFFSET, start + TWPORT_PRODUCT_TAIL_END);
  }
  return `${expanded}; cleared product/value tails for ${recordLimit} port records`;
}

function ensureMinimumRecords(entry, recordSize, minimumRecords, preserveTrailing = false) {
  const wholeRecords = Math.floor(entry.data.length / recordSize);
  if (wholeRecords >= minimumRecords) {
    return `${wholeRecords.toLocaleString()} records already cover configured capacity`;
  }
  const trailingStart = wholeRecords * recordSize;
  const trailing = preserveTrailing ? entry.data.slice(trailingStart) : new Uint8Array();
  const output = new Uint8Array(minimumRecords * recordSize + trailing.length);
  output.set(entry.data.subarray(0, trailingStart));
  if (trailing.length) output.set(trailing, minimumRecords * recordSize);
  entry.data = output;
  return `expanded from ${wholeRecords.toLocaleString()} to ${minimumRecords.toLocaleString()} records`;
}

function regenerateUniverse() {
  const sectorCount = readTwcfigUInt("sector_count", 0);
  if (sectorCount < 12 || sectorCount > 65535) {
    return `sector count ${sectorCount} cannot be written to 16-bit TWA map records`;
  }
  let seed = Math.max(0, Math.min(4294967295, Math.trunc(Number($("bbSeed").value) || 0)));
  if (seed === 0) {
    const randomSeed = new Uint32Array(1);
    crypto.getRandomValues(randomSeed);
    seed = randomSeed[0] || 1;
  }
  $("bbSeed").value = String(seed);

  const oneWayDensity = readTwcfigUInt("one_way_warp_density", 0);
  const twoWayDensity = readTwcfigUInt("two_way_warp_density", 0);
  const topology = {
    oneWayDensity,
    twoWayDensity,
    bubbleCount: readTwcfigUInt("bubble_count", 0),
    minimumBubbleSize: readTwcfigUInt("bubble_min_size", 100),
    maximumBubbleSize: readTwcfigUInt("bubble_max_size", 900),
    minimumBubbleLinks: readTwcfigUInt("bubble_min_links", 1),
    maximumBubbleLinks: readTwcfigUInt("bubble_max_links", 4),
    minimumTunnelDepth: readTwcfigUInt("bubble_min_tunnel_depth", 0),
    maximumTunnelDepth: readTwcfigUInt("bubble_max_tunnel_depth", 0)
  };
  const adjacency = generateAdjacency(sectorCount, topology, seed);
  writeMapEntry(adjacency);
  writeSectorShell(adjacency);
  zeroSectorIndex(sectorCount);
  const directedWarps = adjacency.reduce((total, targets) => total + targets.length, 0);
  return `regenerated ${sectorCount.toLocaleString()} sectors with ${topology.bubbleCount} bubbles, ${twoWayDensity}% two-way and ${oneWayDensity}% one-way density (${(directedWarps / sectorCount).toFixed(2)} average warps)`;
}

function generateAdjacency(sectorCount, topology, seed) {
  const random = new DelphiUniverseRandom(seed);
  const adjacency = Array.from({ length: sectorCount }, () => new Set());
  const layout = buildRegionLayout(sectorCount, topology, random);
  generateRegion(adjacency, layout.main, topology, random);
  for (const bubble of layout.bubbles) {
    generateRegion(adjacency, bubble.region, topology, random);
  }
  connectBubbleRegions(adjacency, layout, random);
  return adjacency.map(targets => [...targets].map(target => target + 1).sort((a, b) => a - b));
}

function buildRegionLayout(sectorCount, topology, random) {
  if (!topology.bubbleCount) return { main: { start: 0, count: sectorCount }, bubbles: [] };
  if (topology.minimumBubbleSize < 1 || topology.maximumBubbleSize < topology.minimumBubbleSize) {
    throw new Error("Invalid bubble size range in TWCFIG.DAT");
  }
  if (topology.minimumBubbleLinks < 1 || topology.maximumBubbleLinks < topology.minimumBubbleLinks) {
    throw new Error("Invalid bubble link range in TWCFIG.DAT");
  }
  const plans = [];
  let reserved = 0;
  for (let index = 0; index < topology.bubbleCount; index++) {
    const linkCount = random.nextInclusive(topology.minimumBubbleLinks, topology.maximumBubbleLinks);
    const tunnelDepths = Array.from({ length: linkCount }, () =>
      random.nextInclusive(topology.minimumTunnelDepth, topology.maximumTunnelDepth));
    const futureMinimum = (topology.bubbleCount - index - 1) *
      (topology.minimumBubbleSize + topology.minimumBubbleLinks * topology.minimumTunnelDepth);
    const maximumSize = Math.min(
      topology.maximumBubbleSize,
      sectorCount - 100 - reserved - tunnelDepths.reduce((sum, depth) => sum + depth, 0) - futureMinimum);
    if (maximumSize < topology.minimumBubbleSize) {
      throw new Error("Bubble settings leave fewer than 100 sectors in the main universe");
    }
    const size = random.nextInclusive(topology.minimumBubbleSize, maximumSize);
    plans.push({ size, tunnelDepths });
    reserved += size + tunnelDepths.reduce((sum, depth) => sum + depth, 0);
  }

  const mainCount = sectorCount - reserved;
  let bubbleStart = mainCount;
  let tunnelStart = mainCount + plans.reduce((sum, plan) => sum + plan.size, 0);
  const bubbles = plans.map(plan => {
    const tunnels = plan.tunnelDepths.map(depth => {
      const region = { start: tunnelStart, count: depth };
      tunnelStart += depth;
      return region;
    });
    const bubble = { region: { start: bubbleStart, count: plan.size }, tunnels };
    bubbleStart += plan.size;
    return bubble;
  });
  return { main: { start: 0, count: mainCount }, bubbles };
}

function generateRegion(adjacency, region, topology, random) {
  if (region.count <= 1) return;
  const sectors = Array.from({ length: region.count }, (_, index) => region.start + index);
  random.shuffle(sectors);
  for (let index = 1; index < sectors.length; index++) {
    addTwoWayEdge(adjacency, sectors[Math.floor((index - 1) / 4)], sectors[index]);
  }
  addRandomLanes(adjacency, region, Math.floor(region.count * topology.twoWayDensity / 100), true, random);
  addRandomLanes(adjacency, region, Math.floor(region.count * topology.oneWayDensity / 100), false, random);
}

function addRandomLanes(adjacency, region, requested, twoWay, random) {
  let added = 0;
  let attempts = 0;
  const maximumAttempts = Math.max(10000, requested * 100);
  while (added < requested && attempts++ < maximumAttempts) {
    const source = region.start + random.nextInt(region.count);
    const destination = region.start + random.nextInt(region.count);
    if (source === destination || adjacency[source].size >= 6 || adjacency[source].has(destination)) continue;
    if (twoWay && adjacency[destination].size >= 6) continue;
    adjacency[source].add(destination);
    if (twoWay) adjacency[destination].add(source);
    added++;
  }
}

function connectBubbleRegions(adjacency, layout, random) {
  for (const bubble of layout.bubbles) {
    for (const tunnel of bubble.tunnels) {
      const mainSector = findSectorWithCapacity(adjacency, layout.main, random, 10);
      const bubbleSector = findSectorWithCapacity(adjacency, bubble.region, random, 0);
      let previous = mainSector;
      for (let offset = 0; offset < tunnel.count; offset++) {
        const current = tunnel.start + offset;
        addTwoWayEdge(adjacency, previous, current);
        previous = current;
      }
      addTwoWayEdge(adjacency, previous, bubbleSector);
    }
  }
}

function findSectorWithCapacity(adjacency, region, random, minimumOffset) {
  const usableStart = region.start + Math.min(minimumOffset, region.count - 1);
  const usableCount = region.start + region.count - usableStart;
  for (let attempt = 0; attempt < usableCount * 2; attempt++) {
    const candidate = usableStart + random.nextInt(usableCount);
    if (adjacency[candidate].size < 6) return candidate;
  }
  for (let candidate = usableStart; candidate < region.start + region.count; candidate++) {
    if (adjacency[candidate].size < 6) return candidate;
  }
  throw new Error("Generated region has no free warp slot for a bubble link");
}

function addTwoWayEdge(adjacency, source, destination) {
  if (source === destination) return;
  if ((!adjacency[source].has(destination) && adjacency[source].size >= 6) ||
      (!adjacency[destination].has(source) && adjacency[destination].size >= 6)) {
    throw new Error("Generated sector exceeded the six-warp OpenTW limit");
  }
  adjacency[source].add(destination);
  adjacency[destination].add(source);
}

function writeMapEntry(adjacency) {
  const entry = twaState.entryMap.get("TWMAP.DAT");
  if (!entry) return;
  const data = new Uint8Array(adjacency.length * TWMAP_SIZE);
  adjacency.forEach((targets, index) => {
    targets.slice(0, 6).forEach((target, slot) => writeUInt(data, index * TWMAP_SIZE + slot * 2, 2, target));
  });
  entry.data = data;
}

function writeSectorShell(adjacency) {
  const entry = twaState.entryMap.get("TWSECT.DAT");
  if (!entry) return;
  const recordSize = twaRecordSize("TWSECT.DAT");
  const data = new Uint8Array((adjacency.length + 1) * recordSize);
  const stardock = readTwcfigUInt("stardock_sector", 9);
  adjacency.forEach((targets, index) => {
    const sectorId = index + 1;
    const offset = sectorId * recordSize;
    if (sectorId <= 10 || sectorId === stardock) {
      writePascalAscii(data, offset + 2, offset + 3, 40, "The Federation");
      writePascalAscii(data, offset + 44, offset + 45, 40, "FedSpace, FedLaw Enforced");
    } else {
      writePascalAscii(data, offset + 2, offset + 3, 40, "uncharted space");
    }
    targets.slice(0, 6).forEach((target, slot) => writeUInt(data, offset + SECTOR_WARP_OFFSET + slot * 2, 2, target));
  });
  entry.data = data;
}

function writePascalAscii(data, lengthOffset, textOffset, maxLength, value) {
  const bytes = encodeSingleByteText(value, maxLength);
  data[lengthOffset] = bytes.length;
  data.set(bytes, textOffset);
}

function zeroSectorIndex(sectorCount) {
  const entry = twaState.entryMap.get("TWINDEX.NDX");
  if (!entry) return;
  entry.data = new Uint8Array((sectorCount + 1) * TWINDEX_SIZE);
}

class DelphiUniverseRandom {
  constructor(seed) {
    this.state = BigInt(seed) & 0xffffffffn;
  }

  nextInt(maximumExclusive) {
    if (maximumExclusive <= 0) throw new Error("Random range must be positive");
    this.state = (this.state * 0x08088405n + 1n) & 0xffffffffn;
    return Number((this.state * BigInt(maximumExclusive)) >> 32n);
  }

  nextInclusive(minimum, maximum) {
    if (maximum < minimum) throw new Error("Random range maximum is smaller than minimum");
    return minimum + this.nextInt(maximum - minimum + 1);
  }

  shuffle(values) {
    for (let index = values.length - 1; index > 0; index--) {
      const replacement = this.nextInt(index + 1);
      [values[index], values[replacement]] = [values[replacement], values[index]];
    }
  }
}

function applyBigBang() {
  if (
    !$("bbZeroStats").checked &&
    !$("bbClearShips").checked &&
    !$("bbClearPlanets").checked &&
    !$("bbClearPorts").checked &&
    !$("bbRecreateUniverse").checked
  ) {
    showToast("Select at least one mapped Big Bang operation.", true);
    return;
  }
  const results = [];
  if ($("bbZeroStats").checked) results.push(zeroRuntimeStats());
  if ($("bbClearShips").checked) results.push(clearLiveShips());
  if ($("bbClearPlanets").checked) results.push(clearLivePlanets());
  if ($("bbClearPorts").checked) results.push(clearPortValues());
  if ($("bbRecreateUniverse").checked) results.push(regenerateUniverse());
  markDirty();
  renderArchiveList();
  renderGameStat();
  renderLiveState();
  renderRuntimeStats();
  renderBigBangControls();
  showToast(`Applied Big Bang edits: ${results.join("; ")}`);
}

function markDirty() {
  twaState.dirty = true;
  $("twaStatus").textContent = "Unsaved edits";
  renderIntegrity();
}

function title(value) {
  return value.replaceAll("_", " ").replace(/\b\w/g, c => c.toUpperCase());
}

function escapeHtml(value) {
  return String(value)
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;")
    .replaceAll("'", "&#039;");
}

function showToast(message, error = false) {
  const toast = $("toast");
  toast.textContent = message;
  toast.classList.toggle("error", error);
  toast.classList.add("visible");
  clearTimeout(twaState.toastTimer);
  twaState.toastTimer = setTimeout(() => toast.classList.remove("visible"), 3600);
}

if (typeof document !== "undefined") {
$("twaFile").addEventListener("change", event => {
  const file = event.target.files[0];
  if (file) loadTwa(file).catch(error => showToast(error.message, true));
});
$("summaryFile").addEventListener("change", event => {
  const file = event.target.files[0];
  if (file) loadSummary(file).catch(error => showToast(error.message, true));
});
$("gameStatFile").addEventListener("change", event => {
  const file = event.target.files[0];
  if (file) loadGameStatFile(file).catch(error => showToast(error.message, true));
});
$("bigBangButton").addEventListener("click", applyBigBang);
$("catalogMode").addEventListener("change", event => {
  twaState.catalogMode = event.target.value;
  renderCatalogMode();
  renderShips();
  renderPlanets();
  renderAliens();
  renderIntegrity();
});
for (const tab of document.querySelectorAll("[data-twa-tab]")) {
  tab.addEventListener("click", () => {
    for (const button of document.querySelectorAll("[data-twa-tab]")) {
      button.classList.toggle("active", button.dataset.twaTab === tab.dataset.twaTab);
    }
    for (const view of document.querySelectorAll("[data-twa-view]")) {
      view.classList.toggle("active", view.dataset.twaView === tab.dataset.twaTab);
    }
  });
}
}

if (typeof module !== "undefined" && module.exports) {
  module.exports = {
    DelphiUniverseRandom,
    expandFixedRecords,
    generateAdjacency
  };
}
