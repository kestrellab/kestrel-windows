namespace Kestrel.Emulation;

/// Option values Kestrel Lab sets unless the player has chosen otherwise (iOS LibretroCore.Kind.optionDefaults),
/// changed where a PC can do better: recompilers on, higher internal resolutions.
public static class CoreOptions
{
    public static readonly Dictionary<string, string> Defaults = new()
    {
        // Dreamcast (Flycast). iPhone: 640x480; a PC GPU renders at twice that without effort.
        ["reicast_internal_resolution"] = "1280x960",
        ["reicast_device_port1_slot1"] = "VMU",
        ["reicast_per_content_vmus"] = "All VMUs",
        // PlayStation: the player's own BIOS when present, the built-in HLE BIOS otherwise.
        ["pcsx_rearmed_bios"] = "auto",
        // DS: as on iPhone, both screens stacked; the mouse is the stylus (the libretro pointer, as a finger on iPhone).
        ["melonds_console_mode"] = "DS",
        ["melonds_touch_mode"] = "Touch",
        ["melonds_screen_layout"] = "Top/Bottom",
        ["melonds_use_fw_settings"] = "disabled",
        // N64. iPhone: cached interpreter, 320x240. PC: the recompiler and 640x480. The threaded renderer needs a
        // second shared GL context, so it stays off until the host offers one.
        ["mupen64plus-cpucore"] = "dynamic_recompiler",
        ["mupen64plus-rsp-plugin"] = "hle",
        ["mupen64plus-rdp-plugin"] = "gliden64",
        ["mupen64plus-ThreadedRenderer"] = "False",
        ["mupen64plus-43screensize"] = "640x480",
        ["mupen64plus-alt-map"] = "True",
    };
}
