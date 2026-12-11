namespace Kestrel.Emulation;

/// Which Wii controller a game is played with (the iPhone's WiiController.swift). Dolphin is told through the device id
/// its ports are plugged in as (retro_set_controller_port_device); MotionPlus adds 6 to the upper byte. A real Wii
/// Remote, paired with Windows or on a DolphinBar, is Dolphin's own "Real WiiMote" device: Dolphin reads it itself.
public enum WiiController { nunchuk, sideways, classic, real }

public static class WiiControls
{
    public static string Title(this WiiController controller) => controller switch
    {
        WiiController.nunchuk => "Remote + Nunchuk",
        WiiController.sideways => "Sideways Remote",
        WiiController.classic => "Classic Controller",
        _ => "Real Wii Remote",
    };

    /// One line for the setting's footer.
    public static string Summary(this WiiController controller) => controller switch
    {
        WiiController.nunchuk => "Most 3D games: Super Mario Galaxy, Twilight Princess, Metroid Prime 3.",
        WiiController.sideways => "The Remote held like an NES pad, for 2D games: New Super Mario Bros. Wii, Donkey Kong Country Returns.",
        WiiController.classic => "Games with traditional controls: Xenoblade, Monster Hunter Tri, Smash Bros. Brawl.",
        _ => "Your own Wii Remote, paired with Windows (Settings › Bluetooth, press 1 and 2 together) or on a DolphinBar. " +
             "Dolphin reads it directly, with its own pointer and motion; it needs a sensor bar (or a DolphinBar) for pointing.",
    };

    /// Dolphin's device id for player 1..4's port: (2 &lt;&lt; 8) | 1 sideways, 3 with the Nunchuk, 4 with the Classic
    /// Controller, plus 6 with MotionPlus; a real Wii Remote is (6 &lt;&lt; 8) | 0 (RETRO_DEVICE_REAL_WIIMOTE).
    public static uint Device(this WiiController controller, bool motionPlus)
    {
        if (controller == WiiController.real) return 6u << 8;
        uint basis = controller switch { WiiController.sideways => 2u, WiiController.classic => 4u, _ => 3u };
        return ((motionPlus ? basis + 6 : basis) << 8) | 1;
    }

    /// Dolphin's option for swinging the Remote with the right stick ("None": no button to hold), or off.
    public const string SwingOption = "dolphin_swing_modifier";
    public static string SwingValue(bool on) => on ? "None" : "Disabled";

    /// The controller a game starts with before the player picks one, from the first three characters of its disc ID
    /// (the same game in every region).
    public static WiiController Suggested(string? discId)
    {
        if (discId == null || discId.Length < 3) return WiiController.nunchuk;
        var code = discId[..3].ToUpperInvariant();
        if (SidewaysGames.Contains(code)) return WiiController.sideways;
        if (ClassicGames.Contains(code)) return WiiController.classic;
        return WiiController.nunchuk;
    }

    /// Games played with the Remote held sideways, chosen by hand (the Wii database lists controllers, not the grip):
    /// New Super Mario Bros. Wii, Donkey Kong Country Returns, Kirby's Return to Dream Land, Kirby's Epic Yarn, Super
    /// Paper Mario, Wario Land: Shake It!, Metroid: Other M, Punch-Out!!, Mario Party 9, Excite Truck, Excitebots and
    /// Sonic and the Secret Rings.
    public static readonly HashSet<string> SidewaysGames = new(StringComparer.Ordinal)
        { "SMN", "SF8", "SUK", "RK5", "R8P", "RWL", "R3O", "R7P", "SSQ", "REX", "RX3", "RSR" };

    /// The 248 games whose entry in libretro's Wii database (version 2026.11.15) lists the Classic Controller.
    public static readonly HashSet<string> ClassicGames = new((
        "DMH DQG DSF R25 R2D R2N R2T R2V R2W R35 R3F R3L R3N R3R R46 R48 R4E R4R R4W R69 R6R R76 R77 R7E R7F R7G R7O R7R " +
        "R7X R84 R8E R8I R96 R9F R9K R9Y RB4 RBH RBI RBM RBR RBS RBX RD4 RDB RDG RDN RDS RE4 RE5 REV REZ RF7 RF9 RFE RFR " +
        "RFS RFU RG2 RG4 RGB RGC RGL RH7 RHC RHI RHR RIJ RIL RJM RJP RJR RJY RJZ RKA RKF RKM RKV RL8 RM5 RM6 RMC RMH RML " +
        "RMM RMP RMX RN2 RNC RNE RNG RNI RNW RNX RNY RO4 RO7 ROM ROQ RP5 RPJ RPM RPO RPU RQC RQG RQN RQR RRW RS4 RSB RSF " +
        "RSS RSV RT5 RTO RTP RTW RTY RU6 RUF RUY RVK RX8 RX9 RXA RXM RXS RXZ RY4 RY9 RYO RYV RZN RZS S25 S2M S2P S2Q S2T " +
        "S2W S2Z S3F S3H S3I S3R S3X S4M S59 S5K S5Q S5T S72 S7C SA6 SA8 SAA SAK SAL SAU SAZ SB3 SB5 SBA SBL SC2 SC7 SCM " +
        "SCP SCY SD9 SDJ SDY SEL SEN SEU SEV SEZ SF4 SFW SGA SGB SGI SGK SH3 SHY SI3 SIM SJB SJJ SJK SJW SKH SKM SKN SKR " +
        "SKS SKZ SL3 SLI SLL SLS SM8 SML SMR SMT SN4 SNC SNH SNI SNJ SNM SNP SNR SNS SNV SNX SOJ SOT SP7 SPV SQL SQV SR6 " +
        "SR7 SR8 SR9 SRA SRE SRL SRT SRW SS9 STE STG STJ STK STQ SUR SUX SVH SVM SVT SVY SW4 SW6 SX3 SX4").Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
}
